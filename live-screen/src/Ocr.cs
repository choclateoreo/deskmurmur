// Claude Live Screen for Windows - on-device OCR. Uses Windows' own OCR engine
// (Windows.Media.Ocr), either through ClaudeLiveScreen.Ocr.dll (fast, built by
// the installer) or, if that couldn't be built, through ocr.ps1 in PowerShell.
// Nothing leaves the PC; only the recognized text goes back to Claude.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace ClaudeLiveScreen
{
    public class Ocr
    {
        readonly Config cfg;
        MethodInfo winrt;
        bool triedLoad;
        static readonly string Here = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

        public Ocr(Config cfg) { this.cfg = cfg; }

        public OcrResult Read(Box area)
        {
            var res = new OcrResult();
            var sw = Stopwatch.StartNew();
            if (area.IsEmpty) { res.Error = "empty area"; return res; }
            // Windows OCR reads small text better when it's bigger; it allows up to ~10000 px.
            double scale = Math.Max(area.W, area.H) < 1200 ? 2.0 : 1.0;
            byte[] png;
            using (var bmp = WinScreen.Capture(area))
            {
                if (scale != 1.0)
                {
                    using (var big = new Bitmap((int)(area.W * scale), (int)(area.H * scale), PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(big))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(bmp, new Rectangle(0, 0, big.Width, big.Height));
                        }
                        png = ToPng(big);
                    }
                }
                else png = ToPng(bmp);
            }

            List<string> raw = null;
            string err = null;
            var m = LoadWinRT();
            if (m != null)
            {
                try
                {
                    var args = new object[] { png, null };
                    raw = (List<string>)m.Invoke(null, args);
                    err = args[1] as string;
                    res.Engine = "Windows OCR";
                }
                catch (Exception ex) { err = (ex.InnerException ?? ex).Message; raw = null; }
            }
            if (raw == null)
            {
                string e2;
                raw = ViaPowerShell(png, out e2);
                res.Engine = "Windows OCR (PowerShell)";
                if (raw == null) err = (err != null ? err + "; " : "") + e2;
                else err = null;
            }
            if (raw != null)
            {
                foreach (var line in raw)
                {
                    // "x,y,w,h<TAB>text" in image pixels
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    var nums = line.Substring(0, tab).Split(',');
                    if (nums.Length != 4) continue;
                    double x, y, w, h;
                    if (!double.TryParse(nums[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) ||
                        !double.TryParse(nums[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) ||
                        !double.TryParse(nums[2], NumberStyles.Float, CultureInfo.InvariantCulture, out w) ||
                        !double.TryParse(nums[3], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) continue;
                    res.Lines.Add(new OcrLine
                    {
                        Text = line.Substring(tab + 1),
                        Rect = new Box(area.X + (int)(x / scale), area.Y + (int)(y / scale), (int)Math.Ceiling(w / scale), (int)Math.Ceiling(h / scale))
                    });
                }
            }
            res.Error = err;
            res.Millis = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        static byte[] ToPng(Bitmap b)
        {
            using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); }
        }

        MethodInfo LoadWinRT()
        {
            if (triedLoad) return winrt;
            triedLoad = true;
            try
            {
                string dll = Path.Combine(Here, "ClaudeLiveScreen.Ocr.dll");
                if (!File.Exists(dll)) return null;
                var asm = Assembly.LoadFrom(dll);
                var t = asm.GetType("ClaudeLiveScreen.OcrWinRT");
                winrt = t != null ? t.GetMethod("Recognize", BindingFlags.Public | BindingFlags.Static) : null;
            }
            catch (Exception ex) { Config.Debug("OCR dll load failed: " + ex.Message); winrt = null; }
            return winrt;
        }

        static List<string> ViaPowerShell(byte[] png, out string error)
        {
            error = null;
            string script = Path.Combine(Here, "ocr.ps1");
            if (!File.Exists(script)) { error = "ocr.ps1 not found next to the exe"; return null; }
            string tmp = Path.Combine(Path.GetTempPath(), "cls-ocr-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                File.WriteAllBytes(tmp, png);
                var psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\" -Path \"" + tmp + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;   // or it waits on the pipe that Claude's requests come through
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                using (var p = Process.Start(psi))
                {
                    p.StandardInput.Close();
                    var errTask = p.StandardError.ReadToEndAsync();
                    var outTask = p.StandardOutput.ReadToEndAsync(); // a blocking read here would defeat the timeout below
                    if (!p.WaitForExit(30000)) { try { p.Kill(); p.WaitForExit(5000); } catch { } error = "PowerShell OCR timed out"; return null; }
                    if (p.ExitCode != 0) { error = "PowerShell OCR failed: " + Fmt.Clip(errTask.Result, 300); return null; }
                    var lines = new List<string>();
                    foreach (var l in outTask.Result.Split('\n')) { var t = l.TrimEnd('\r'); if (t.Length > 0) lines.Add(t); }
                    return lines;
                }
            }
            catch (Exception ex) { error = ex.Message; return null; }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }
}
