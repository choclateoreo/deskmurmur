// Claude Live Screen for Windows - Windows.Media.Ocr bridge, built by the installer
// into ClaudeLiveScreen.Ocr.dll against the WinRT metadata in
// C:\Windows\System32\WinMetadata. If this can't be built, ocr.ps1 is used instead.
// Waits on WinRT async calls by polling their Status, so it needs no extra
// interop helpers (works with the C# 5 compiler that ships with Windows).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ClaudeLiveScreen
{
    public static class OcrWinRT
    {
        static OcrEngine engine;

        static T Wait<T>(IAsyncOperation<T> op)
        {
            var start = DateTime.UtcNow;
            while (op.Status == AsyncStatus.Started)
            {
                if ((DateTime.UtcNow - start).TotalSeconds > 30) { op.Cancel(); throw new TimeoutException("Windows OCR timed out"); }
                Thread.Sleep(5);
            }
            if (op.Status == AsyncStatus.Error) throw new InvalidOperationException("Windows OCR error 0x" + op.ErrorCode.HResult.ToString("X8"));
            if (op.Status == AsyncStatus.Canceled) throw new OperationCanceledException();
            return op.GetResults();
        }

        // png: image bytes. Returns lines "x,y,w,h<TAB>text" in image pixels.
        public static List<string> Recognize(byte[] png, out string error)
        {
            error = null;
            var lines = new List<string>();
            if (engine == null)
            {
                engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null)
                {
                    foreach (var lang in OcrEngine.AvailableRecognizerLanguages) { engine = OcrEngine.TryCreateFromLanguage(lang); if (engine != null) break; }
                }
                if (engine == null) { error = "No Windows OCR language pack is installed (Settings > Time & language > Language, add one with 'Optical character recognition')."; return lines; }
            }

            using (var stream = new InMemoryRandomAccessStream())
            {
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(png);
                    Wait(writer.StoreAsync());
                    Wait(writer.FlushAsync());
                    writer.DetachStream();
                }
                stream.Seek(0);
                var decoder = Wait(BitmapDecoder.CreateAsync(stream));
                using (var bmp = Wait(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)))
                {
                    var result = Wait(engine.RecognizeAsync(bmp));
                    foreach (var line in result.Lines)
                    {
                        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = 0, y1 = 0;
                        foreach (var w in line.Words)
                        {
                            var r = w.BoundingRect;
                            x0 = Math.Min(x0, r.X); y0 = Math.Min(y0, r.Y);
                            x1 = Math.Max(x1, r.X + r.Width); y1 = Math.Max(y1, r.Y + r.Height);
                        }
                        if (x0 == double.MaxValue) continue;
                        lines.Add(string.Format(CultureInfo.InvariantCulture, "{0:0},{1:0},{2:0},{3:0}\t{4}", x0, y0, x1 - x0, y1 - y0, line.Text));
                    }
                }
            }
            return lines;
        }
    }
}
