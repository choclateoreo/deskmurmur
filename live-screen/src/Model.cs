// Claude Live Screen for Windows - platform-free model: elements, snapshots,
// snapshot diffs, thumbnail change detection, the change log, and formatting.
// Written for C# 5 so it compiles with the csc.exe that ships with Windows.
// Nothing in this file touches Windows APIs, so it is unit-tested on any OS.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ClaudeLiveScreen
{
    public struct Box
    {
        public int X, Y, W, H;
        public Box(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        public bool IsEmpty { get { return W <= 0 || H <= 0; } }
        public int CX { get { return X + W / 2; } }
        public int CY { get { return Y + H / 2; } }
        public int Right { get { return X + W; } }
        public int Bottom { get { return Y + H; } }
        public static Box Union(Box a, Box b)
        {
            if (a.IsEmpty) return b;
            if (b.IsEmpty) return a;
            int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
            return new Box(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
        }
        public Box Intersect(Box o)
        {
            int x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
            int r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
            if (r <= x || b <= y) return new Box(0, 0, 0, 0);
            return new Box(x, y, r - x, b - y);
        }
        public Box Inflate(int m) { return new Box(X - m, Y - m, W + 2 * m, H + 2 * m); }
        public bool Contains(int px, int py) { return px >= X && py >= Y && px < Right && py < Bottom; }
        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0},{1} {2}x{3}", X, Y, W, H);
        }
    }

    public class WindowInfo
    {
        public long Handle;
        public string Title = "";
        public string Process = "";
        public int Pid;
        public Box Rect;
        public bool Minimized;

        public string Describe()
        {
            string t = Fmt.Quote(Title, 90);
            return (string.IsNullOrEmpty(Process) ? "?" : Process) + " " + t + " @(" + Rect + ")";
        }
    }

    public class Element
    {
        public string Id;            // e1, e2 ... (per snapshot)
        public string Role = "";     // button, edit, text, ...
        public string Name = "";
        public string Value;         // null if none; never set for password fields
        public string AutomationId = "";
        public string RuntimeId = ""; // Windows' own id for this element while it exists
        public Box Rect;
        public bool Focused, Disabled, Password, Focusable;
        public string State;         // checked / unchecked / expanded / collapsed / selected, or null
        public object Native;        // platform handle for actions (AutomationElement on Windows)

        public string Key { get { return Role + "|" + Name + "|" + AutomationId; } }

        public string Line(bool withId)
        {
            var sb = new StringBuilder();
            if (withId && Id != null) sb.Append(Id).Append(' ');
            sb.Append(Role);
            if (Name.Length > 0) sb.Append(' ').Append(Fmt.Quote(Name, 80));
            if (!Rect.IsEmpty) sb.AppendFormat(CultureInfo.InvariantCulture, " @({0},{1})", Rect.CX, Rect.CY);
            if (Password) sb.Append(" [password, hidden]");
            else if (!string.IsNullOrEmpty(Value) && Value != Name) sb.Append(" value=").Append(Fmt.Quote(Value, 120));
            if (State != null) sb.Append(" [").Append(State).Append(']');
            if (Focused) sb.Append(" [focused]");
            if (Disabled) sb.Append(" [disabled]");
            return sb.ToString();
        }
    }

    public class Snapshot
    {
        public WindowInfo Window;
        public List<Element> Elements = new List<Element>();
        public int Scanned;          // raw elements looked at
        public bool Truncated;       // there is more than what was read
        public bool Partial;         // and what is missing is down to luck: it took too long, or something changed while it was being read
        public double Millis;
        public DateTime Time = DateTime.Now;

        public Element Find(string id)
        {
            foreach (var e in Elements) if (e.Id == id) return e;
            return null;
        }

        public string Render(int maxLines)
        {
            var sb = new StringBuilder();
            if (Window != null) sb.Append("Window: ").Append(Window.Describe()).Append('\n');
            int n = 0;
            foreach (var e in Elements)
            {
                if (n >= maxLines) { sb.Append("... ").Append(Elements.Count - n).Append(" more (narrow it with screen_find)\n"); break; }
                sb.Append(e.Line(true)).Append('\n');
                n++;
            }
            if (Elements.Count == 0) sb.Append("(no readable UI elements: likely a game, video or canvas. Use screen_read for OCR text, or screen_glance.)\n");
            if (Truncated) sb.Append("(element list was cut short to stay fast, so there may be more on screen)\n");
            return sb.ToString();
        }
    }

    // Compares two snapshots of the same window and lists what changed.
    public static class SnapshotDiff
    {
        public static List<string> Compare(Snapshot before, Snapshot after, int maxLines, bool withIds = true)
        {
            var lines = new List<string>();
            if (after == null) return lines;
            if (before == null || before.Window == null || after.Window == null || before.Window.Handle != after.Window.Handle)
                return lines;
            if (before.Window.Title != after.Window.Title)
                lines.Add("title: " + Fmt.Quote(before.Window.Title, 60) + " -> " + Fmt.Quote(after.Window.Title, 60));

            var a = Index(before.Elements);
            var b = Index(after.Elements);
            var added = new List<Element>();
            var removed = new List<Element>();
            var changed = new List<string>();

            foreach (var kv in b)
            {
                Element old;
                if (!a.TryGetValue(kv.Key, out old)) { added.Add(kv.Value); continue; }
                var e = kv.Value;
                if (!e.Password && (old.Value ?? "") != (e.Value ?? ""))
                    changed.Add("~ " + e.Role + " " + Fmt.Quote(e.Name, 50) + " value: " + Fmt.Quote(old.Value, 50) + " -> " + Fmt.Quote(e.Value, 80) + " @(" + e.Rect.CX + "," + e.Rect.CY + ")");
                else if (old.State != e.State)
                    changed.Add("~ " + e.Role + " " + Fmt.Quote(e.Name, 50) + " " + (old.State ?? "-") + " -> " + (e.State ?? "-"));
                else if (old.Disabled != e.Disabled)
                    changed.Add("~ " + e.Role + " " + Fmt.Quote(e.Name, 50) + " now " + (e.Disabled ? "disabled" : "enabled"));
                else if (!old.Focused && e.Focused)
                    changed.Add("~ focus -> " + e.Line(false));
                else if (Math.Abs(old.Rect.CX - e.Rect.CX) > 40 || Math.Abs(old.Rect.CY - e.Rect.CY) > 40)
                    changed.Add("~ moved " + e.Role + " " + Fmt.Quote(e.Name, 50) + " -> @(" + e.Rect.CX + "," + e.Rect.CY + ")");
            }
            // A read that broke off doesn't show what is gone, or what is new after it.
            if (before.Partial) added.Clear();
            if (!after.Partial) foreach (var kv in a) if (!b.ContainsKey(kv.Key)) removed.Add(kv.Value);

            // Lots of moves at once is a scroll; say so once instead of listing each.
            int moved = 0;
            foreach (var c in changed) if (c.StartsWith("~ moved ", StringComparison.Ordinal)) moved++;
            if (moved >= 6)
            {
                changed.RemoveAll(c => c.StartsWith("~ moved ", StringComparison.Ordinal));
                changed.Add("~ " + moved + " elements moved (scrolled or re-laid out)");
            }

            foreach (var e in added) lines.Add("+ " + e.Line(withIds));
            foreach (var e in removed) lines.Add("- " + e.Line(false) + (after.Truncated ? " (or further down than what was read)" : ""));
            lines.AddRange(changed);

            if (lines.Count > maxLines)
            {
                int extra = lines.Count - maxLines;
                lines.RemoveRange(maxLines, extra);
                lines.Add("... and " + extra + " more changes (" + added.Count + " added, " + removed.Count + " removed in total)");
            }
            return lines;
        }

        static Dictionary<string, Element> Index(List<Element> list)
        {
            var d = new Dictionary<string, Element>();
            var seen = new Dictionary<string, int>();
            foreach (var e in list)
            {
                string k = e.Key;
                int n;
                seen.TryGetValue(k, out n);
                seen[k] = n + 1;
                if (n > 0) k = k + "#" + n;
                d[k] = e;
            }
            return d;
        }
    }

    // A tiny grayscale picture of a screen area, used only to notice change.
    public class Thumb
    {
        public int W, H;
        public byte[] Px;            // W*H luminance values
        public Box Source;           // screen area it was taken from

        // Fraction of cells (0..1) whose brightness changed by more than `threshold`,
        // and the screen box that holds them.
        public static double Diff(Thumb a, Thumb b, int threshold, out Box changed)
        {
            changed = new Box(0, 0, 0, 0);
            if (a == null || b == null || a.W != b.W || a.H != b.H || a.Px == null || b.Px == null) return 1.0;
            if (a.Source.X != b.Source.X || a.Source.Y != b.Source.Y || a.Source.W != b.Source.W || a.Source.H != b.Source.H)
            { changed = b.Source; return 1.0; }
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, count = 0;
            for (int y = 0; y < a.H; y++)
                for (int x = 0; x < a.W; x++)
                {
                    int i = y * a.W + x;
                    if (Math.Abs(a.Px[i] - b.Px[i]) > threshold)
                    {
                        count++;
                        if (x < minX) minX = x; if (y < minY) minY = y;
                        if (x > maxX) maxX = x; if (y > maxY) maxY = y;
                    }
                }
            if (count == 0) return 0;
            double sx = (double)a.Source.W / a.W, sy = (double)a.Source.H / a.H;
            int bx = a.Source.X + (int)Math.Floor(minX * sx);
            int by = a.Source.Y + (int)Math.Floor(minY * sy);
            int br = a.Source.X + (int)Math.Ceiling((maxX + 1) * sx);
            int bb = a.Source.Y + (int)Math.Ceiling((maxY + 1) * sy);
            changed = new Box(bx, by, br - bx, bb - by);
            return (double)count / (a.W * a.H);
        }
    }

    public class ChangeEvent
    {
        public long Seq;
        public DateTime Time;
        public string Kind;          // window, focus, ui, visual, opened, closed, info
        public string Text;

        public string Line()
        {
            return Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + Kind + ": " + Text;
        }
    }

    // Thread-safe ring buffer of changes with blocking waits.
    public class ChangeLog
    {
        readonly object gate = new object();
        readonly List<ChangeEvent> items = new List<ChangeEvent>();
        static long seq;             // shared, so cursors stay valid when the watcher restarts after idling
        public int Capacity = 500;
        public event Action<ChangeEvent> Added;

        public void Clear() { lock (gate) items.Clear(); }

        public long LastSeq { get { lock (gate) return Interlocked.Read(ref seq); } }

        public ChangeEvent Add(string kind, string text)
        {
            ChangeEvent e;
            lock (gate)
            {
                e = new ChangeEvent { Seq = Interlocked.Increment(ref seq), Time = DateTime.Now, Kind = kind, Text = text };
                items.Add(e);
                if (items.Count > Capacity) items.RemoveRange(0, items.Count - Capacity);
                Monitor.PulseAll(gate);
            }
            var h = Added;
            if (h != null) { try { h(e); } catch { } }
            return e;
        }

        public List<ChangeEvent> Since(long after)
        {
            lock (gate)
            {
                var r = new List<ChangeEvent>();
                foreach (var e in items) if (e.Seq > after) r.Add(e);
                return r;
            }
        }

        // Waits until something newer than `after` arrives, or the timeout passes.
        public List<ChangeEvent> WaitSince(long after, int timeoutMs, Func<ChangeEvent, bool> filter)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            lock (gate)
            {
                while (true)
                {
                    var r = new List<ChangeEvent>();
                    foreach (var e in items) if (e.Seq > after && (filter == null || filter(e))) r.Add(e);
                    if (r.Count > 0) return r;
                    int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) return r;
                    Monitor.Wait(gate, left);
                }
            }
        }
    }

    public static class Fmt
    {
        public static string Clip(string s, int max)
        {
            if (s == null) return "";
            s = s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            if (s.Length <= max) return s;
            return s.Substring(0, Math.Max(0, max - 1)) + "\u2026";
        }

        // In quotes, for text from the screen: a quote inside it can't end it early and fake what follows.
        public static string Quote(string s, int max) { return "\"" + Clip(s, max).Replace('"', '\'') + "\""; }

        // The role names Claude may use for the ones Windows has: "link" is "hyperlink", "menu item" is "menuitem".
        public static string Role(string s)
        {
            s = (s ?? "").Replace(" ", "").Replace("-", "").Replace("_", "").ToLowerInvariant();
            switch (s)
            {
                case "link": return "hyperlink";
                case "textbox": case "textfield": case "input": case "field": return "edit";
                case "tab": return "tabitem";
                case "dropdown": case "select": return "combobox";
                case "radio": return "radiobutton";
                case "label": return "text";
                case "option": return "listitem";
            }
            return s;
        }

        // Rough Claude vision token cost of an image of this size (pixels / 750).
        public static int ImageTokens(int w, int h) { return (int)Math.Ceiling(w * (double)h / 750.0); }

        // What a full-screen screenshot of this size costs after the usual downscale
        // (long edge <= 1568 and about 1.15 megapixels).
        public static int FullScreenshotTokens(int w, int h)
        {
            double s = 1.0;
            if (Math.Max(w, h) > 1568) s = Math.Min(s, 1568.0 / Math.Max(w, h));
            double mp = w * s * h * s;
            if (mp > 1150000) s *= Math.Sqrt(1150000 / mp);
            return ImageTokens((int)(w * s), (int)(h * s));
        }

        public static int TextTokens(string s) { return s == null ? 0 : (s.Length + 3) / 4; }
    }

    // What may be typed and pressed. Kept apart from Windows so it can be tested anywhere.
    public static class Guard
    {
        // Line breaks at the end are left out: in a chat, Enter sends. Returns the text with plain \n inside it.
        public static string Typed(string text, out bool cut)
        {
            string s = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            string t = s.TrimEnd('\n');
            cut = t.Length != s.Length;
            return t;
        }

        static List<string> Parts(string keys)
        {
            var parts = new List<string>();
            foreach (var raw in (keys ?? "").ToLowerInvariant().Split('+'))
            {
                string p = raw.Trim();
                if (p == "control") p = "ctrl";
                if (p == "windows") p = "win";
                if (p == "esc") p = "escape";
                if (p == "return") p = "enter";
                if (p == "del") p = "delete";
                parts.Add(p);   // "" stands for the + key itself
            }
            return parts;
        }

        static bool IsF(string p)
        {
            int n;
            return p.Length >= 2 && p[0] == 'f' && int.TryParse(p.Substring(1), out n);
        }

        // In a password box only keys that can't put anything in it: no letters, and no pasting.
        public static bool KeyIsSafeInPassword(string keys)
        {
            var parts = Parts(keys);
            if (parts.Count == 1 && parts[0] == "win") return true;
            foreach (var p in parts)
                switch (p)
                {
                    case "tab": case "enter": case "escape": case "backspace": case "delete": case "up": case "down": case "left": case "right":
                    case "home": case "end": case "pageup": case "pagedown": case "shift": case "ctrl": case "alt": break;
                    default: if (!IsF(p)) return false; break;
                }
            return true;
        }

        static readonly HashSet<string> Terminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "cmd", "powershell", "pwsh", "powershell_ise", "WindowsTerminal", "WindowsTerminalPreview", "conhost", "OpenConsole", "wsl", "wslhost", "bash", "git-bash",
            "mintty", "alacritty", "wezterm-gui", "ConEmu", "ConEmu64", "Hyper", "Tabby", "putty", "kitty", "ubuntu" };

        // In a spreadsheet Shift+Enter goes up a cell, so there a line break has to be a plain Enter.
        // Not in a chat about one, such as "Fix sales.xlsx - Claude", where that would send the message.
        public static bool IsSheet(string process, string title)
        {
            process = (process ?? "").ToLowerInvariant(); title = title ?? "";
            return process == "excel" || title.EndsWith("LibreOffice Calc", StringComparison.Ordinal)
                || Regex.IsMatch(title, @"\.xlsx$| - (Google Sheets|Microsoft Excel|Excel|WPS Office|ONLYOFFICE)\b", RegexOptions.IgnoreCase);
        }

        public const string NoTerminal = "The owner's rules don't allow terminals or the Run box, so nothing was done. Tell them if that is the only way.";

        // The rule against terminals, for what is about to happen in the window in front. Null if it's fine.
        // runBox: a small dialog of Windows Explorer, which is what the Run box is.
        public static string Terminal(string process, bool runBox, string action, string keys)
        {
            if (action == "key")
            {
                var parts = Parts(keys);
                if (parts.Contains("win") && (parts.Contains("r") || parts.Contains("x"))) return NoTerminal;   // Run, and the menu that lists terminals
            }
            if (Terminals.Contains(process ?? ""))
            {
                if (action == "key")
                {
                    var parts = Parts(keys);   // leaving or closing it is fine
                    if (parts.Contains("win") || parts.Contains("alt") && (parts.Contains("tab") || parts.Contains("f4") || parts.Contains("escape"))) return null;
                    return NoTerminal;
                }
                if (action == "type" || action == "set_text" || action == "right_click") return NoTerminal;   // a right click pastes there
            }
            if (runBox && (action == "type" || action == "set_text")) return NoTerminal;
            return null;
        }

        // A mouse position the way SendInput wants it: 0 to 65535 over all screens together. Rounded up, because Windows rounds down.
        public static int Absolute(int at, int start, int size)
        {
            return size <= 0 ? 0 : (int)(((long)(at - start) * 65536 + size - 1) / size);
        }

        // Places to click on something, best first: the middle, then others spread over it.
        public static List<KeyValuePair<int, int>> Spots(Box b)
        {
            var list = new List<KeyValuePair<int, int>>();
            list.Add(new KeyValuePair<int, int>(b.CX, b.CY));
            foreach (int y in new[] { 50, 20, 80 })
                foreach (int x in new[] { 50, 30, 70, 10, 90 })
                {
                    var p = new KeyValuePair<int, int>(b.X + b.W * x / 100, b.Y + b.H * y / 100);
                    if (!list.Contains(p)) list.Add(p);
                }
            return list;
        }
    }
}
