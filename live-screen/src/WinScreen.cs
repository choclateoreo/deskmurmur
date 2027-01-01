// Claude Live Screen for Windows - the real screen: Windows UI Automation for the
// text model, GDI for tiny change-detection thumbnails and small JPEG glances,
// Windows OCR for drawn text, and SendInput / UIA patterns for screen_act.
// Everything stays on this PC. Password fields are never read, and only written with --allow-passwords.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace ClaudeLiveScreen
{
    public class WinScreen : IScreen
    {
        public event Action<string, string> Signal;
        readonly Dictionary<int, string> procNames = new Dictionary<int, string>();
        readonly int myPid = Process.GetCurrentProcess().Id;
        string lastFocusKey = "";
        DateTime lastFocusAt = DateTime.MinValue;
        AutomationFocusChangedEventHandler focusHandler;
        AutomationEventHandler openHandler;
        readonly Ocr ocr;

        public WinScreen(Config cfg) { ocr = new Ocr(cfg); }

        // ---------------- windows ----------------

        public WindowInfo Foreground()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            return Describe(h);
        }

        WindowInfo Describe(IntPtr h)
        {
            var w = new WindowInfo();
            w.Handle = h.ToInt64();
            var sb = new StringBuilder(512);
            Native.GetWindowText(h, sb, sb.Capacity);
            w.Title = sb.ToString();
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            w.Pid = (int)pid;
            w.Process = ProcName((int)pid);
            w.Minimized = Native.IsIconic(h);
            Native.RECT r;
            if (Native.DwmGetWindowAttribute(h, 9 /*EXTENDED_FRAME_BOUNDS*/, out r, Marshal.SizeOf(typeof(Native.RECT))) != 0)
                Native.GetWindowRect(h, out r);
            w.Rect = new Box(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            return w;
        }

        string ProcName(int pid)
        {
            string n;
            lock (procNames)
            {
                if (procNames.TryGetValue(pid, out n)) return n;
                try { n = Process.GetProcessById(pid).ProcessName; } catch { n = "?"; }
                if (procNames.Count > 500) procNames.Clear();
                procNames[pid] = n;
                return n;
            }
        }

        public List<WindowInfo> TopWindows(int max, bool dialogs)
        {
            var list = new List<WindowInfo>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (list.Count >= max) return false;
                if (!Native.IsWindowVisible(h) || Native.GetWindowTextLength(h) == 0) return true;
                if (!dialogs && Native.GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return true;
                long ex = Native.GetWindowLongPtr(h, -20).ToInt64();
                if ((ex & 0x80) != 0) return true;   // WS_EX_TOOLWINDOW
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14 /*CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) return true;
                var w = Describe(h);
                if (!dialogs || OwnerPid == 0 || w.Pid != OwnerPid) list.Add(w);   // the box that started this comes and goes by itself
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public Box VirtualScreen()
        {
            return new Box(Native.GetSystemMetrics(76), Native.GetSystemMetrics(77), Native.GetSystemMetrics(78), Native.GetSystemMetrics(79));
        }

        // ---------------- UI Automation text model ----------------

        static readonly AutomationProperty[] CachedProps = {
            AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty,
            AutomationElement.IsEnabledProperty, AutomationElement.IsPasswordProperty, AutomationElement.AutomationIdProperty,
            AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsKeyboardFocusableProperty,
            AutomationElement.IsValuePatternAvailableProperty, ValuePattern.ValueProperty,
            AutomationElement.IsTogglePatternAvailableProperty, TogglePattern.ToggleStateProperty,
            AutomationElement.IsExpandCollapsePatternAvailableProperty, ExpandCollapsePattern.ExpandCollapseStateProperty,
            AutomationElement.IsSelectionItemPatternAvailableProperty, SelectionItemPattern.IsSelectedProperty,
            AutomationElement.IsInvokePatternAvailableProperty, AutomationElement.RuntimeIdProperty };

        static readonly HashSet<string> Interactive = new HashSet<string> {
            "button", "edit", "hyperlink", "checkbox", "radiobutton", "combobox", "menuitem", "tabitem",
            "listitem", "treeitem", "slider", "spinner", "splitbutton", "dataitem", "document", "scrollbar" };

        public Snapshot Snap(WindowInfo w, int maxElements, int budgetMs)
        {
            var sw = Stopwatch.StartNew();
            var snap = new Snapshot();
            snap.Window = w;
            AutomationElement root;
            try { root = AutomationElement.FromHandle(new IntPtr(w.Handle)); }
            catch (Exception ex) { throw new InvalidOperationException("UI Automation can't open this window (" + ex.Message + "). An app running as administrator can't be read from a normal one."); }

            var cr = new CacheRequest();
            cr.AutomationElementMode = AutomationElementMode.Full;
            cr.TreeFilter = Automation.ControlViewCondition;
            cr.TreeScope = TreeScope.Element;
            foreach (var p in CachedProps) cr.Add(p);

            var walker = new TreeWalker(new AndCondition(Automation.ControlViewCondition,
                new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
            var found = new List<Element>();
            var queue = new Queue<AutomationElement>();
            using (cr.Activate())
            {
                try { root = root.GetUpdatedCache(cr); } catch { }
                queue.Enqueue(root);
                while (queue.Count > 0)
                {
                    if (snap.Scanned >= maxElements || sw.ElapsedMilliseconds > budgetMs) { snap.Truncated = true; snap.Partial = snap.Scanned < maxElements; break; }
                    var el = queue.Dequeue();
                    snap.Scanned++;
                    var e = Convert(el);
                    if (e != null) found.Add(e);
                    try
                    {
                        var c = walker.GetFirstChild(el, cr);
                        int guard = 0;
                        while (c != null)
                        {
                            if (guard++ >= 2000) { snap.Truncated = true; break; }
                            queue.Enqueue(c);
                            if (sw.ElapsedMilliseconds > budgetMs) { snap.Truncated = snap.Partial = true; break; }
                            c = walker.GetNextSibling(c, cr);
                        }
                    }
                    catch { snap.Truncated = snap.Partial = true; }   // something went away while it was being read, and the rest after it is unknown
                }
                // Out of time: these were found already, and what they say came with them.
                while (queue.Count > 0 && snap.Scanned < maxElements * 3)
                {
                    snap.Scanned++;
                    var e = Convert(queue.Dequeue());
                    if (e != null) found.Add(e);
                }
            }
            // Reading order: top to bottom, then left to right.
            found.Sort(delegate(Element a, Element b)
            {
                int ya = a.Rect.Y / 8, yb = b.Rect.Y / 8;
                if (ya != yb) return ya.CompareTo(yb);
                return a.Rect.X.CompareTo(b.Rect.X);
            });
            for (int i = 0; i < found.Count; i++) found[i].Id = "e" + (i + 1).ToString(CultureInfo.InvariantCulture);
            snap.Elements = found;
            snap.Millis = sw.Elapsed.TotalMilliseconds;
            return snap;
        }

        static object Cached(AutomationElement el, AutomationProperty p)
        {
            try
            {
                object v = el.GetCachedPropertyValue(p, true);
                if (v == AutomationElement.NotSupported) return null;
                return v;
            }
            catch { return null; }
        }

        static bool CachedBool(AutomationElement el, AutomationProperty p)
        {
            object v = Cached(el, p);
            return v is bool && (bool)v;
        }

        static Element Convert(AutomationElement el)
        {
            var e = new Element();
            var ct = Cached(el, AutomationElement.ControlTypeProperty) as ControlType;
            e.Role = ct != null ? ct.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant() : "element";
            e.Name = (Cached(el, AutomationElement.NameProperty) as string ?? "").Trim();
            e.AutomationId = Cached(el, AutomationElement.AutomationIdProperty) as string ?? "";
            object r = Cached(el, AutomationElement.BoundingRectangleProperty);
            if (r is System.Windows.Rect)
            {
                var rr = (System.Windows.Rect)r;
                if (!rr.IsEmpty && !double.IsInfinity(rr.Width))
                    e.Rect = new Box((int)rr.X, (int)rr.Y, (int)rr.Width, (int)rr.Height);
            }
            if (e.Rect.IsEmpty) return null;
            var rid = Cached(el, AutomationElement.RuntimeIdProperty) as int[];
            if (rid != null) e.RuntimeId = string.Join(".", Array.ConvertAll(rid, delegate(int i) { return i.ToString(CultureInfo.InvariantCulture); }));
            e.Password = CachedBool(el, AutomationElement.IsPasswordProperty);
            e.Disabled = !CachedBool(el, AutomationElement.IsEnabledProperty);
            e.Focused = CachedBool(el, AutomationElement.HasKeyboardFocusProperty);
            bool hasValue = CachedBool(el, AutomationElement.IsValuePatternAvailableProperty);
            bool hasToggle = CachedBool(el, AutomationElement.IsTogglePatternAvailableProperty);
            bool hasExpand = CachedBool(el, AutomationElement.IsExpandCollapsePatternAvailableProperty);
            bool hasSel = CachedBool(el, AutomationElement.IsSelectionItemPatternAvailableProperty);
            bool hasInvoke = CachedBool(el, AutomationElement.IsInvokePatternAvailableProperty);
            e.Focusable = CachedBool(el, AutomationElement.IsKeyboardFocusableProperty) || hasInvoke || hasToggle || hasValue || hasSel;
            if (hasValue && !e.Password)
            {
                string v = Cached(el, ValuePattern.ValueProperty) as string;
                if (!string.IsNullOrEmpty(v)) e.Value = v.Length > 400 ? v.Substring(0, 400) : v;
            }
            if (hasToggle)
            {
                object ts = Cached(el, TogglePattern.ToggleStateProperty);
                if (ts is ToggleState) e.State = (ToggleState)ts == ToggleState.On ? "checked" : ((ToggleState)ts == ToggleState.Off ? "unchecked" : "mixed");
            }
            else if (hasExpand)
            {
                object es = Cached(el, ExpandCollapsePattern.ExpandCollapseStateProperty);
                if (es is ExpandCollapseState && (ExpandCollapseState)es != ExpandCollapseState.LeafNode)
                    e.State = (ExpandCollapseState)es == ExpandCollapseState.Expanded ? "expanded" : "collapsed";
            }
            if (hasSel && e.State == null && CachedBool(el, SelectionItemPattern.IsSelectedProperty)) e.State = "selected";
            e.Native = el;

            bool named = e.Name.Length > 0 || !string.IsNullOrEmpty(e.Value);
            if (!named && !(e.Focusable && Interactive.Contains(e.Role))) return null;
            if (!named && (e.Role == "pane" || e.Role == "group" || e.Role == "custom" || e.Role == "image")) return null;
            return e;
        }

        // ---------------- events ----------------

        public void StartEvents()
        {
            focusHandler = OnFocus;
            Automation.AddAutomationFocusChangedEventHandler(focusHandler);
            openHandler = OnOpened;
            Automation.AddAutomationEventHandler(WindowPattern.WindowOpenedEvent, AutomationElement.RootElement, TreeScope.Subtree, openHandler);
            Automation.AddAutomationEventHandler(AutomationElement.MenuOpenedEvent, AutomationElement.RootElement, TreeScope.Subtree, openHandler);
        }

        public void StopEvents()
        {
            try { Automation.RemoveAllEventHandlers(); } catch { }
        }

        void Raise(string kind, string text)
        {
            var h = Signal;
            if (h != null) h(kind, text);
        }

        void OnFocus(object sender, AutomationFocusChangedEventArgs args)
        {
            try
            {
                var el = sender as AutomationElement;
                if (el == null) return;
                var c = el.Current;
                if (c.ProcessId == myPid) return;
                var r = c.BoundingRectangle;
                string role = c.ControlType != null ? c.ControlType.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant() : "element";
                string name = Fmt.Clip(c.Name ?? "", 70).Replace('"', '\'');
                string key = role + "|" + name + "|" + (int)r.X + "," + (int)r.Y;
                if (key == lastFocusKey && (DateTime.UtcNow - lastFocusAt).TotalMilliseconds < 1500) return;
                lastFocusKey = key; lastFocusAt = DateTime.UtcNow;
                string where = r.IsEmpty || double.IsInfinity(r.Width) ? "" : string.Format(CultureInfo.InvariantCulture, " @({0},{1})", (int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                Raise("focus", role + (name.Length > 0 ? " \"" + name + "\"" : "") + (c.IsPassword ? " [password]" : "") + where + " in " + ProcName(c.ProcessId));
            }
            catch { }
        }

        void OnOpened(object sender, AutomationEventArgs args)
        {
            try
            {
                var el = sender as AutomationElement;
                if (el == null) return;
                var c = el.Current;
                if (c.ProcessId == myPid) return;
                string role = c.ControlType != null ? c.ControlType.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant() : "window";
                var r = c.BoundingRectangle;
                string where = r.IsEmpty || double.IsInfinity(r.Width) ? "" : " @(" + new Box((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height) + ")";
                Raise("opened", role + " " + Fmt.Quote(c.Name, 80) + " in " + ProcName(c.ProcessId) + where);
            }
            catch { }
        }

        // ---------------- pixels ----------------

        public Thumb Thumb(Box area, int w, int h)
        {
            if (area.IsEmpty) return null;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr dst = g.GetHdc();
                    IntPtr src = Native.GetDC(IntPtr.Zero);
                    try
                    {
                        Native.SetStretchBltMode(dst, 4 /*HALFTONE*/);
                        Native.SetBrushOrgEx(dst, 0, 0, IntPtr.Zero);
                        Native.StretchBlt(dst, 0, 0, w, h, src, area.X, area.Y, area.W, area.H, 0x00CC0020 /*SRCCOPY*/);
                    }
                    finally { Native.ReleaseDC(IntPtr.Zero, src); g.ReleaseHdc(dst); }
                }
                var t = new Thumb { W = w, H = h, Px = new byte[w * h], Source = area };
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try
                {
                    var row = new byte[w * 4];
                    for (int y = 0; y < h; y++)
                    {
                        Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), row, 0, row.Length);
                        for (int x = 0; x < w; x++)
                        {
                            int b = row[x * 4], gg = row[x * 4 + 1], r = row[x * 4 + 2];
                            t.Px[y * w + x] = (byte)((r * 77 + gg * 150 + b * 29) >> 8);
                        }
                    }
                }
                finally { bmp.UnlockBits(data); }
                return t;
            }
        }

        public static Bitmap Capture(Box area)
        {
            var bmp = new Bitmap(area.W, area.H, PixelFormat.Format24bppRgb);
            try
            {
                using (var g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(area.X, area.Y, 0, 0, new Size(area.W, area.H), CopyPixelOperation.SourceCopy);
            }
            catch { bmp.Dispose(); throw; }   // the copy fails while the PC is locked
            return bmp;
        }

        public GlanceImage Glance(Box area, GlanceOptions o)
        {
            using (var full = Capture(area))
            {
                double s = Math.Min(1.0, (double)o.MaxEdge / Math.Max(area.W, area.H));
                int w = Math.Max(1, (int)Math.Round(area.W * s)), h = Math.Max(1, (int)Math.Round(area.H * s));
                using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        if (o.Grayscale)
                        {
                            var cm = new ColorMatrix(new float[][] {
                                new float[] { 0.30f, 0.30f, 0.30f, 0, 0 }, new float[] { 0.59f, 0.59f, 0.59f, 0, 0 },
                                new float[] { 0.11f, 0.11f, 0.11f, 0, 0 }, new float[] { 0, 0, 0, 1, 0 }, new float[] { 0, 0, 0, 0, 1 } });
                            using (var ia = new ImageAttributes())
                            {
                                ia.SetColorMatrix(cm);
                                g.DrawImage(full, new Rectangle(0, 0, w, h), 0, 0, full.Width, full.Height, GraphicsUnit.Pixel, ia);
                            }
                        }
                        else g.DrawImage(full, new Rectangle(0, 0, w, h));
                    }
                    var gi = new GlanceImage { W = w, H = h, Source = area };
                    gi.Jpeg = EncodeJpeg(small, o.Quality);
                    gi.Thumb = Thumb(area, 64, 40);
                    return gi;
                }
            }
        }

        static byte[] EncodeJpeg(Bitmap bmp, int quality)
        {
            ImageCodecInfo codec = null;
            foreach (var c in ImageCodecInfo.GetImageEncoders()) if (c.FormatID == ImageFormat.Jpeg.Guid) codec = c;
            using (var ms = new MemoryStream())
            {
                using (var ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                    bmp.Save(ms, codec, ep);
                }
                return ms.ToArray();
            }
        }

        public OcrResult Ocr(Box area) { return ocr.Read(area); }

        // ---------------- actions ----------------

        public string Act(Snapshot last, Dictionary<string, object> a)
        {
            string action = (Json.GetString(a, "action") ?? "").ToLowerInvariant();
            string id = Json.GetString(a, "id");
            Element e = (id != null && last != null) ? last.Find(id) : null;
            if (id != null && e == null) return "No element " + id + " in the last screen_now. Call screen_now again and use a fresh id.";
            var ae = e != null ? e.Native as AutomationElement : null;
            int x, y;
            if (e != null) { x = e.Rect.CX; y = e.Rect.CY; }
            else if (a.ContainsKey("x") && a.ContainsKey("y")) { x = Json.GetInt(a, "x", 0); y = Json.GetInt(a, "y", 0); }
            else { x = int.MinValue; y = int.MinValue; }
            bool hasPoint = x != int.MinValue;
            string what = e != null ? e.Line(true) : (hasPoint ? "(" + x + "," + y + ")" : "the focused element");

            string err = Terminal(action, a);
            if (err != null) return err;
            long target = last != null && last.Window != null ? last.Window.Handle : 0;
            switch (action)
            {
                case "click":
                case "double_click":
                case "right_click":
                    if (!hasPoint) return "click needs an id or x,y.";
                    err = ClickOn(e, target, ref x, ref y, action == "right_click", action == "double_click");
                    if (err == null) return action.Replace('_', ' ') + "ed " + what;
                    object cp;   // it's only covered, so press it without the mouse
                    if (action == "click" && ae != null && ae.TryGetCurrentPattern(InvokePattern.Pattern, out cp)) { ((InvokePattern)cp).Invoke(); return "invoked " + what + ", because something covers it"; }
                    return err;
                case "invoke":
                    if (ae == null) return "invoke needs an element id.";
                    object ip;
                    if (ae.TryGetCurrentPattern(InvokePattern.Pattern, out ip)) { ((InvokePattern)ip).Invoke(); return "invoked " + what; }
                    return ClickOn(e, target, ref x, ref y, false, false) ?? "no invoke support, clicked " + what + " instead";
                case "focus":
                    if (ae == null) return "focus needs an element id.";
                    ae.SetFocus();
                    return "focused " + what;
                case "set_text":
                {
                    bool cut;
                    string text = Json.GetString(a, "text") ?? "", typed = Guard.Typed(text, out cut);
                    if (ae == null) return "set_text needs an element id.";
                    if (e.Password && !AllowPasswords) return "That is a password field. live-screen never types or reads passwords; the user enters it.";
                    object vp;
                    if (ae.TryGetCurrentPattern(ValuePattern.Pattern, out vp) && !((ValuePattern)vp).Current.IsReadOnly)
                    { ((ValuePattern)vp).SetValue(text); return "set text of " + what; }
                    ae.SetFocus();
                    Thread.Sleep(60);
                    err = Terminal(action, a) ?? Password(last);
                    if (err != null) return err;
                    // not by pressing Delete here: in a list of files or a spreadsheet that would delete all of it
                    if (typed.Length == 0) return "This can't be emptied with set_text, so nothing was changed. If it is a text box, click in it, then press Ctrl+A and Delete.";
                    Input.Keys("Ctrl+A");
                    Input.Type(typed, InSheet());
                    return "typed into " + what + " (replacing its text)" + (cut ? LeftOut : "");
                }
                case "type":
                {
                    bool cut;
                    string text = Guard.Typed(Json.GetString(a, "text"), out cut);
                    if (e != null && e.Password && !AllowPasswords) return "That is a password field. live-screen never types or reads passwords; the user enters it.";
                    if (ae != null)
                    {
                        try { ae.SetFocus(); }
                        catch { err = ClickOn(e, target, ref x, ref y, false, false); if (err != null) return err + " Nothing was typed."; }
                        Thread.Sleep(60);
                    }
                    else if (hasPoint)
                    {
                        err = ClickOn(null, target, ref x, ref y, false, false);
                        if (err != null) return err + " Nothing was typed.";
                        Thread.Sleep(60);
                    }
                    err = Terminal(action, a) ?? Password(last);   // the window in front may be another one by now
                    if (err != null) return err;
                    Input.Type(text, InSheet());
                    return "typed " + text.Length + " characters into " + what + (cut ? LeftOut : "");
                }
                case "key":
                {
                    string keys = Json.GetString(a, "keys") ?? Json.GetString(a, "text") ?? "";
                    if (ae != null)
                    {
                        try { ae.SetFocus(); }
                        catch (Exception ex) { return "Couldn't put the keyboard on " + what + " (" + ex.Message.Trim() + "), so " + keys + " was not pressed."; }
                        Thread.Sleep(40);
                    }
                    if (!Guard.KeyIsSafeInPassword(keys))
                    {
                        err = Password(last);
                        if (err != null) return err;
                    }
                    return Input.Keys(keys) ?? "pressed " + keys;
                }
                case "toggle": return Pattern(ae, TogglePattern.Pattern, what, delegate(object p) { ((TogglePattern)p).Toggle(); }, "toggled");
                case "expand": return Pattern(ae, ExpandCollapsePattern.Pattern, what, delegate(object p) { ((ExpandCollapsePattern)p).Expand(); }, "expanded");
                case "collapse": return Pattern(ae, ExpandCollapsePattern.Pattern, what, delegate(object p) { ((ExpandCollapsePattern)p).Collapse(); }, "collapsed");
                case "select": return Pattern(ae, SelectionItemPattern.Pattern, what, delegate(object p) { ((SelectionItemPattern)p).Select(); }, "selected");
                case "scroll_into_view": return Pattern(ae, ScrollItemPattern.Pattern, what, delegate(object p) { ((ScrollItemPattern)p).ScrollIntoView(); }, "scrolled to");
                case "scroll":
                {
                    var over = e;
                    if (!hasPoint)
                    {
                        var fg = Foreground();
                        if (fg == null) return "nothing to scroll";
                        over = new Element { Rect = fg.Rect };
                        target = fg.Handle;
                    }
                    err = Clear(over, target, ref x, ref y);
                    if (err != null) return err;
                    int amount = Json.GetInt(a, "amount", -3);
                    Input.Wheel(x, y, amount);
                    return "scrolled " + (amount < 0 ? "down " + (-amount) : "up " + amount) + " at (" + x + "," + y + ")";
                }
                default: return "unknown action: " + action;
            }
        }

        static string Pattern(AutomationElement ae, AutomationPattern pat, string what, Action<object> run, string verb)
        {
            if (ae == null) return verb + " needs an element id.";
            object p;
            if (!ae.TryGetCurrentPattern(pat, out p)) return what + " doesn't support that. Try click instead.";
            run(p);
            return verb + " " + what;
        }

        public static bool AllowPasswords;   // set when the owner turned that rule off
        public static bool NoTerminals;      // set while that rule is on
        public static int OwnerPid;          // the app that started this, or 0

        const string LeftOut = ". Left out the line break at the end, because it could send it. Press Enter with the key action if you mean to";

        // Null if it's fine to type where the keyboard is now.
        static string Password(Snapshot last)
        {
            if (AllowPasswords) return null;
            const string no = "The focused field is a password field. live-screen never types passwords; the user enters it.";
            for (int i = 0; ; i++)
            {
                try
                {
                    var f = AutomationElement.FocusedElement;
                    if (f == null) return null;
                    if (f.Current.IsPassword) return no;
                    if (last == null) return null;
                    string id = Join(f.GetRuntimeId());   // one that was a password box until someone pressed "show"
                    foreach (var e in last.Elements) if (e.Password && e.RuntimeId == id) return no;
                    return null;
                }
                catch (Exception)
                {
                    if (i == 2) return "Couldn't tell whether the keyboard is in a password field, so nothing was typed. Try again, or ask the user to do it.";
                    Thread.Sleep(60);
                }
            }
        }

        bool InSheet()
        {
            var w = Foreground();
            return w != null && Guard.IsSheet(w.Process, w.Title);
        }

        static string Join(int[] id)
        {
            return id == null ? "" : string.Join(".", Array.ConvertAll(id, delegate(int i) { return i.ToString(CultureInfo.InvariantCulture); }));
        }

        // The rule against terminals, checked against the window in front right now. Null if it's fine.
        string Terminal(string action, Dictionary<string, object> a)
        {
            if (!NoTerminals) return null;
            IntPtr h = Native.GetForegroundWindow();
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            string process = h == IntPtr.Zero ? "" : ProcName((int)pid);
            var cls = new StringBuilder(64);
            Native.GetClassName(h, cls, cls.Capacity);
            bool runBox = cls.ToString() == "#32770" && process.Equals("explorer", StringComparison.OrdinalIgnoreCase)
                && Native.FindWindowEx(h, IntPtr.Zero, "ComboBox", null) != IntPtr.Zero;   // the other dialogs of Explorer have no list to type in
            if (cls.ToString() == "ConsoleWindowClass") process = "conhost";   // it goes by the program in it, such as python or ssh
            return Guard.Terminal(process, runBox, action, Json.GetString(a, "keys") ?? Json.GetString(a, "text"));
        }

        // What is under a point that isn't what Claude means to click, or null if it's fine. target: the window the element is in, or 0.
        static string Covers(int x, int y, long target)
        {
            IntPtr hit = Native.WindowFromPoint(new Native.POINT { X = x, Y = y });
            IntPtr root = Native.GetAncestor(hit, 2 /*GA_ROOT*/);
            if (root == IntPtr.Zero || (Native.GetWindowLongPtr(root, -20).ToInt64() & 0x20) != 0) return null;   // nothing, or clicks go through it
            uint pid, wanted;
            Native.GetWindowThreadProcessId(root, out pid);
            if (OwnerPid != 0 && pid == OwnerPid) return "the box that the user talks to you with";
            if (target == 0 || root.ToInt64() == target || Native.GetAncestor(hit, 3 /*GA_ROOTOWNER*/).ToInt64() == target) return null;
            Native.GetWindowThreadProcessId(new IntPtr(target), out wanted);
            if (pid == wanted) return null;   // a menu or a list of the same app
            var title = new StringBuilder(128);
            Native.GetWindowText(root, title, title.Capacity);
            return title.Length > 0 ? "the window " + Fmt.Quote(title.ToString(), 60) : "another window";
        }

        // Finds a point that can be clicked: the one asked for, or for an element any part of it that is in view. Returns what is wrong, or null.
        static string Clear(Element e, long target, ref int x, ref int y)
        {
            if (e == null)
            {
                if (!Native.OnScreen(x, y)) return "(" + x + "," + y + ") is off screen.";
                string over = Covers(x, y, 0);   // with plain coordinates Claude may mean any window, just never its own box
                return over == null ? null : "(" + x + "," + y + ") is under " + over + ", so nothing was clicked. Use an element id with invoke, or scroll it into view.";
            }
            string covered = null;
            foreach (var p in Guard.Spots(e.Rect))
            {
                if (!Native.OnScreen(p.Key, p.Value)) continue;
                string over = Covers(p.Key, p.Value, target);
                if (over == null) { x = p.Key; y = p.Value; return null; }
                covered = covered ?? over;
            }
            return covered == null ? "That is off screen. Try scroll_into_view first." : "That is under " + covered + ", so nothing was clicked. Try invoke, scroll it into view, or use the keyboard.";
        }

        static string ClickOn(Element e, long target, ref int x, ref int y, bool right, bool dbl)
        {
            string err = Clear(e, target, ref x, ref y);
            if (err == null) Input.Click(x, y, right, dbl);
            return err;
        }

        public string ReadAll(Element e)
        {
            const int max = 20000;
            var ae = e.Native as AutomationElement;
            string best = e.Name ?? "";
            if (ae != null)
            {
                if (ae.Current.IsPassword) return "";
                object p;
                string s = null;
                if (ae.TryGetCurrentPattern(TextPattern.Pattern, out p)) s = ((TextPattern)p).DocumentRange.GetText(max);
                if (string.IsNullOrEmpty(s) && ae.TryGetCurrentPattern(ValuePattern.Pattern, out p)) s = ((ValuePattern)p).Current.Value;
                if (!string.IsNullOrEmpty(s)) best = s;
            }
            return best.Length > max ? best.Substring(0, max) + "\u2026" : best;
        }
    }

    // Mouse and keyboard through SendInput. Typing uses Unicode key events, so no
    // keyboard layout guessing; nothing here ever reads keys.
    public static class Input
    {
        public static void Click(int x, int y, bool right, bool dbl)
        {
            Native.SetCursorPos(x, y);   // some apps want to see the mouse arrive first
            Thread.Sleep(30);
            if (Native.GetSystemMetrics(23 /*SWAPBUTTON*/) != 0) right = !right;   // SendInput presses physical buttons
            uint down = right ? 0x0008u : 0x0002u, up = right ? 0x0010u : 0x0004u;
            int times = dbl ? 2 : 1;
            for (int i = 0; i < times; i++)
            {
                Send(MoveTo(x, y), Mouse(down, 0), Mouse(up, 0));   // in one go, so a nudge of the real mouse can't come in between
                if (dbl) Thread.Sleep(40);
            }
        }

        public static void Wheel(int x, int y, int notches)
        {
            Native.SetCursorPos(x, y);
            Thread.Sleep(20);
            Send(Mouse(0x0800 /*WHEEL*/, notches * 120));
        }

        public static void Type(string text, bool sheet)
        {
            var list = new List<Native.INPUT>();
            foreach (char c in text)
            {
                if (c == '\n')   // Shift+Enter, because Enter alone sends the message in most chats
                {
                    if (!sheet) list.Add(Key(0x10, false));
                    list.Add(Key(0x0D, false)); list.Add(Key(0x0D, true));
                    if (!sheet) list.Add(Key(0x10, true));
                    continue;
                }
                if (c == '\r') continue;
                list.Add(Uni(c, false));
                list.Add(Uni(c, true));
            }
            // Send in small batches so slow apps keep up.
            for (int i = 0; i < list.Count; i += 40)
            {
                Send(list.GetRange(i, Math.Min(40, list.Count - i)).ToArray());
                Thread.Sleep(10);
            }
        }

        static readonly Dictionary<string, ushort> Named = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase) {
            { "enter", 0x0D }, { "return", 0x0D }, { "tab", 0x09 }, { "esc", 0x1B }, { "escape", 0x1B }, { "backspace", 0x08 },
            { "delete", 0x2E }, { "del", 0x2E }, { "insert", 0x2D }, { "space", 0x20 }, { "up", 0x26 }, { "down", 0x28 },
            { "left", 0x25 }, { "right", 0x27 }, { "home", 0x24 }, { "end", 0x23 }, { "pageup", 0x21 }, { "pagedown", 0x22 },
            { "ctrl", 0x11 }, { "control", 0x11 }, { "shift", 0x10 }, { "alt", 0x12 }, { "win", 0x5B }, { "windows", 0x5B },
            { "menu", 0x5D }, { "printscreen", 0x2C } };

        // "Ctrl+Shift+S", "Enter", "Alt+F4". Returns an error message or null.
        public static string Keys(string combo)
        {
            if (string.IsNullOrEmpty(combo)) return "no keys given";
            if (combo == "+" || combo.EndsWith("++", StringComparison.Ordinal)) combo = combo.Substring(0, combo.Length - 1) + "plus";
            var parts = combo.Split('+');
            var vks = new List<ushort>();
            foreach (var raw in parts)
            {
                string p = raw.Trim();
                if (p.Length == 0) continue;
                if (p.Equals("plus", StringComparison.OrdinalIgnoreCase)) p = "+";
                ushort vk;
                if (Named.TryGetValue(p, out vk)) { vks.Add(vk); continue; }
                if (p.Length >= 2 && (p[0] == 'F' || p[0] == 'f'))
                {
                    int n;
                    if (int.TryParse(p.Substring(1), out n) && n >= 1 && n <= 24) { vks.Add((ushort)(0x6F + n)); continue; }
                }
                if (p.Length == 1)
                {
                    char c = char.ToUpperInvariant(p[0]);
                    if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) { vks.Add(c); continue; }
                    short s = Native.VkKeyScan(p[0]);
                    if (s != -1)
                    {
                        // The high byte says which modifiers this layout needs for the character.
                        if ((s & 0x100) != 0 && !vks.Contains(0x10)) vks.Add(0x10);
                        if ((s & 0x200) != 0 && !vks.Contains(0x11)) vks.Add(0x11);
                        if ((s & 0x400) != 0 && !vks.Contains(0x12)) vks.Add(0x12);
                        vks.Add((ushort)(s & 0xFF));
                        continue;
                    }
                }
                return "don't know the key \"" + p + "\"";
            }
            if (vks.Count == 0) return "no keys given";
            if (vks.Contains(0x2C)) return "PrintScreen is not allowed (screenshots go through screen_glance).";
            var list = new List<Native.INPUT>();
            foreach (var v in vks) list.Add(Key(v, false));
            for (int i = vks.Count - 1; i >= 0; i--) list.Add(Key(vks[i], true));
            Send(list.ToArray());
            return null;
        }

        static Native.INPUT MoveTo(int x, int y)
        {
            var i = Mouse(0x0001u | 0x8000u | 0x4000u, 0);   // MOVE, ABSOLUTE, over all screens
            i.U.mi.dx = Guard.Absolute(x, Native.GetSystemMetrics(76), Native.GetSystemMetrics(78));
            i.U.mi.dy = Guard.Absolute(y, Native.GetSystemMetrics(77), Native.GetSystemMetrics(79));
            return i;
        }

        static Native.INPUT Mouse(uint flags, int data)
        {
            var i = new Native.INPUT { type = 0 };
            i.U.mi.dwFlags = flags;
            i.U.mi.mouseData = data;
            return i;
        }

        static Native.INPUT Key(ushort vk, bool up)
        {
            var i = new Native.INPUT { type = 1 };
            i.U.ki.wVk = vk;
            uint f = up ? 0x0002u : 0u;
            if (vk == 0x26 || vk == 0x28 || vk == 0x25 || vk == 0x27 || vk == 0x24 || vk == 0x23 || vk == 0x21 || vk == 0x22 || vk == 0x2E || vk == 0x2D)
                f |= 0x0001; // EXTENDEDKEY
            i.U.ki.dwFlags = f;
            return i;
        }

        static Native.INPUT Uni(char c, bool up)
        {
            var i = new Native.INPUT { type = 1 };
            i.U.ki.wScan = c;
            i.U.ki.dwFlags = 0x0004u | (up ? 0x0002u : 0u); // UNICODE
            return i;
        }

        static void Send(params Native.INPUT[] inputs)
        {
            if (Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT))) != inputs.Length)
                throw new InvalidOperationException("Windows blocked the mouse/keyboard input (is the PC locked or showing an admin prompt?).");
        }
    }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public int mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion U; }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        public static bool OnScreen(int x, int y) { return MonitorFromPoint(new POINT { X = x, Y = y }, 0) != IntPtr.Zero; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint kind);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern short VkKeyScan(char c);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int v);
        [DllImport("gdi32.dll")] public static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] public static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] public static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr64(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern IntPtr GetWindowLong32(IntPtr h, int i);
        public static IntPtr GetWindowLongPtr(IntPtr h, int i) { return IntPtr.Size == 8 ? GetWindowLongPtr64(h, i) : GetWindowLong32(h, i); }

        // So UI Automation rectangles, screen captures and the mouse all use the
        // same real (physical) pixels on scaled displays.
        public static void MakeDpiAware()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }
            try { if (SetProcessDpiAwareness(2) == 0) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }
    }
}
