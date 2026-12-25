// Claude Live Screen for Windows - the "watcher". Polls cheaply (foreground
// window + a tiny grayscale thumbnail), and only when something actually changed
// does it read the UI tree again and log a text diff. Idle screen = no events.
// Platform-free: talks to the screen through IScreen, so it is unit-tested.
using System;
using System.Collections.Generic;
using System.Threading;

namespace ClaudeLiveScreen
{
    public class GlanceOptions
    {
        public string Area = "auto";     // auto | window | screen | changed | region
        public Box Region;
        public int MaxEdge = 768;
        public int Quality = 55;
        public bool Grayscale;
    }

    public class GlanceImage
    {
        public byte[] Jpeg;
        public int W, H;                 // image size
        public Box Source;               // screen area it shows
        public Thumb Thumb;              // for duplicate detection
    }

    public class OcrLine
    {
        public string Text;
        public Box Rect;
    }

    public class OcrResult
    {
        public List<OcrLine> Lines = new List<OcrLine>();
        public string Engine = "";
        public string Error;
        public double Millis;
    }

    public interface IScreen
    {
        WindowInfo Foreground();
        List<WindowInfo> TopWindows(int max);
        Box VirtualScreen();
        Snapshot Snap(WindowInfo w, int maxElements, int budgetMs);
        Thumb Thumb(Box area, int w, int h);
        GlanceImage Glance(Box area, GlanceOptions o);
        OcrResult Ocr(Box area);
        string Act(Snapshot last, Dictionary<string, object> args);
        // Raised from UI Automation for focus moves and windows opening/closing.
        event Action<string, string> Signal;   // (kind, text)
        void StartEvents();
        void StopEvents();
    }

    public class Tracker
    {
        readonly IScreen screen;
        public readonly ChangeLog Log = new ChangeLog();
        public int PollMs = 200;
        public int SettleMs = 350;          // wait for the screen to stop moving
        public int MaxDirtyMs = 1500;       // ...but not longer than this
        public int VisualQuietMs = 5000;    // at most one "pixels only" note per window this often
        public int MaxElements = 400;
        public int SnapBudgetMs = 1500;
        public int DiffLines = 30;

        readonly object snapGate = new object();
        Snapshot lastSnap;
        WindowInfo lastFg;
        Thumb lastThumb;
        DateTime dirtySince = DateTime.MinValue, lastMove = DateTime.MinValue, lastVisualNote = DateTime.MinValue;
        Box dirtyBox;
        bool dirty;
        Thread thread;
        volatile bool running;
        public Box LastChangedBox;          // screen area of the latest visual change
        public DateTime LastChangedAt = DateTime.MinValue;

        // Element ids stay the same across snapshots of a window, so an id Claude saw
        // earlier still means the same element (or is unknown), never a different one.
        Dictionary<string, string> idMap = new Dictionary<string, string>();
        long idWindow;
        static int nextId;                  // never restarts: an old id must not name a new element
        long snapStarted, snapStored;       // so a slow, older read can't replace a newer one

        public Tracker(IScreen screen) { this.screen = screen; }

