// Claude Live Screen for Windows - platform-free model: elements, snapshots,
// snapshot diffs, thumbnail change detection, the change log, and formatting.
// Written for C# 5 so it compiles with the csc.exe that ships with Windows.
// Nothing in this file touches Windows APIs, so it is unit-tested on any OS.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
            string t = Fmt.Clip(Title, 90);
            return (string.IsNullOrEmpty(Process) ? "?" : Process) + " \"" + t + "\" @(" + Rect + ")";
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
            if (Name.Length > 0) sb.Append(" \"").Append(Fmt.Clip(Name, 80)).Append('"');
            if (!Rect.IsEmpty) sb.AppendFormat(CultureInfo.InvariantCulture, " @({0},{1})", Rect.CX, Rect.CY);
            if (Password) sb.Append(" [password, hidden]");
            else if (!string.IsNullOrEmpty(Value) && Value != Name) sb.Append(" value=\"").Append(Fmt.Clip(Value, 120)).Append('"');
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
        public bool Truncated;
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
            if (Truncated) sb.Append("(element list was cut short to stay fast)\n");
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
                lines.Add("title: \"" + Fmt.Clip(before.Window.Title, 60) + "\" -> \"" + Fmt.Clip(after.Window.Title, 60) + "\"");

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
                    changed.Add("~ " + e.Role + " \"" + Fmt.Clip(e.Name, 50) + "\" value: \"" + Fmt.Clip(old.Value ?? "", 50) + "\" -> \"" + Fmt.Clip(e.Value ?? "", 80) + "\" @(" + e.Rect.CX + "," + e.Rect.CY + ")");
                else if (old.State != e.State)
                    changed.Add("~ " + e.Role + " \"" + Fmt.Clip(e.Name, 50) + "\" " + (old.State ?? "-") + " -> " + (e.State ?? "-"));
                else if (old.Disabled != e.Disabled)
                    changed.Add("~ " + e.Role + " \"" + Fmt.Clip(e.Name, 50) + "\" now " + (e.Disabled ? "disabled" : "enabled"));
                else if (!old.Focused && e.Focused)
                    changed.Add("~ focus -> " + e.Line(false));
                else if (Math.Abs(old.Rect.CX - e.Rect.CX) > 40 || Math.Abs(old.Rect.CY - e.Rect.CY) > 40)
                    changed.Add("~ moved " + e.Role + " \"" + Fmt.Clip(e.Name, 50) + "\" -> @(" + e.Rect.CX + "," + e.Rect.CY + ")");
            }
            foreach (var kv in a) if (!b.ContainsKey(kv.Key)) removed.Add(kv.Value);

            // Lots of moves at once is a scroll; say so once instead of listing each.
            int moved = 0;
            foreach (var c in changed) if (c.StartsWith("~ moved ", StringComparison.Ordinal)) moved++;
            if (moved >= 6)
            {
                changed.RemoveAll(c => c.StartsWith("~ moved ", StringComparison.Ordinal));
                changed.Add("~ " + moved + " elements moved (scrolled or re-laid out)");
            }

            foreach (var e in added) lines.Add("+ " + e.Line(withIds));
            foreach (var e in removed) lines.Add("- " + e.Line(false));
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
}
