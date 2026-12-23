// Claude Live Screen for Windows - settings in %APPDATA%\ClaudeLiveScreen\config.json
using System;
using System.Collections.Generic;
using System.IO;

namespace ClaudeLiveScreen
{
    public class Config
    {
        // Hard-block the big built-in computer-use screenshot (PreToolUse hook).
        public bool BlockFullScreenshots = true;
        // Allow the small, change-only screen_glance pictures. Set false to block those too.
        public bool GlanceEnabled = true;
        public int GlanceMaxEdge = 768;
        public int GlanceQuality = 55;
        public bool GlanceGrayscale = false;
        public bool OcrEnabled = true;
        public int MaxElements = 400;        // UI elements read per snapshot
        public int ListLines = 120;          // lines screen_now prints
        public bool HookAfterAction = true;  // after each computer-use action, tell Claude what changed
        public bool ChannelPush = false;     // push changes into an idle session (needs the channels dev flag)
        public bool NotifyOverlay = true;    // show the Claude Cursor overlay on screen_act clicks
        public int OverlayPort = 47321;
        public int IdleStopMinutes = 10;     // stop watching after this long with no screen tool calls
        public bool DebugLog = false;

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeLiveScreen"); }
        }
        public static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(FilePath)) c.Apply(Json.ParseObject(File.ReadAllText(FilePath)));
                else c.Save();
            }
            catch { }
            return c;
        }

        public void Apply(Dictionary<string, object> d)
        {
            if (d == null) return;
            BlockFullScreenshots = Json.GetBool(d, "blockFullScreenshots", BlockFullScreenshots);
            GlanceEnabled = Json.GetBool(d, "glanceEnabled", GlanceEnabled);
            GlanceMaxEdge = Clamp((int)Json.GetNumber(d, "glanceMaxEdge", GlanceMaxEdge), 200, 1568);
            GlanceQuality = Clamp((int)Json.GetNumber(d, "glanceQuality", GlanceQuality), 20, 95);
            GlanceGrayscale = Json.GetBool(d, "glanceGrayscale", GlanceGrayscale);
            OcrEnabled = Json.GetBool(d, "ocrEnabled", OcrEnabled);
            MaxElements = Clamp((int)Json.GetNumber(d, "maxElements", MaxElements), 20, 3000);
            ListLines = Clamp((int)Json.GetNumber(d, "listLines", ListLines), 10, 1000);
            HookAfterAction = Json.GetBool(d, "hookAfterAction", HookAfterAction);
            ChannelPush = Json.GetBool(d, "channelPush", ChannelPush);
            NotifyOverlay = Json.GetBool(d, "notifyOverlay", NotifyOverlay);
            OverlayPort = Clamp((int)Json.GetNumber(d, "overlayPort", OverlayPort), 1024, 65535);
            IdleStopMinutes = Clamp((int)Json.GetNumber(d, "idleStopMinutes", IdleStopMinutes), 1, 1440);
            DebugLog = Json.GetBool(d, "debugLog", DebugLog);
        }

        public Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object>();
            d["blockFullScreenshots"] = BlockFullScreenshots;
            d["glanceEnabled"] = GlanceEnabled;
            d["glanceMaxEdge"] = GlanceMaxEdge;
            d["glanceQuality"] = GlanceQuality;
            d["glanceGrayscale"] = GlanceGrayscale;
            d["ocrEnabled"] = OcrEnabled;
            d["maxElements"] = MaxElements;
            d["listLines"] = ListLines;
            d["hookAfterAction"] = HookAfterAction;
            d["channelPush"] = ChannelPush;
            d["notifyOverlay"] = NotifyOverlay;
            d["overlayPort"] = OverlayPort;
            d["idleStopMinutes"] = IdleStopMinutes;
            d["debugLog"] = DebugLog;
            return d;
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, Json.Write(ToDict(), true) + "\n");
        }

        static bool? debugOn;

        public static void Debug(string msg)
        {
            try
            {
                if (debugOn == null) debugOn = Load().DebugLog;
                if (!debugOn.Value) return;
                Directory.CreateDirectory(Dir);
                File.AppendAllText(Path.Combine(Dir, "debug.log"), DateTime.Now.ToString("s") + " " + msg + Environment.NewLine);
            }
            catch { }
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }
}
