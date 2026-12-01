using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace ContentMaker
{
    /// <summary>Автоматически находит зелёный или синий фон у баннера и оверлея.</summary>
    public static class ChromaDetect
    {
        /// <summary>Возвращает цвет фона "RRGGBB" или null, если это не хромакей.</summary>
        public static string Detect(FFmpeg ff, Asset asset, string tempDir)
        {
            var times = new List<double> { 0 };
            if (!asset.IsStill && asset.Info.Duration > 0.5)
                foreach (double p in new[] { 0.25, 0.5, 0.75 }) times.Add(asset.Info.Duration * p);
            foreach (double t in times)
            {
                string png = Path.Combine(tempDir, "key_" + Guid.NewGuid().ToString("N") + ".png");
                var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error" };
                if (asset.Info.VideoCodec == "vp9") args.AddRange(new[] { "-c:v", "libvpx-vp9" });
                if (t > 0) args.AddRange(new[] { "-ss", FilterBuilder.F(t) });
                args.AddRange(new[] { "-i", asset.Path, "-frames:v", "1", "-vf", "scale=96:96:flags=neighbor,format=rgba", "-update", "1", png });
                try
                {
                    if (ff.Run(args, null).ExitCode != 0 || !File.Exists(png)) continue;
                    using (var bmp = new Bitmap(png))
                    {
                        string key = Analyze(bmp);
                        if (key != null) return key;
                    }
                }
                finally
                {
                    try { File.Delete(png); }
                    catch (Exception) { }
                }
            }
            return null;
        }

        /// <summary>Смотрит на рамку кадра: если заметная её часть насыщенно зелёная или синяя - это фон.</summary>
        public static string Analyze(Bitmap bmp)
        {
            var green = new long[4];
            var blue = new long[4];
            int border = 0;
            for (int y = 0; y < bmp.Height; y++)
            {
                for (int x = 0; x < bmp.Width; x++)
                {
                    if (x >= 5 && x < bmp.Width - 5 && y >= 5 && y < bmp.Height - 5) continue;
                    border++;
                    Color c = bmp.GetPixel(x, y);
                    if (c.A < 128) continue;   // уже прозрачный
                    if (c.G > 110 && c.G - c.R > 55 && c.G - c.B > 45) Add(green, c);
                    else if (c.B > 110 && c.B - c.R > 70 && c.B - c.G > 45) Add(blue, c);
                }
            }
            long[] best = green[3] >= blue[3] ? green : blue;
            if (best[3] < border * 0.35) return null;
            return (best[0] / best[3]).ToString("X2") + (best[1] / best[3]).ToString("X2") + (best[2] / best[3]).ToString("X2");
        }

        static void Add(long[] acc, Color c) { acc[0] += c.R; acc[1] += c.G; acc[2] += c.B; acc[3]++; }
    }
}
