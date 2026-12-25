// Claude Live Screen for Windows - Claude Code wiring: the screenshot blocker
// (PreToolUse), the "what changed after your action" note (PostToolUse), and the
// installer pieces that edit settings.json, ~/.claude.json and CLAUDE.md.
// The decision and file-editing logic here is platform-free and unit-tested.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ClaudeLiveScreen
{
    public static class HookLogic
    {
        public const string BlockReason =
            "Full screenshots are turned off on this PC. Use the live-screen tools instead: " +
            "screen_now (text view of the screen with element ids and real coordinates), screen_wait (live changes), " +
            "screen_find / screen_read (find or OCR visible text), and screen_glance (small picture of only what changed) " +
            "if text isn't enough. Act with screen_act.";

        static bool IsBrowserTool(string tool)
        {
            string t = tool.ToLowerInvariant();
            return t.Contains("chrome") || t.Contains("playwright") || t.Contains("browser") || t.Contains("puppeteer");
        }

        // Is this tool call Claude's own desktop computer-use tool?
        public static bool IsComputerUse(string tool)
        {
            if (string.IsNullOrEmpty(tool)) return false;
            string t = tool.ToLowerInvariant();
            if (t.StartsWith("mcp__live-screen__", StringComparison.Ordinal) || t.Contains("live-screen") || t.Contains("live_screen")) return false;
            if (IsBrowserTool(t)) return false;
            return t.StartsWith("mcp__computer-use__", StringComparison.Ordinal) || t.Contains("computer");
        }

        public static string ActionOf(Dictionary<string, object> input)
        {
            if (input == null) return null;
            return Json.GetString(input, "action") ?? Json.GetString(input, "command") ?? Json.GetString(input, "type");
        }

        // A full-screen screenshot from computer use (not zoom, not our glance).
        public static bool IsFullScreenshot(string tool, Dictionary<string, object> input)
        {
            if (!IsComputerUse(tool)) return false;
            string t = tool.ToLowerInvariant();
            string last = t.Contains("__") ? t.Substring(t.LastIndexOf("__", StringComparison.Ordinal) + 2) : t;
            if (last == "screenshot" || last == "take_screenshot" || last == "screen_shot" || last == "capture_screen") return true;
            string action = (ActionOf(input) ?? "").ToLowerInvariant();
            return action == "screenshot" || action == "take_screenshot";
        }

        // PreToolUse: returns the JSON to print, or null to stay silent (let it run).
        public static string PreToolUse(Dictionary<string, object> payload, Config cfg)
        {
            if (payload == null || !cfg.BlockFullScreenshots) return null;
            string tool = Json.GetString(payload, "tool_name");
            object io;
            payload.TryGetValue("tool_input", out io);
            if (!IsFullScreenshot(tool, io as Dictionary<string, object>)) return null;
            string reason = BlockReason + (cfg.GlanceEnabled ? "" : " (screen_glance pictures are turned off too, so stick to the text tools.)");
            var hso = new Dictionary<string, object>();
            hso["hookEventName"] = "PreToolUse";
            hso["permissionDecision"] = "deny";
            hso["permissionDecisionReason"] = reason;
            var d = new Dictionary<string, object>();
            d["hookSpecificOutput"] = hso;
            return Json.Write(d, false);
        }

        // Should the PostToolUse note run for this call?
        public static bool WantsAfterNote(Dictionary<string, object> payload, Config cfg)
        {
            if (payload == null || !cfg.HookAfterAction) return false;
            string tool = Json.GetString(payload, "tool_name");
            if (!IsComputerUse(tool)) return false;
            object io;
            payload.TryGetValue("tool_input", out io);
            if (IsFullScreenshot(tool, io as Dictionary<string, object>)) return false;
            string a = (ActionOf(io as Dictionary<string, object>) ?? "").ToLowerInvariant();
            string t = tool.ToLowerInvariant();
            if (a == "zoom" || t.EndsWith("__zoom", StringComparison.Ordinal) || t.Contains("request_access") || t.Contains("list_") || t.EndsWith("__wait", StringComparison.Ordinal)) return false;
            return true;
        }

        public static string AfterNoteJson(string text)
        {
            var hso = new Dictionary<string, object>();
            hso["hookEventName"] = "PostToolUse";
            hso["additionalContext"] = Fmt.Clip(text, 6000).Replace("\u2026", "...");
            var d = new Dictionary<string, object>();
            d["hookSpecificOutput"] = hso;
            return Json.Write(d, false);
        }

        // Compact text state saved between hook runs so the next one can diff.
        public static string SaveState(Snapshot s)
        {
            var sb = new StringBuilder();
            sb.Append(s.Window.Handle).Append('\t').Append(s.Window.Title.Replace('\t', ' ').Replace('\n', ' ')).Append('\n');
            foreach (var e in s.Elements)
            {
                sb.Append(Esc(e.Role)).Append('\t').Append(Esc(e.Name)).Append('\t').Append(Esc(e.AutomationId)).Append('\t')
                  .Append(e.Password ? "" : Esc(e.Value ?? "")).Append('\t').Append(Esc(e.State ?? "")).Append('\t')
                  .Append(e.Rect.X).Append(',').Append(e.Rect.Y).Append(',').Append(e.Rect.W).Append(',').Append(e.Rect.H).Append('\t')
                  .Append(e.Focused ? "f" : "").Append(e.Disabled ? "d" : "").Append(e.Password ? "p" : "").Append(e.Focusable ? "k" : "").Append('\n');
            }
            return sb.ToString();
        }

        public static Snapshot LoadState(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var lines = text.Split('\n');
            var head = lines[0].Split('\t');
            long h;
            if (head.Length < 2 || !long.TryParse(head[0], out h)) return null;
            var s = new Snapshot { Window = new WindowInfo { Handle = h, Title = head[1] } };
            for (int i = 1; i < lines.Length; i++)
            {
                var f = lines[i].Split('\t');
                if (f.Length < 7) continue;
                var r = f[5].Split(',');
                int x = 0, y = 0, w = 0, hh = 0;
                if (r.Length == 4) { int.TryParse(r[0], out x); int.TryParse(r[1], out y); int.TryParse(r[2], out w); int.TryParse(r[3], out hh); }
                var e = new Element
                {
                    Role = Unesc(f[0]), Name = Unesc(f[1]), AutomationId = Unesc(f[2]),
                    Value = f[3].Length > 0 ? Unesc(f[3]) : null, State = f[4].Length > 0 ? Unesc(f[4]) : null,
                    Rect = new Box(x, y, w, hh), Focused = f[6].Contains("f"), Disabled = f[6].Contains("d"),
                    Password = f[6].Contains("p"), Focusable = f[6].Contains("k")
                };
                e.Id = "e" + (s.Elements.Count + 1);
                s.Elements.Add(e);
            }
            return s;
        }

        static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", ""); }
        static string Unesc(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 't' ? '\t' : n == 'n' ? '\n' : n);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        // The note Claude gets after a computer-use action.
        public static string AfterNote(Snapshot before, Snapshot after)
        {
            if (after == null || after.Window == null) return null;
            var sb = new StringBuilder("[live-screen] ");
            if (before == null || before.Window == null || before.Window.Handle != after.Window.Handle)
            {
                sb.Append("Active window: ").Append(after.Window.Describe()).Append(". Top elements:\n");
                int n = 0;
                foreach (var e in after.Elements)
                {
                    if (!e.Focusable && e.Role != "text") continue;
                    sb.Append("  ").Append(e.Line(false)).Append('\n');
                    if (++n >= 25) { sb.Append("  ... screen_now lists all ").Append(after.Elements.Count).Append('\n'); break; }
                }
                return sb.ToString().TrimEnd();
            }
            var lines = SnapshotDiff.Compare(before, after, 25, false);
            if (lines.Count == 0) return "[live-screen] No UI-text change in " + after.Window.Process + " after that action (it may still be loading, or it changed pixels only: screen_read or screen_glance).";
            sb.Append("Changed in ").Append(after.Window.Process).Append(" after that action:\n  ").Append(string.Join("\n  ", lines.ToArray()));
            return sb.ToString();
        }
    }

    // Edits Claude Code's settings.json, ~/.claude.json and CLAUDE.md. Each edit
    // only adds or removes this app's own entries, keeping everything else.
    public static class Setup
    {
        public const string Marker = "ClaudeLiveScreenHook";
        public const string Matcher = ".*([Cc]omputer|[Ss]creenshot).*";
        public const string DenyRule = "mcp__computer-use__screenshot";
        public const string ClaudeMdStart = "<!-- live-screen:start -->";
        public const string ClaudeMdEnd = "<!-- live-screen:end -->";

        public static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        static Dictionary<string, object> Obj(string text, string what)
        {
            if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
            var d = Json.Parse(text) as Dictionary<string, object>;
            if (d == null) throw new InvalidDataException(what + " is not a JSON object");
            return d;
        }

        static Dictionary<string, object> Child(Dictionary<string, object> d, string key, string what)
        {
            object o;
            if (d.TryGetValue(key, out o) && o is Dictionary<string, object>) return (Dictionary<string, object>)o;
            if (o != null) throw new InvalidDataException("\"" + key + "\" in " + what + " is not an object");
            var c = new Dictionary<string, object>();
            d[key] = c;
            return c;
        }

        static List<object> List(Dictionary<string, object> d, string key)
        {
            object o;
            if (d.TryGetValue(key, out o) && o is IList)
            {
                var l = new List<object>();
                foreach (var x in (IList)o) l.Add(x);
                d[key] = l;
                return l;
            }
            var n = new List<object>();
            d[key] = n;
            return n;
        }

        static bool IsOurs(object group)
        {
            var g = group as Dictionary<string, object>;
            if (g == null) return false;
            object ho;
            if (!g.TryGetValue("hooks", out ho) || !(ho is IList)) return false;
            foreach (var h in (IList)ho) if (IsOurHook(h)) return true;
            return false;
        }

        static bool IsOurHook(object h)
        {
            var hd = h as Dictionary<string, object>;
            string cmd = hd != null ? Json.GetString(hd, "command") : null;
            return cmd != null && cmd.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Dictionary<string, object> Group(string hookExe, string mode, int timeout, bool shellForm)
        {
            var h = new Dictionary<string, object>();
            h["type"] = "command";
            if (shellForm) h["command"] = "\"" + hookExe + "\" " + mode;
            else { h["command"] = hookExe; h["args"] = new List<object> { mode }; }
            h["timeout"] = timeout;
            var g = new Dictionary<string, object>();
            g["matcher"] = Matcher;
            g["hooks"] = new List<object> { h };
            return g;
        }

        public static string InstallHooks(string settingsText, string hookExe, bool shellForm, bool denyRule)
        {
            var s = Obj(settingsText, "settings.json");
            RemoveHooksFrom(s);
            var hooks = Child(s, "hooks", "settings.json");
            List(hooks, "PreToolUse").Add(Group(hookExe, "hook-pre", 10, shellForm));
            List(hooks, "PostToolUse").Add(Group(hookExe, "hook-post", 15, shellForm));
            if (denyRule)
            {
                var perms = Child(s, "permissions", "settings.json");
                var deny = List(perms, "deny");
                if (!deny.Contains(DenyRule)) deny.Add(DenyRule);
            }
            return Json.Write(s, true) + "\n";
        }

        static int RemoveHooksFrom(Dictionary<string, object> s)
        {
            int removed = 0;
            object ho;
            if (!s.TryGetValue("hooks", out ho) || !(ho is Dictionary<string, object>)) return 0;
            var hooks = (Dictionary<string, object>)ho;
            foreach (var ev in new List<string>(hooks.Keys))
            {
                var l = hooks[ev] as IList;
                if (l == null) continue;
                var keep = new List<object>();
                foreach (var g in l)
                {
                    if (!IsOurs(g)) { keep.Add(g); continue; }
                    removed++;
                    // The user may have added their own hook to our group: keep that one.
                    var group = (Dictionary<string, object>)g;
                    var others = new List<object>();
                    foreach (var h in (IList)group["hooks"]) if (!IsOurHook(h)) others.Add(h);
                    if (others.Count > 0) { group["hooks"] = others; keep.Add(group); }
                }
                if (keep.Count == 0) hooks.Remove(ev); else hooks[ev] = keep;
            }
            if (hooks.Count == 0) s.Remove("hooks");
            return removed;
        }

        public static string UninstallHooks(string settingsText, out int removed)
        {
            var s = Obj(settingsText, "settings.json");
            removed = RemoveHooksFrom(s);
            object po;
            if (s.TryGetValue("permissions", out po) && po is Dictionary<string, object>)
            {
                var perms = (Dictionary<string, object>)po;
                object dl;
                if (perms.TryGetValue("deny", out dl) && dl is IList)
                {
                    var keep = new List<object>();
                    foreach (var x in (IList)dl) if (!(x is string && (string)x == DenyRule)) keep.Add(x); else removed++;
                    if (keep.Count == 0) perms.Remove("deny"); else perms["deny"] = keep;
                    if (perms.Count == 0) s.Remove("permissions");
                }
            }
            return Json.Write(s, true) + "\n";
        }

        // User-scope MCP server entry in ~/.claude.json (same thing `claude mcp add --scope user` writes).
        public static string RegisterMcp(string claudeJsonText, string exe)
        {
            var d = Obj(claudeJsonText, ".claude.json");
            var servers = Child(d, "mcpServers", ".claude.json");
            var entry = new Dictionary<string, object>();
            entry["type"] = "stdio";
            entry["command"] = exe;
            entry["args"] = new List<object> { "mcp" };
            entry["env"] = new Dictionary<string, object>();
            servers[McpServer.ServerName] = entry;
            return Json.Write(d, true) + "\n";
        }

        public static string UnregisterMcp(string claudeJsonText, out bool removed)
        {
            var d = Obj(claudeJsonText, ".claude.json");
            removed = false;
            object so;
            if (d.TryGetValue("mcpServers", out so) && so is Dictionary<string, object>)
                removed = ((Dictionary<string, object>)so).Remove(McpServer.ServerName);
            return Json.Write(d, true) + "\n";
        }

        public static string AddClaudeMd(string existing, string block)
        {
            string body = RemoveClaudeMd(existing ?? "").TrimEnd();
            string add = ClaudeMdStart + "\n" + block.Trim() + "\n" + ClaudeMdEnd + "\n";
            return body.Length == 0 ? add : body + "\n\n" + add;
        }

        public static string RemoveClaudeMd(string existing)
        {
            if (existing == null) return "";
            int a = existing.IndexOf(ClaudeMdStart, StringComparison.Ordinal);
            if (a < 0) return existing;
            int b = existing.IndexOf(ClaudeMdEnd, a, StringComparison.Ordinal);
            if (b < 0) return existing;
            b += ClaudeMdEnd.Length;
            while (b < existing.Length && (existing[b] == '\r' || existing[b] == '\n')) b++;
            string before = existing.Substring(0, a).TrimEnd();
            string after = existing.Substring(b);
            if (before.Length == 0) return after;
            return after.Length == 0 ? before + "\n" : before + "\n\n" + after;
        }

        // Writes a file with a timestamped backup of the old one next to it.
        public static string WriteWithBackup(string path, string text)
        {
            string backup = null;
            if (File.Exists(path))
            {
                backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(path, backup, true);
            }
            else Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return backup;
        }
    }
}
