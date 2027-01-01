// Claude Live Screen for Windows - entry point.
//
//   ClaudeLiveScreen.exe mcp                 MCP server for Claude Code (stdio)
//       --allow-passwords   may type into password boxes     --no-terminals   refuses the Run box and typing in terminals
//       --owner PID         the app that started it, whose window it never clicks
//   ClaudeLiveScreen.exe watch [--seconds N] one line per screen change (for Claude Code's Monitor tool)
//   ClaudeLiveScreen.exe now                 print the text view of the screen once
//   ClaudeLiveScreen.exe selftest            check every part on this PC and print costs
//   ClaudeLiveScreenHook.exe hook-pre|hook-post   Claude Code hooks (stdin JSON)
//   ClaudeLiveScreen.exe install-hooks <settings.json> [--shell-form] [--deny-rule]
//   ClaudeLiveScreen.exe uninstall-hooks <settings.json>
//   ClaudeLiveScreen.exe register-mcp <.claude.json> | unregister-mcp <.claude.json>
//   ClaudeLiveScreen.exe claude-md-add <CLAUDE.md> <block.md> | claude-md-remove <CLAUDE.md>
//   ClaudeLiveScreen.exe set <setting> <value>   e.g. set glanceEnabled false
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace ClaudeLiveScreen
{
    public static class Program
    {
        static TextWriter Out;

        public static int Main(string[] args)
        {
            Out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            ((StreamWriter)Out).AutoFlush = true;
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
            try
            {
                switch (mode)
                {
                    case "mcp":
                        return RunMcp(args);
                    case "watch": return RunWatch(args);
                    case "now": return RunNow();
                    case "selftest": return RunSelfTest();
                    case "hook-pre": return RunHookPre();
                    case "hook-post": return RunHookPost();
                    case "install-hooks":
                        return EditFile(Arg(args, 1), delegate(string t)
                        {
                            return Setup.InstallHooks(t, HookExePath(), Has(args, "--shell-form"), Has(args, "--deny-rule"));
                        }, "Added live-screen hooks to");
                    case "uninstall-hooks":
                    {
                        string p = Arg(args, 1);
                        if (!File.Exists(p)) { Out.WriteLine("No settings file at " + p); return 0; }
                        int removed;
                        string text = Setup.UninstallHooks(File.ReadAllText(p), out removed);
                        if (removed == 0) { Out.WriteLine("No live-screen hooks in " + p); return 0; }
                        string b = Setup.WriteWithBackup(p, text);
                        Out.WriteLine("Removed " + removed + " live-screen entries from " + p + (b != null ? " (backup: " + b + ")" : ""));
                        return 0;
                    }
                    case "register-mcp":
                        return EditFile(Arg(args, 1), delegate(string t) { return Setup.RegisterMcp(t, ExePath()); }, "Registered the live-screen MCP server (user scope) in");
                    case "unregister-mcp":
                    {
                        string p = Arg(args, 1);
                        if (!File.Exists(p)) return 0;
                        bool removed;
                        string text = Setup.UnregisterMcp(File.ReadAllText(p), out removed);
                        if (!removed) { Out.WriteLine("live-screen was not registered in " + p); return 0; }
                        Setup.WriteWithBackup(p, text);
                        Out.WriteLine("Unregistered live-screen from " + p);
                        return 0;
                    }
                    case "set":
                    {
                        // ClaudeLiveScreen.exe set glanceEnabled false
                        var cfg = Config.Load();
                        var d = cfg.ToDict();
                        string key = Arg(args, 1), val = Arg(args, 2);
                        if (!d.ContainsKey(key)) { Out.WriteLine("Unknown setting " + key + ". Settings: " + string.Join(", ", new List<string>(d.Keys).ToArray())); return 2; }
                        object v = val;
                        bool bv; int iv;
                        if (bool.TryParse(val, out bv)) v = bv; else if (int.TryParse(val, out iv)) v = iv;
                        d[key] = v;
                        cfg.Apply(d);
                        cfg.Save();
                        Out.WriteLine(key + " = " + Json.Write(cfg.ToDict()[key], false) + " (restart Claude Code for the MCP server to pick it up)");
                        return 0;
                    }
                    case "claude-md-add":
                    {
                        string p = Arg(args, 1), block = File.ReadAllText(Arg(args, 2));
                        string old = File.Exists(p) ? File.ReadAllText(p) : "";
                        Setup.WriteWithBackup(p, Setup.AddClaudeMd(old, block));
                        Out.WriteLine("Added the live-screen note to " + p);
                        return 0;
                    }
                    case "claude-md-remove":
                    {
                        string p = Arg(args, 1);
                        if (!File.Exists(p)) return 0;
                        string old = File.ReadAllText(p), now = Setup.RemoveClaudeMd(old);
                        if (now != old) { Setup.WriteWithBackup(p, now); Out.WriteLine("Removed the live-screen note from " + p); }
                        return 0;
                    }
                    default:
                        Out.WriteLine("Claude Live Screen " + McpServer.Version + ". Modes: mcp, watch, now, selftest, set, hook-pre, hook-post, install-hooks, uninstall-hooks, register-mcp, unregister-mcp, claude-md-add, claude-md-remove");
                        return mode == "help" ? 0 : 2;
                }
            }
            catch (Exception ex)
            {
                if (mode.StartsWith("hook-", StringComparison.Ordinal)) { Config.Debug(mode + " failed: " + ex); return 0; } // never break Claude's tools
                Console.Error.WriteLine("Error: " + ex.Message);
                return 1;
            }
        }

        static string Arg(string[] a, int i) { if (a.Length <= i) throw new ArgumentException("missing path argument"); return a[i]; }
        static bool Has(string[] a, string flag) { foreach (var s in a) if (s == flag) return true; return false; }
        static string ExePath() { return Path.Combine(Here(), "ClaudeLiveScreen.exe"); }
        static string HookExePath() { return Path.Combine(Here(), "ClaudeLiveScreenHook.exe"); }
        static string Here() { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }

        static int EditFile(string path, Func<string, string> edit, string done)
        {
            string old = File.Exists(path) ? File.ReadAllText(path) : "";
            string text = edit(old);
            string b = Setup.WriteWithBackup(path, text);
            Out.WriteLine(done + " " + path + (b != null ? " (backup: " + b + ")" : ""));
            return 0;
        }

        // mcp [--allow-passwords] [--no-terminals] [--owner <process id of the app that started this>]
        static int RunMcp(string[] args)
        {
            Native.MakeDpiAware();   // before anything touches WinScreen, which loads UI Automation
            WinScreen.AllowPasswords = Has(args, "--allow-passwords");
            WinScreen.NoTerminals = Has(args, "--no-terminals");
            int owner = Array.IndexOf(args, "--owner");
            if (owner > 0 && owner + 1 < args.Length) int.TryParse(args[owner + 1], out WinScreen.OwnerPid);
            var cfg = Config.Load();
            var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            var server = new McpServer(new WinScreen(cfg), cfg, input, Out);
            server.Run();
            return 0;
        }

        static int RunWatch(string[] args)
        {
            Native.MakeDpiAware();
            var cfg = Config.Load();
            int seconds = 1740, n;
            for (int i = 1; i + 1 < args.Length; i++)
                if (args[i] == "--seconds" && int.TryParse(args[i + 1], out n)) seconds = Math.Min(n, int.MaxValue / 1000); // Thread.Sleep's limit
            var t = new Tracker(new WinScreen(cfg));
            t.MaxElements = cfg.MaxElements;
            var gate = new object();
            t.Log.Added += delegate(ChangeEvent e)
            {
                // One event per line, because Monitor turns each line into one notification.
                string line = e.Line().Replace("\r", "").Replace("\n  ", " | ").Replace("\n", " | ");
                lock (gate) Out.WriteLine(Fmt.Clip(line, 1500));
            };
            lock (gate) Out.WriteLine("live-screen watching for " + seconds + "s. Silent while nothing changes. Use screen_now for the full text view.");
            t.Start();
            Thread.Sleep(TimeSpan.FromSeconds(Math.Max(5, seconds)));
            t.Stop();
            lock (gate) Out.WriteLine("live-screen watch ended after " + seconds + "s (start it again to keep watching).");
            return 0;
        }

        static int RunNow()
        {
            Native.MakeDpiAware();
            var cfg = Config.Load();
            var s = new WinScreen(cfg);
            var fg = s.Foreground();
            if (fg == null) { Out.WriteLine("No active window."); return 0; }
            var snap = s.Snap(fg, cfg.MaxElements, 3000);
            Out.Write(snap.Render(cfg.ListLines));
            Out.WriteLine("Read " + snap.Elements.Count + " elements (" + snap.Scanned + " scanned) in " + (int)snap.Millis + " ms.");
            return 0;
        }

        static Dictionary<string, object> ReadPayload()
        {
            var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            string text = stdin.ReadToEnd();
            return Json.Parse(text) as Dictionary<string, object>;
        }

        static string StatePath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeLiveScreen");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "hookstate.txt");
            }
        }

        static int RunHookPre()
        {
            var cfg = Config.Load();
            var p = ReadPayload();
            string outJson = HookLogic.PreToolUse(p, cfg);
            if (outJson != null) { Out.WriteLine(outJson); Config.Debug("blocked " + Json.GetString(p, "tool_name")); }
            return 0;
        }

        static int RunHookPost()
        {
            var cfg = Config.Load();
            var p = ReadPayload();
            if (!HookLogic.WantsAfterNote(p, cfg)) return 0;
            Native.MakeDpiAware();
            Thread.Sleep(400); // let the app react to the action first
            var screen = new WinScreen(cfg);
            var fg = screen.Foreground();
            if (fg == null) return 0;
            var after = screen.Snap(fg, Math.Min(cfg.MaxElements, 300), 1500);
            Snapshot before = null;
            try { if (File.Exists(StatePath)) before = HookLogic.LoadState(File.ReadAllText(StatePath)); } catch { }
            string note = HookLogic.AfterNote(before, after);
            try { File.WriteAllText(StatePath, HookLogic.SaveState(after), new UTF8Encoding(false)); } catch { }
            if (note != null) Out.WriteLine(HookLogic.AfterNoteJson(note));
            return 0;
        }

        static int RunSelfTest()
        {
            Native.MakeDpiAware();
            var cfg = Config.Load();
            var s = new WinScreen(cfg);
            int fails = 0;
            Out.WriteLine("== Claude Live Screen self-test ==");
            var vs = s.VirtualScreen();
            Out.WriteLine("Screen (physical pixels): " + vs);

            var fg = s.Foreground();
            Out.WriteLine("Active window: " + (fg != null ? fg.Describe() : "(none)"));
            if (fg != null)
            {
                try
                {
                    var snap = s.Snap(fg, cfg.MaxElements, 3000);
                    string text = snap.Render(cfg.ListLines);
                    Out.WriteLine("UI text model: OK, " + snap.Elements.Count + " elements in " + (int)snap.Millis + " ms, ~" + Fmt.TextTokens(text) + " tokens for the full list");
                }
                catch (Exception ex) { fails++; Out.WriteLine("UI text model: FAILED " + ex.Message); }
            }
            Out.WriteLine("Other windows: " + s.TopWindows(20, false).Count);

            try
            {
                var sw = Stopwatch.StartNew();
                Box area = fg != null && !fg.Rect.IsEmpty ? fg.Rect.Intersect(vs) : vs;
                if (area.IsEmpty) area = vs;
                var t1 = s.Thumb(area, 64, 40);
                double thumbMs = sw.Elapsed.TotalMilliseconds;
                Thread.Sleep(100);
                var t2 = s.Thumb(area, 64, 40);
                Box ch;
                double frac = Thumb.Diff(t1, t2, 12, out ch);
                Out.WriteLine("Change detector: OK, " + thumbMs.ToString("0.0") + " ms per check, " + (frac * 100).ToString("0.0") + "% changed in 0.1 s");

                var g = s.Glance(area, new GlanceOptions { MaxEdge = cfg.GlanceMaxEdge, Quality = cfg.GlanceQuality, Grayscale = cfg.GlanceGrayscale });
                Out.WriteLine("Small glance: OK, " + g.W + "x" + g.H + " JPEG, " + (g.Jpeg.Length / 1024.0).ToString("0.0") + " KB, ~" + Fmt.ImageTokens(g.W, g.H) +
                              " tokens. A full screenshot of this screen is ~" + Fmt.FullScreenshotTokens(vs.W, vs.H) + " tokens.");
                if (!cfg.GlanceEnabled) Out.WriteLine("  (glanceEnabled is false, so Claude can't request these)");
            }
            catch (Exception ex) { fails++; Out.WriteLine("Capture: FAILED " + ex.Message); }

            if (cfg.OcrEnabled)
            {
                try
                {
                    Box area = fg != null && !fg.Rect.IsEmpty ? fg.Rect.Intersect(vs) : vs;
                    if (area.IsEmpty) area = vs;
                    var o = s.Ocr(area);
                    if (o.Lines.Count == 0 && o.Error != null) { fails++; Out.WriteLine("OCR: FAILED " + o.Error); }
                    else Out.WriteLine("OCR: OK via " + o.Engine + ", " + o.Lines.Count + " lines in " + (int)o.Millis + " ms" + (o.Lines.Count > 0 ? ", first: \"" + Fmt.Clip(o.Lines[0].Text, 60) + "\"" : ""));
                }
                catch (Exception ex) { fails++; Out.WriteLine("OCR: FAILED " + ex.Message); }
            }

            try
            {
                var req = new StringBuilder();
                req.Append("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"selftest\",\"version\":\"1\"}}}\n");
                req.Append("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n");
                req.Append("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n");
                req.Append("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"screen_now\",\"arguments\":{\"max_lines\":5}}}\n");
                var outBuf = new StringWriter();
                var server = new McpServer(s, cfg, new StringReader(req.ToString()), outBuf);
                server.Synchronous = true;
                server.Run();
                string resp = outBuf.ToString();
                bool ok = resp.Contains("\"id\":3") && resp.Contains("screen_now") && resp.Contains("Window:");
                if (!ok) fails++;
                Out.WriteLine("MCP server: " + (ok ? "OK (initialize, tools/list, screen_now)" : "FAILED:\n" + Fmt.Clip(resp, 800)));
            }
            catch (Exception ex) { fails++; Out.WriteLine("MCP server: FAILED " + ex.Message); }

            Out.WriteLine("Full-screenshot block: " + (cfg.BlockFullScreenshots ? "ON" : "off") + ". Small glances: " + (cfg.GlanceEnabled ? "ON" : "off") + ".");
            Out.WriteLine(fails == 0 ? "All good." : fails + " part(s) failed; see above.");
            return fails == 0 ? 0 : 1;
        }
    }
}
