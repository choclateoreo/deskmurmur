// Tests for the parts of live-screen that don't need Windows: JSON, diffs, change detection, the watcher, the MCP server,
// what may be typed and pressed, the hooks and the settings editors. They run against a pretend screen.
//
// On Windows, in this folder, with the compiler that Windows has:
//   & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:Tests.exe Tests.cs ..\src\Json.cs ..\src\Model.cs ..\src\Tracker.cs ..\src\Config.cs ..\src\Mcp.cs ..\src\Hooks.cs; .\Tests.exe
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using ClaudeLiveScreen;

public class FakeScreen : IScreen
{
    public event Action<string, string> Signal;
    public WindowInfo Fg = new WindowInfo { Handle = 100, Title = "Notes", Process = "notepad", Rect = new Box(0, 0, 800, 600) };
    public List<Element> Elements = new List<Element>();
    public byte Shade = 10;
    public int Glances, Snaps;
    public bool Truncated, Partial, MusicOpen = true;
    public List<string> Acts = new List<string>();

    public WindowInfo Foreground() { return Fg; }
    public List<WindowInfo> TopWindows(int max, bool dialogs)
    {
        var l = new List<WindowInfo> { Fg };
        if (MusicOpen) l.Add(new WindowInfo { Handle = 200, Title = "Music", Process = "spotify", Rect = new Box(10, 10, 300, 300) });
        return l;
    }
    public Box VirtualScreen() { return new Box(0, 0, 1920, 1080); }
    public Snapshot Snap(WindowInfo w, int maxElements, int budgetMs)
    {
        Snaps++;
        var s = new Snapshot { Window = new WindowInfo { Handle = Fg.Handle, Title = Fg.Title, Process = Fg.Process, Rect = Fg.Rect }, Truncated = Truncated, Partial = Partial };
        int i = 1;
        foreach (var e in Elements)
        {
            var c = new Element { Id = "e" + i++, Role = e.Role, Name = e.Name, Value = e.Value, State = e.State, Rect = e.Rect, Focused = e.Focused, Password = e.Password, Focusable = e.Focusable, AutomationId = e.AutomationId, RuntimeId = e.RuntimeId };
            s.Elements.Add(c);
        }
        return s;
    }
    public Thumb Thumb(Box area, int w, int h)
    {
        var t = new Thumb { W = w, H = h, Px = new byte[w * h], Source = area };
        for (int i = 0; i < t.Px.Length; i++) t.Px[i] = 10;
        // Shade paints the top-left quarter, so a change shows up as a region.
        for (int y = 0; y < h / 2; y++) for (int x = 0; x < w / 2; x++) t.Px[y * w + x] = Shade;
        return t;
    }
    public GlanceImage Glance(Box area, GlanceOptions o)
    {
        Glances++;
        double s = Math.Min(1.0, (double)o.MaxEdge / Math.Max(area.W, area.H));
        return new GlanceImage { Jpeg = new byte[] { 0xFF, 0xD8, 1, 2, 3 }, W = (int)(area.W * s), H = (int)(area.H * s), Source = area, Thumb = Thumb(area, 64, 40) };
    }
    public OcrResult Ocr(Box area)
    {
        var r = new OcrResult { Engine = "fake" };
        r.Lines.Add(new OcrLine { Text = "SCORE 1200", Rect = new Box(area.X + 10, area.Y + 10, 100, 20) });
        return r;
    }
    public string Act(Snapshot last, Dictionary<string, object> a)
    {
        Acts.Add(Json.GetString(a, "action") + ":" + (Json.GetString(a, "id") ?? ""));
        // Pretend the click opened something.
        Elements.Add(new Element { Role = "text", Name = "Saved!", Rect = new Box(50, 500, 80, 20) });
        return "clicked";
    }
    public string ReadAll(Element e) { return e.Name; }
    public void Raise(string k, string t) { var h = Signal; if (h != null) h(k, t); }
    public void StartEvents() { }
    public void StopEvents() { }
}

public static class Tests
{
    static int passed, failed;