        void Stabilize(Snapshot s)
        {
            if (s == null || s.Window == null) return;
            lock (snapGate)
            {
                if (s.Window.Handle != idWindow || idMap.Count > 20000)
                {
                    idMap = new Dictionary<string, string>();
                    idWindow = s.Window.Handle;
                }
                var seen = new Dictionary<string, int>();
                var total = new Dictionary<string, int>();
                int owned = 0, kept = 0;
                foreach (var e in s.Elements)
                {
                    int c; total.TryGetValue(e.Key, out c); total[e.Key] = c + 1;
                    if (string.IsNullOrEmpty(e.RuntimeId)) continue;
                    owned++;
                    if (idMap.ContainsKey(e.Key + "@" + e.RuntimeId)) kept++;
                }
                // Some apps give new runtime ids on every read. In those, a name that was always unique keeps its id.
                bool renewed = kept * 2 < owned;
                foreach (var e in s.Elements)
                {
                    int n;
                    seen.TryGetValue(e.Key, out n);
                    seen[e.Key] = n + 1;
                    // Windows' own id tells rows with the same button apart; their order doesn't once a row is gone.
                    bool own = !string.IsNullOrEmpty(e.RuntimeId);
                    string k = e.Key + (own ? "@" + e.RuntimeId : "#" + n), only, id;
                    bool known = idMap.TryGetValue("only " + e.Key, out only);
                    if (!idMap.TryGetValue(k, out id))
                    {
                        bool same = own && renewed && total[e.Key] == 1 && !string.IsNullOrEmpty(only);
                        if (same) idMap.Remove(idMap["last " + e.Key]);   // two elements must never share an id
                        id = same ? only
                            : "e" + Interlocked.Increment(ref nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        idMap[k] = id;
                    }
                    if (own) idMap["only " + e.Key] = total[e.Key] == 1 && (!known || only == id) ? id : "";
                    if (own && total[e.Key] == 1) idMap["last " + e.Key] = k;
                    e.Id = id;
                }
            }
        }

        public Snapshot LastSnapshot { get { lock (snapGate) return lastSnap; } }

        public void Start()
        {
            if (running) return;
            running = true;
            screen.Signal += OnSignal;
            try { screen.StartEvents(); } catch (Exception ex) { Log.Add("info", "UI Automation events unavailable (" + ex.Message + "), polling only"); }
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "screen-tracker";
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            screen.Signal -= OnSignal;
            try { screen.StopEvents(); } catch { }
        }

        void OnSignal(string kind, string text)
        {
            Log.Add(kind, text);
            MarkDirty(new Box(0, 0, 0, 0));
        }

        void MarkDirty(Box area)
        {
            lock (snapGate)
            {
                if (!dirty) { dirty = true; dirtySince = DateTime.UtcNow; dirtyBox = area; }
                else dirtyBox = Box.Union(dirtyBox, area);
                lastMove = DateTime.UtcNow;
            }
        }

        void Loop()
        {
            while (running)
            {
                try { Tick(); }
                catch (Exception ex) { Log.Add("info", "watcher hiccup: " + ex.Message); Thread.Sleep(1000); }
                Thread.Sleep(PollMs);
            }
        }

        // One polling step. Public so tests can drive it without a thread.
        public void Tick()
        {
            var fg = screen.Foreground();
            if (fg == null) return;

            if (lastFg == null || fg.Handle != lastFg.Handle)
            {
                Log.Add("window", "now in " + fg.Describe());
                lastFg = fg;
                lastThumb = null;
                // Drop the old window's area, and read again soon: a new window is often still loading.
                lock (snapGate) dirty = false;
                MarkDirty(new Box(0, 0, 0, 0));
                RefreshSnapshot(fg, true);
                return;
            }
            if (fg.Title != lastFg.Title || !SameBox(fg.Rect, lastFg.Rect))
            {
                if (!SameBox(fg.Rect, lastFg.Rect)) lastThumb = null;
                lastFg = fg;
                MarkDirty(fg.Rect);
            }

            if (!fg.Minimized && !fg.Rect.IsEmpty)
            {
                var area = fg.Rect.Intersect(screen.VirtualScreen());
                if (!area.IsEmpty)
                {
                    var t = screen.Thumb(area, 64, 40);
                    if (t != null)
                    {
                        if (lastThumb != null)
                        {
                            Box ch;
                            double frac = Thumb.Diff(lastThumb, t, 12, out ch);
                            if (frac > 0.004)
                            {
                                LastChangedBox = ch;
                                LastChangedAt = DateTime.UtcNow;
                                MarkDirty(ch);
                            }
                        }
                        lastThumb = t;
                    }
                }
            }

            bool go;
            Box box;
            lock (snapGate)
            {
                var now = DateTime.UtcNow;
                go = dirty && ((now - lastMove).TotalMilliseconds >= SettleMs || (now - dirtySince).TotalMilliseconds >= MaxDirtyMs);
                box = dirtyBox;
                if (go) dirty = false;
            }
            if (go) DiffNow(fg, box);
        }

        void DiffNow(WindowInfo fg, Box changedArea)
        {
            Snapshot before = LastSnapshot;
            Snapshot after = RefreshSnapshot(fg, false);
            if (after == null) return;
            var lines = SnapshotDiff.Compare(before, after, DiffLines);
            if (lines.Count > 0)
            {
                Log.Add("ui", string.Join("\n  ", lines.ToArray()));
            }
            else if (!changedArea.IsEmpty && (DateTime.UtcNow - lastVisualNote).TotalMilliseconds >= VisualQuietMs)
            {
                lastVisualNote = DateTime.UtcNow;
                Log.Add("visual", "pixels changed at (" + changedArea + ") with no text/UI change (video, game or canvas?). screen_read gives OCR text there; screen_glance gives a small picture.");
            }
        }

        Snapshot RefreshSnapshot(WindowInfo fg, bool announce)
        {
            Snapshot s = null;
            long n = Interlocked.Increment(ref snapStarted);
            try { s = screen.Snap(fg, MaxElements, SnapBudgetMs); }
            catch (Exception ex) { Log.Add("info", "could not read UI of " + fg.Process + ": " + ex.Message); }
            if (s == null) return null;
            Stabilize(s);
            Store(s, n);
            if (announce)
            {
                int interactive = 0;
                foreach (var e in s.Elements) if (e.Focusable) interactive++;
                Log.Add("ui", s.Elements.Count + " readable elements (" + interactive + " clickable/typeable). screen_now lists them.");
            }
            return s;
        }

        void Store(Snapshot s, long n)
        {
            lock (snapGate) if (n > snapStored) { snapStored = n; lastSnap = s; }
        }

        // Fresh snapshot on demand (screen_now). Updates the baseline too, but not lastFg:
        // only Tick may, or it would never report the window switch.
        public Snapshot SnapNow()
        {
            var fg = screen.Foreground();
            if (fg == null) return null;
            long n = Interlocked.Increment(ref snapStarted);
            var s = screen.Snap(fg, MaxElements, SnapBudgetMs);
            Stabilize(s);
            Store(s, n);
            return s;
        }

        static bool SameBox(Box a, Box b) { return a.X == b.X && a.Y == b.Y && a.W == b.W && a.H == b.H; }
    }
}