    static void Check(bool cond, string name)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("FAIL: " + name); }
    }

    static Element El(string role, string name, int x, int y) { return new Element { Role = role, Name = name, Rect = new Box(x, y, 60, 20), Focusable = role == "button" || role == "edit" }; }

    public static int Main()
    {
        JsonTests();
        DiffTests();
        ThumbTests();
        LogTests();
        TrackerTests();
        McpTests();
        HookTests();
        SetupTests();
        GuardTests();
        WatchTests();
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void JsonTests()
    {
        var d = Json.ParseObject("\uFEFF{\"a\":1,\"b\":[true,null,\"x\\n\\u00e9\"],\"c\":{\"d\":-2.5e1},\"big\":12345678901}");
        Check(d != null && (int)d["a"] == 1, "json int");
        var b = d["b"] as List<object>;
        Check(b != null && (bool)b[0] && b[1] == null && (string)b[2] == "x\n\u00e9", "json array/escapes");
        Check(Json.GetNumber(d["c"] as Dictionary<string, object>, "d", 0) == -25, "json exponent");
        Check(d["big"] is long, "json long");
        string w = Json.Write(d, false);
        var d2 = Json.ParseObject(w);
        Check(Json.Write(d2, false) == w, "json roundtrip");
        bool threw = false;
        try { Json.Parse("{\"a\":}"); } catch (FormatException) { threw = true; }
        Check(threw, "json rejects bad input");
        threw = false;
        try { Json.Parse("{} x"); } catch (FormatException) { threw = true; }
        Check(threw, "json rejects trailing text");
    }

    static Snapshot Snap(long h, params Element[] els)
    {
        var s = new Snapshot { Window = new WindowInfo { Handle = h, Title = "T", Process = "p" } };
        s.Elements.AddRange(els);
        return s;
    }

    static void DiffTests()
    {
        var a = Snap(1, El("button", "Save", 10, 10), El("edit", "Search", 100, 10), El("text", "Hello", 10, 50));
        var b = Snap(1, El("button", "Save", 10, 10), El("edit", "Search", 100, 10), El("dialog", "Confirm", 300, 300));
        b.Elements[1].Value = "cats";
        var lines = SnapshotDiff.Compare(a, b, 30);
        string all = string.Join("\n", lines.ToArray());
        Check(all.Contains("+ dialog \"Confirm\""), "diff added");
        Check(all.Contains("- text \"Hello\""), "diff removed");
        Check(all.Contains("value: \"\" -> \"cats\""), "diff value");
        Check(!all.Contains("Save"), "diff unchanged not listed");

        var pa = Snap(1, new Element { Role = "edit", Name = "Password", Password = true, Rect = new Box(1, 1, 5, 5) });
        var pb = Snap(1, new Element { Role = "edit", Name = "Password", Password = true, Value = "secret", Rect = new Box(1, 1, 5, 5) });
        Check(!string.Join("\n", SnapshotDiff.Compare(pa, pb, 30).ToArray()).Contains("secret"), "diff never shows password values");
        Check(!pb.Elements[0].Line(true).Contains("secret") && pb.Elements[0].Line(true).Contains("[password, hidden]"), "line hides password");

        var sa = new List<Element>(); var sb = new List<Element>();
        for (int i = 0; i < 10; i++) { sa.Add(El("text", "row" + i, 10, 100 + i * 30)); sb.Add(El("text", "row" + i, 10, 300 + i * 30)); }
        var scroll = SnapshotDiff.Compare(Snap(1, sa.ToArray()), Snap(1, sb.ToArray()), 30);
        Check(scroll.Count == 1 && scroll[0].Contains("10 elements moved"), "diff collapses scrolls");

        Check(SnapshotDiff.Compare(a, Snap(2, El("button", "x", 1, 1)), 30).Count == 0, "diff skips other windows");

        var many = new List<Element>();
        for (int i = 0; i < 50; i++) many.Add(El("text", "n" + i, i, i));
        var capped = SnapshotDiff.Compare(Snap(1), Snap(1, many.ToArray()), 10);
        Check(capped.Count == 11 && capped[10].Contains("40 more"), "diff caps lines");

        var dup = SnapshotDiff.Compare(Snap(1, El("listitem", "x", 1, 1)), Snap(1, El("listitem", "x", 1, 1), El("listitem", "x", 1, 40)), 30);
        Check(dup.Count == 1 && dup[0].StartsWith("+ "), "diff handles duplicate names");
    }

    static void ThumbTests()
    {
        var t1 = new Thumb { W = 4, H = 4, Px = new byte[16], Source = new Box(100, 200, 400, 400) };
        var t2 = new Thumb { W = 4, H = 4, Px = new byte[16], Source = new Box(100, 200, 400, 400) };
        Box ch;
        Check(Thumb.Diff(t1, t2, 10, out ch) == 0 && ch.IsEmpty, "thumb same");
        t2.Px[1 * 4 + 2] = 200; // cell (2,1)
        double f = Thumb.Diff(t1, t2, 10, out ch);
        Check(Math.Abs(f - 1.0 / 16) < 1e-9, "thumb fraction");
        Check(ch.X == 300 && ch.Y == 300 && ch.W == 100 && ch.H == 100, "thumb region maps to screen (" + ch + ")");
        Check(Fmt.ImageTokens(768, 432) == 443, "image tokens");
        int full = Fmt.FullScreenshotTokens(1920, 1080);
        Check(full > 1400 && full < 1600, "full screenshot tokens " + full);
    }

    static void LogTests()
    {
        var log = new ChangeLog();
        var t0 = DateTime.UtcNow;
        var r = log.WaitSince(0, 200, null);
        Check(r.Count == 0 && (DateTime.UtcNow - t0).TotalMilliseconds >= 150, "log wait times out");
        new Thread(delegate() { Thread.Sleep(100); log.Add("ui", "x"); }).Start();
        t0 = DateTime.UtcNow;
        r = log.WaitSince(0, 5000, null);
        Check(r.Count == 1 && (DateTime.UtcNow - t0).TotalMilliseconds < 2000, "log wait wakes on change");
        log.Add("focus", "y");
        Check(log.WaitSince(0, 10, delegate(ChangeEvent e) { return e.Kind == "focus"; }).Count == 1, "log filter");
        log.Capacity = 3;
        for (int i = 0; i < 10; i++) log.Add("ui", "z" + i);
        Check(log.Since(0).Count == 3 && log.LastSeq == 12, "log ring buffer");
    }

    static void TrackerTests()
    {
        var fs = new FakeScreen();
        fs.Elements.Add(El("button", "Save", 10, 10));
        var t = new Tracker(fs);
        t.SettleMs = 0; t.MaxDirtyMs = 0;
        t.Tick();
        var ev = t.Log.Since(0);
        Check(ev.Count == 2 && ev[0].Kind == "window" && ev[1].Text.Contains("1 readable"), "tracker first window");
        long seq = t.Log.LastSeq;

        t.Tick(); t.Tick();
        Check(t.Log.LastSeq == seq, "tracker idle = no events");

        fs.Elements.Add(El("dialog", "Unsaved changes", 200, 200));
        fs.Shade = 200;
        t.Tick();  // sees pixels change -> dirty
        t.Tick();  // settles -> diff
        ev = t.Log.Since(seq);
        bool sawDialog = false;
        foreach (var e in ev) if (e.Kind == "ui" && e.Text.Contains("+ e2 dialog \"Unsaved changes\"")) sawDialog = true;
        Check(sawDialog, "tracker reports UI diff after a pixel change");
        Check(!t.LastChangedBox.IsEmpty && t.LastChangedBox.X == 0 && t.LastChangedBox.W <= 410, "tracker remembers changed area " + t.LastChangedBox);
        seq = t.Log.LastSeq;

        fs.Shade = 90; // pixels only (video/game)
        t.Tick(); t.Tick();
        ev = t.Log.Since(seq);
        Check(ev.Count == 1 && ev[0].Kind == "visual", "tracker pixel-only change -> visual note");
        seq = t.Log.LastSeq;
        fs.Shade = 120; t.Tick(); t.Tick();
        Check(t.Log.LastSeq == seq, "tracker rate-limits visual notes");

        fs.Fg = new WindowInfo { Handle = 300, Title = "Game", Process = "robloxplayerbeta", Rect = new Box(0, 0, 1920, 1080) };
        t.Tick();
        ev = t.Log.Since(seq);
        Check(ev.Count >= 1 && ev[0].Kind == "window" && ev[0].Text.Contains("robloxplayerbeta"), "tracker window switch");

        seq = t.Log.LastSeq;
        fs.Raise("focus", "edit \"Search\" @(10,10)");
        Check(t.Log.LastSeq == seq, "signals ignored before Start");
    }

    // The id in front of an element in a list, such as e12.
    static string IdOf(string list, string element)
    {
        int at = list.IndexOf(" " + element, StringComparison.Ordinal);
        int start = at; while (start > 0 && char.IsLetterOrDigit(list[start - 1])) start--;
        return at < 0 ? "?" : list.Substring(start, at - start).TrimStart('n');   // the n of a written-out line break
    }

    static string Call(McpServer s, StringWriter outBuf, string json)
    {
        int before = outBuf.GetStringBuilder().Length;
        s.Handle(Json.ParseObject(json));
        return outBuf.ToString().Substring(before);
    }

    static void McpTests()
    {
        var fs = new FakeScreen();
        fs.Elements.Add(El("button", "Save", 10, 10));
        fs.Elements.Add(new Element { Role = "edit", Name = "Password", Password = true, Value = "hunter2", Rect = new Box(100, 100, 100, 20) });
        var cfg = new Config();
        var outBuf = new StringWriter();
        var s = new McpServer(fs, cfg, new StringReader(""), outBuf);

        string init = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-11-25\"}}");
        var ir = Json.ParseObject(init.Trim());
        var res = ir["result"] as Dictionary<string, object>;
        Check(res != null && (string)res["protocolVersion"] == "2025-11-25", "mcp echoes protocol version");
        Check(((string)res["instructions"]).Contains("screen_wait"), "mcp instructions");
        Check(!((Dictionary<string, object>)res["capabilities"]).ContainsKey("experimental"), "mcp no channel by default");

        string list = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
        var tools = ((Json.ParseObject(list.Trim())["result"] as Dictionary<string, object>)["tools"]) as List<object>;
        Check(tools != null && tools.Count == 7, "mcp 7 tools");
        foreach (var to in tools)
        {
            var td = (Dictionary<string, object>)to;
            Check(((string)td["name"]).StartsWith("screen_") && td.ContainsKey("inputSchema"), "tool shape " + td["name"]);
        }

        string now = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_now\",\"arguments\":{}}}");
        string save = IdOf(now, "button \\\"Save\\\"");
        Check(now.Contains(save + " button \\\"Save\\\" @(40,20)"), "screen_now lists elements with centers");
        Check(!now.Contains("hunter2") && now.Contains("password, hidden"), "screen_now hides passwords");
        Check(now.Contains("spotify"), "screen_now lists other windows");

        // The watcher tells what is open when it starts, which can come late on a busy PC. Read that first.
        Thread.Sleep(600);
        Call(s, outBuf, Tool("screen_changes", "{}"));

        // A change arrives while screen_wait is waiting.
        new Thread(delegate() { Thread.Sleep(300); fs.Raise("opened", "dialog \"Save As\" in notepad"); }).Start();
        var t0 = DateTime.UtcNow;
        string wait = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_wait\",\"arguments\":{\"timeout_seconds\":10}}}");
        Check(wait.Contains("opened: dialog") && (DateTime.UtcNow - t0).TotalSeconds < 5, "screen_wait returns the change: " + wait);
        string again = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_changes\",\"arguments\":{}}}");
        Check(again.Contains("Nothing changed") || !again.Contains("opened: dialog"), "screen_changes continues from cursor");
        string quiet = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_wait\",\"arguments\":{\"timeout_seconds\":1}}}");
        Check(quiet.Contains("No change in 1s"), "screen_wait times out quietly");

        string find = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_find\",\"arguments\":{\"text\":\"sav\"}}}");
        Check(find.Contains("button \\\"Save\\\""), "screen_find");
        string ocrFind = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_find\",\"arguments\":{\"text\":\"score\"}}}");
        Check(ocrFind.Contains("OCR sees it") && ocrFind.Contains("SCORE 1200"), "screen_find falls back to OCR");
        string read = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_read\",\"arguments\":{\"area\":\"window\"}}}");
        Check(read.Contains("SCORE 1200"), "screen_read");

        string g1 = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_glance\",\"arguments\":{\"area\":\"window\"}}}");
        Check(g1.Contains("\"type\":\"image\"") && g1.Contains("image/jpeg") && g1.Contains("768x576"), "screen_glance sends a small jpeg");
        string g2 = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_glance\",\"arguments\":{\"area\":\"window\"}}}");
        Check(g2.Contains("No visual change") && !g2.Contains("\"type\":\"image\"") && fs.Glances == 1, "screen_glance skips duplicates");
        fs.Shade = 250;
        string g3 = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":12,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_glance\",\"arguments\":{\"area\":\"window\"}}}");
        Check(g3.Contains("\"type\":\"image\"") && fs.Glances == 2, "screen_glance sends again after a change");
        cfg.GlanceEnabled = false;
        string g4 = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":13,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_glance\",\"arguments\":{\"force\":true}}}");
        Check(g4.Contains("turned off") && g4.Contains("\"isError\":true"), "glance off switch");
        cfg.GlanceEnabled = true;

        cfg.NotifyOverlay = false;
        string act = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":14,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_act\",\"arguments\":{\"action\":\"click\",\"id\":\"" + save + "\"}}}");
        Check(fs.Acts.Count == 1 && fs.Acts[0] == "click:" + save && act.Contains("Saved!"), "screen_act reports what changed");

        // Ids stay put when new elements appear above, and stale ids are refused.
        fs.Elements.Insert(0, El("menuitem", "File", 0, 0));
        string now2 = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":40,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_now\",\"arguments\":{}}}");
        Check(now2.Contains(save + " button \\\"Save\\\"") && !now2.Contains(save + " menuitem"), "ids stable across snapshots");
        fs.Elements.RemoveAt(1); // Save is gone
        string stale = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":41,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_act\",\"arguments\":{\"action\":\"click\",\"id\":\"" + save + "\"}}}");
        Check(stale.Contains("isn't on screen any more") && fs.Acts.Count == 1, "stale id refused, nothing clicked");

        string bad = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":15,\"method\":\"nope\"}");
        Check(bad.Contains("-32601"), "unknown method error");
        string note = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        Check(note.Length == 0, "notifications get no reply");
        string ping = Call(s, outBuf, "{\"jsonrpc\":\"2.0\",\"id\":\"p\",\"method\":\"ping\"}");
        Check(ping.Contains("\"id\":\"p\"") && ping.Contains("\"result\":{}"), "ping");

        // Channel mode declares the capability.
        var cfg2 = new Config { ChannelPush = true };
        var out2 = new StringWriter();
        var s2 = new McpServer(new FakeScreen(), cfg2, new StringReader(""), out2);
        string init2 = Call(s2, out2, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
        Check(init2.Contains("claude/channel"), "channel capability when enabled");

        // Full stdio loop.
        var loopOut = new StringWriter();
        var loop = new McpServer(new FakeScreen(), new Config(), new StringReader(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}\n\n{bad json\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n"), loopOut);
        loop.Synchronous = true;
        loop.Run();
        string[] outLines = loopOut.ToString().TrimEnd('\n').Split('\n');
        Check(outLines.Length == 3 && outLines[1].Contains("-32700") && outLines[2].Contains("screen_glance"), "stdio loop framing");
    }

    static Dictionary<string, object> Payload(string tool, string inputJson)
    {
        return Json.ParseObject("{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"" + tool + "\",\"tool_input\":" + inputJson + "}");
    }

    static void HookTests()
    {
        var cfg = new Config();
        string o = HookLogic.PreToolUse(Payload("mcp__computer-use__screenshot", "{}"), cfg);
        Check(o != null && o.Contains("\"permissionDecision\":\"deny\"") && o.Contains("screen_now"), "blocks computer-use screenshot");
        var od = Json.ParseObject(o);
        Check(((Dictionary<string, object>)od["hookSpecificOutput"])["hookEventName"] as string == "PreToolUse", "deny json shape");
        Check(HookLogic.PreToolUse(Payload("computer", "{\"action\":\"screenshot\"}"), cfg) != null, "blocks computer action=screenshot");
        Check(HookLogic.PreToolUse(Payload("mcp__computer-use__left_click", "{\"coordinate\":[1,2]}"), cfg) == null, "clicks pass");
        Check(HookLogic.PreToolUse(Payload("mcp__computer-use__zoom", "{}"), cfg) == null, "zoom passes");
        Check(HookLogic.PreToolUse(Payload("mcp__claude-in-chrome__computer", "{\"action\":\"screenshot\"}"), cfg) == null, "browser screenshots pass");
        Check(HookLogic.PreToolUse(Payload("mcp__live-screen__screen_glance", "{}"), cfg) == null, "own glance passes");
        Check(HookLogic.PreToolUse(Payload("Bash", "{\"command\":\"screenshot\"}"), cfg) == null, "bash passes");
        cfg.BlockFullScreenshots = false;
        Check(HookLogic.PreToolUse(Payload("mcp__computer-use__screenshot", "{}"), cfg) == null, "block switch off");
        cfg.BlockFullScreenshots = true;

        Check(HookLogic.WantsAfterNote(Payload("mcp__computer-use__left_click", "{}"), cfg), "after-note on click");
        Check(!HookLogic.WantsAfterNote(Payload("mcp__computer-use__screenshot", "{}"), cfg), "no after-note on screenshot");
        Check(!HookLogic.WantsAfterNote(Payload("Edit", "{}"), cfg), "no after-note on Edit");

        var s = Snap(5, El("button", "OK", 1, 2), new Element { Role = "edit", Name = "pw\tx", Password = true, Value = "nope", Rect = new Box(1, 1, 2, 2) });
        s.Window.Title = "Title\twith tab";
        string state = HookLogic.SaveState(s);
        Check(!state.Contains("nope"), "state never stores passwords");
        var back = HookLogic.LoadState(state);
        Check(back != null && back.Elements.Count == 2 && back.Elements[1].Name == "pw\tx" && back.Elements[1].Password && back.Window.Handle == 5, "state roundtrip");
        var after = Snap(5, El("button", "OK", 1, 2), new Element { Role = "edit", Name = "pw\tx", Password = true, Rect = new Box(1, 1, 2, 2) }, El("text", "Done", 5, 5));
        string noteText = HookLogic.AfterNote(back, after);
        Check(noteText.Contains("+ text \"Done\"") && !noteText.Contains("pw"), "after note diff: " + noteText);
        string nj = HookLogic.AfterNoteJson(noteText);
        Check(nj.Contains("\"hookEventName\":\"PostToolUse\"") && nj.Contains("additionalContext"), "after note json");
        Check(HookLogic.AfterNote(null, after).Contains("Active window"), "after note first time");
    }

    static void SetupTests()
    {
        string settings = "{\n  \"model\": \"opus\",\n  \"hooks\": {\n    \"PreToolUse\": [ { \"matcher\": \".*Click.*\", \"hooks\": [ { \"type\": \"command\", \"command\": \"C:\\\\x\\\\ClaudeCursor.exe\", \"args\": [\"hook\"] } ] } ]\n  },\n  \"permissions\": { \"allow\": [\"Bash(ls)\"] }\n}";
        string exe = "C:\\Users\\someone\\AppData\\Local\\ClaudeLiveScreen\\ClaudeLiveScreenHook.exe";
        string a = Setup.InstallHooks(settings, exe, false, true);
        string b = Setup.InstallHooks(a, exe, false, true);
        Check(a == b, "install is idempotent");
        var d = Json.ParseObject(a);
        var pre = ((Dictionary<string, object>)d["hooks"])["PreToolUse"] as List<object>;
        Check(pre.Count == 2 && a.Contains("ClaudeCursor.exe") && a.Contains("hook-pre") && a.Contains("hook-post"), "install keeps other hooks");
        Check(a.Contains("\"opus\"") && a.Contains("Bash(ls)") && a.Contains(Setup.DenyRule), "install keeps settings, adds deny");
        int removed;
        string c = Setup.UninstallHooks(a, out removed);
        Check(removed == 3 && !c.Contains("ClaudeLiveScreenHook") && !c.Contains(Setup.DenyRule) && c.Contains("ClaudeCursor.exe") && c.Contains("Bash(ls)"), "uninstall removes only ours");
        string shell = Setup.InstallHooks("", exe, true, false);
        Check(shell.Contains("\\\"" + exe.Replace("\\", "\\\\") + "\\\" hook-pre") && !shell.Contains("\"args\""), "shell-form hooks");
        Check(!shell.Contains("permissions"), "no deny rule unless asked");

        string cj = "{\"numStartups\": 3, \"projects\": {\"C:/x\": {\"mcpServers\": {}}}, \"mcpServers\": {\"other\": {\"command\": \"x\"}}}";
        string r = Setup.RegisterMcp(cj, "C:\\L\\ClaudeLiveScreen.exe");
        var rd = Json.ParseObject(r);
        var servers = (Dictionary<string, object>)rd["mcpServers"];
        Check(servers.ContainsKey("other") && servers.ContainsKey("live-screen") && r.Contains("numStartups") && r.Contains("C:/x"), "register keeps others");
        var entry = (Dictionary<string, object>)servers["live-screen"];
        Check((string)entry["command"] == "C:\\L\\ClaudeLiveScreen.exe" && ((List<object>)entry["args"])[0] as string == "mcp" && (string)entry["type"] == "stdio", "register entry");
        bool rem;
        string u = Setup.UnregisterMcp(r, out rem);
        Check(rem && !u.Contains("live-screen") && u.Contains("other"), "unregister");
        Check(Setup.RegisterMcp("", "x").Contains("live-screen"), "register into missing file");

        string md = "# My rules\n\nBe nice.\n";
        string m1 = Setup.AddClaudeMd(md, "Use live-screen first.");
        string m2 = Setup.AddClaudeMd(m1, "Use live-screen first, v2.");
        Check(m1.Contains("Be nice.") && m1.Contains(Setup.ClaudeMdStart) && m2.Contains("v2") && !m2.Contains("first.\n"), "claude.md add/replace");
        Check(m2.Split(new[] { Setup.ClaudeMdStart }, StringSplitOptions.None).Length == 2, "claude.md one block");
        Check(Setup.RemoveClaudeMd(m2) == md, "claude.md remove restores (" + Setup.RemoveClaudeMd(m2).Replace("\n", "\\n") + ")");
        Check(Setup.AddClaudeMd("", "x").StartsWith(Setup.ClaudeMdStart), "claude.md new file");
    }

    static void GuardTests()
    {
        bool cut;
        Check(Guard.Typed("Hi Sam\r\nAre you free?\n\n", out cut) == "Hi Sam\nAre you free?" && cut, "line breaks at the end are left out");
        Check(Guard.Typed("one line", out cut) == "one line" && !cut && Guard.Typed(null, out cut) == "", "other text stays as it is");

        foreach (var k in new[] { "Tab", "Shift+Tab", "Enter", "Esc", "Ctrl+Backspace", "Down", "F5", "Win" }) Check(Guard.KeyIsSafeInPassword(k), "safe in a password box: " + k);
        foreach (var k in new[] { "Ctrl+V", "Shift+Insert", "a", "7", "Space", "+", "Ctrl++", "Win+V", "Control+v", "" }) Check(!Guard.KeyIsSafeInPassword(k), "not safe in a password box: " + k);

        Check(Guard.Terminal("chrome", false, "key", "Win+R") != null && Guard.Terminal("chrome", false, "key", "windows + r") != null, "no Run box");
        Check(Guard.Terminal("WindowsTerminal", false, "type", null) != null && Guard.Terminal("CMD", false, "key", "Enter") != null, "no typing in a terminal");
        Check(Guard.Terminal("powershell", false, "right_click", null) != null, "no pasting in a terminal");
        Check(Guard.Terminal("cmd", false, "key", "Alt+F4") == null && Guard.Terminal("cmd", false, "click", null) == null, "a terminal can be closed");
        Check(Guard.Terminal("explorer", true, "type", null) != null && Guard.Terminal("explorer", true, "key", "Enter") == null, "no typing in the Run box, but other questions of Explorer can be answered");
        Check(Guard.Terminal("notepad", false, "type", null) == null && Guard.Terminal("chrome", false, "key", "Ctrl+R") == null && Guard.Terminal("", false, "key", "Win") == null, "the rest is fine");

        Check(Guard.IsSheet("EXCEL", "") && Guard.IsSheet("chrome", "Budget - Google Sheets - Google Chrome") && !Guard.IsSheet("slack", "general") && !Guard.IsSheet(null, null), "spreadsheets");
        foreach (var title in new[] { "sales.xlsx - Excel", "sales.xlsx - Microsoft Excel Online - Google Chrome", "sales.xlsx - WPS Office", "sales.xlsx - ONLYOFFICE", "sales.xlsx", "Plan - LibreOffice Calc" })
            Check(Guard.IsSheet("x", title), "a spreadsheet: " + title);
        foreach (var title in new[] { "Fix sales.xlsx formulas - Claude - Google Chrome", "budget.xlsx | Q3 review - Discord", "Google Sheets formula help - Claude - Google Chrome", "Microsoft Excel pivot help - ChatGPT - Google Chrome" })
            Check(!Guard.IsSheet("chrome", title), "a chat about one, where a plain Enter would send: " + title);

        bool exact = true;   // Windows turns it back into a pixel by rounding down
        foreach (var s in new[] { new[] { 0, 1920 }, new[] { -1920, 4480 }, new[] { -2560, 7680 }, new[] { 0, 1366 } })
            for (int x = s[0]; x < s[0] + s[1]; x++) { int n = Guard.Absolute(x, s[0], s[1]); if (n > 65535 || (long)n * s[1] / 65536 + s[0] != x) exact = false; }
        Check(exact, "every pixel can be hit, also left of the main screen");

        var spots = Guard.Spots(new Box(100, 200, 50, 10));
        bool inside = true;
        foreach (var p in spots) if (!new Box(100, 200, 50, 10).Contains(p.Key, p.Value)) inside = false;
        Check(spots[0].Key == 125 && spots[0].Value == 205 && inside && spots.Count > 10, "spots start in the middle and stay inside");
        Check(Guard.Spots(new Box(5, 5, 1, 1)).Count == 1, "one spot on a dot");

        Check(Fmt.Role("link") == "hyperlink" && Fmt.Role("Menu Item") == "menuitem" && Fmt.Role("button") == "button" && Fmt.Role(null) == "", "role names");
        string line = El("button", "OK\" @(1,1) [focused] \"", 10, 10).Line(false);
        Check(line.Split('"').Length == 3, "a name can't fake the rest of its line: " + line);
    }

    static void WatchTests()
    {
        // Text that changes too few pixels is still noticed while someone waits.
        var fs = new FakeScreen();
        var status = El("text", "Uploading", 10, 10);
        status.AutomationId = "status"; status.RuntimeId = "1.1";
        fs.Elements.Add(status);
        var outBuf = new StringWriter();
        var cfg = new Config { NotifyOverlay = false };
        var s = new McpServer(fs, cfg, new StringReader(""), outBuf);
        Call(s, outBuf, Tool("screen_now", "{}"));
        new Thread(delegate() { Thread.Sleep(700); fs.Elements[0].Name = "Done"; }).Start();
        string wait = Call(s, outBuf, Tool("screen_wait", "{\"timeout_seconds\":5,\"kinds\":\"ui\"}"));
        wait += Call(s, outBuf, Tool("screen_wait", "{\"timeout_seconds\":4}"));   // the first may only report the list itself
        Check(wait.Contains("Done"), "screen_wait notices text that changed without pixels: " + wait);

        // A window that closes, and a filter that doesn't match.
        Call(s, outBuf, Tool("screen_now", "{}"));
        Thread.Sleep(1300);
        new Thread(delegate() { Thread.Sleep(300); fs.MusicOpen = false; }).Start();
        string closed = Call(s, outBuf, Tool("screen_wait", "{\"timeout_seconds\":5,\"kinds\":\"closed\"}"));
        Check(closed.Contains("closed: spotify"), "screen_wait for a window to close: " + closed);
        Call(s, outBuf, Tool("screen_now", "{}"));
        new Thread(delegate() { Thread.Sleep(200); fs.Raise("focus", "edit in x"); }).Start();
        string none = Call(s, outBuf, Tool("screen_wait", "{\"timeout_seconds\":1,\"kinds\":\"closed\"}"));
        string left = Call(s, outBuf, Tool("screen_changes", "{}"));
        Check(none.Contains("None of those") && left.Contains("focus: edit in x"), "other changes aren't lost: " + none + left);

        // A short list doesn't mean that the rest is gone.
        var full = Snap(1, El("button", "A", 1, 1), El("button", "B", 1, 50));
        var part = Snap(1, El("button", "A", 1, 1));
        part.Truncated = part.Partial = true;
        Check(SnapshotDiff.Compare(full, part, 30).Count == 0 && SnapshotDiff.Compare(part, full, 30).Count == 0, "nothing is called removed or new around a read that broke off");
        part.Partial = false;
        var gone = SnapshotDiff.Compare(full, part, 30);
        Check(gone.Count == 1 && gone[0].StartsWith("- button") && gone[0].Contains("further down"), "in a big window what went away is still told");
        string id = IdOf(Call(s, outBuf, Tool("screen_now", "{}")), "text");
        fs.Elements.Clear(); fs.Truncated = true;
        string slow = Call(s, outBuf, Tool("screen_act", "{\"action\":\"click\",\"id\":\"" + id + "\"}"));
        Check(slow.Contains("too big or slow") && fs.Acts.Count == 0, "a slow window isn't reported as gone: " + slow);
        fs.Truncated = false;

        // A password box stays one after "show password".
        var secret = new Element { Role = "edit", Name = "Password", AutomationId = "pw", RuntimeId = "7.7", Password = true, Rect = new Box(1, 1, 50, 10) };
        fs.Elements.Add(secret);
        Call(s, outBuf, Tool("screen_now", "{}"));
        secret.Password = false; secret.Value = "hunter2"; secret.RuntimeId = "7.8";   // some browsers make a new element of it
        string shown = Call(s, outBuf, Tool("screen_now", "{}")) + Call(s, outBuf, Tool("screen_find", "{\"text\":\"Password\"}"));
        Check(!shown.Contains("hunter2") && shown.Contains("password, hidden"), "a shown password isn't read: " + shown);
        string pid = IdOf(shown, "edit");
        Check(Call(s, outBuf, Tool("screen_read", "{\"id\":\"" + pid + "\"}")).Contains("never reads passwords"), "and not with screen_read");

        // Long text can be read whole.
        string longText = new string('x', 500) + " the end";
        fs.Elements.Add(El("text", longText, 5, 5));
        string listed = Call(s, outBuf, Tool("screen_now", "{}"));
        string all = Call(s, outBuf, Tool("screen_read", "{\"id\":\"" + IdOf(listed, "text") + "\"}"));
        Check(!listed.Contains("the end") && all.Contains(longText), "screen_read gives an element's whole text");

        // Watching stops soon after the last request, forgets what it saw, and keeps the ids.
        cfg.IdleStopSeconds = 0;
        s.Rest();
        var t = s.Tracker;   // starts it again
        fs.Raise("focus", "typed something private");
        Check(t.Running, "the watcher starts again when needed");
        s.Rest();
        Thread.Sleep(600);   // a look that was already going on may finish
        int before = fs.Snaps;
        Thread.Sleep(600);
        Check(!t.Running && fs.Snaps == before && t.LastSnapshot == null && t.Log.Since(0).Count == 0, "a resting watcher reads nothing and keeps nothing");
        string back = Call(s, outBuf, Tool("screen_changes", "{}"));
        Check(!back.Contains("private"), "nothing from the break is told");
        Check(IdOf(Call(s, outBuf, Tool("screen_now", "{}")), "edit") == pid, "ids still hold after the break");
    }

    static int calls = 1000;
    static string Tool(string name, string arguments)
    {
        return "{\"jsonrpc\":\"2.0\",\"id\":" + calls++ + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + name + "\",\"arguments\":" + arguments + "}}";
    }
}
