using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace ContentMaker
{
    /// <summary>Рисует все надписи ролика в прозрачный PNG размером с кадр.</summary>
    public static class TextOverlay
    {
        /// <param name="title">название видео (своя подпись или имя файла)</param>
        public static void Render(string pngPath, string title, int number, int total, VideoRect video, Settings s)
        {
            int W = s.Width, H = s.Height;
            float k = W / 1080f;
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            using (FontFamily family = Family(s.FontName))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);
                float maxW = W - 110 * k;

                if (s.Mode == "classic")
                {
                    float gap = 36 * k;
                    // Безопасные зоны: сверху и снизу TikTok рисует свой интерфейс.
                    float top = H * 0.07f;
                    float titleBottom = Math.Max(video.Y - gap, top + H * 0.11f);
                    float partTop = Math.Min(video.Y + video.H + gap + H / 160f, H * 0.76f);
                    float partBottom = H * 0.86f;
                    Draw(g, family, title, s.TitleSize * k,
                         Parse(s.TitleColor, Color.White), maxW, new RectangleF(0, top, W, titleBottom - top), Align.Bottom, 4, s.TextPlate, k);
                    Draw(g, family, Fill(s.PartTemplate, title, number, total), s.PartSize * k, Parse(s.PartColor, Color.Yellow), maxW,
                         new RectangleF(0, partTop, W, Math.Max(partBottom - partTop, H * 0.08f)), Align.Top, 2, s.TextPlate, k);
                }
                else
                {
                    string caption = Fill(s.Caption, title, number, total);
                    // split: подпись сверху, как в ленте; facecam: на стыке вебки и игры.
                    RectangleF area = s.Mode == "facecam"
                        ? new RectangleF(0, FilterBuilder.Seam(s) - H * 0.12f, W, H * 0.24f)
                        : new RectangleF(0, H * (float)s.CaptionY / 100f, W, H * 0.3f);
                    Draw(g, family, caption, s.CaptionSize * k, Parse(s.CaptionColor, Color.White), maxW, area,
                         s.Mode == "facecam" ? Align.Middle : Align.Top, 6, s.TextPlate, k);
                }
                if (s.Watermark.Trim().Length > 0)
                    Draw(g, family, s.Watermark, 40 * k, Color.FromArgb(190, 255, 255, 255), maxW,
                         new RectangleF(0, H * (float)s.WatermarkY / 100f, W, 130 * k), Align.Top, 1, false, k);
                bmp.Save(pngPath, ImageFormat.Png);
            }
        }

        static string Fill(string template, string title, int number, int total)
        {
            return template.Replace("{n}", number.ToString()).Replace("{total}", total.ToString()).Replace("{title}", title);
        }

        enum Align { Top, Middle, Bottom }

        static void Draw(Graphics g, FontFamily family, string text, float size, Color color, float maxW,
                         RectangleF area, Align align, int maxLines, bool plate, float k)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            FontStyle style = family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
            List<string> lines = null;
            float lineH = 0;
            while (true)
            {
                using (var font = new Font(family, size, style, GraphicsUnit.Pixel))
                {
                    lines = new List<string>();
                    foreach (string paragraph in text.Split('\n')) lines.AddRange(Wrap(g, font, paragraph.Trim(), maxW));
                }
                lineH = size * 1.22f;
                if ((lines.Count <= maxLines && lines.Count * lineH <= area.Height) || size <= 24 * k) break;
                size *= 0.92f;
            }
            if (lines.Count > maxLines)
            {
                lines.RemoveRange(maxLines, lines.Count - maxLines);
                string l = lines[maxLines - 1];
                lines[maxLines - 1] = (l.Length > 3 ? l.Substring(0, l.Length - 3) : l) + "...";
            }

            float y = align == Align.Bottom ? area.Bottom - lines.Count * lineH
                    : (align == Align.Middle ? area.Top + (area.Height - lines.Count * lineH) / 2f : area.Top);
            using (var font = new Font(family, size, style, GraphicsUnit.Pixel))
            using (var fmt = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                foreach (string line in lines)
                {
                    float w = Width(g, font, line);
                    float x = area.Left + (area.Width - w) / 2f;
                    if (plate)
                    {
                        using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                            g.FillRectangle(b, x - 20 * k, y, w + 40 * k, lineH + 1);
                    }
                    using (var path = new GraphicsPath())
                    {
                        path.AddString(line, family, (int)style, size, new PointF(x, y + size * 0.04f), fmt);
                        if (!plate)
                        {
                            using (var pen = new Pen(Color.FromArgb(235, 0, 0, 0), Math.Max(3f, size * 0.17f)))
                            {
                                pen.LineJoin = LineJoin.Round;
                                g.DrawPath(pen, path);
                            }
                        }
                        using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
                    }
                    y += lineH;
                }
            }
        }

        static float Width(Graphics g, Font font, string s)
        {
            using (var fmt = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                return g.MeasureString(s, font, 100000, fmt).Width;
            }
        }

        static List<string> Wrap(Graphics g, Font font, string text, float maxW)
        {
            var lines = new List<string>();
            string line = "";
            foreach (string w in text.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string word = w;
                string candidate = line.Length == 0 ? word : line + " " + word;
                if (Width(g, font, candidate) <= maxW) { line = candidate; continue; }
                if (line.Length > 0) { lines.Add(line); line = ""; }
                while (word.Length > 1 && Width(g, font, word) > maxW)
                {
                    int n = word.Length - 1;
                    while (n > 1 && Width(g, font, word.Substring(0, n)) > maxW) n--;
                    if (char.IsHighSurrogate(word[n - 1]) && n > 1) n--;
                    lines.Add(word.Substring(0, n));
                    word = word.Substring(n);
                }
                line = word;
            }
            if (line.Length > 0) lines.Add(line);
            return lines;
        }

        static FontFamily Family(string name)
        {
            try { return new FontFamily(name); }
            catch (ArgumentException) { return new FontFamily(GenericFontFamilies.SansSerif); }
        }

        static Color Parse(string hex, Color fallback)
        {
            string h = FilterBuilder.Hex(hex, "");
            if (h.Length != 6) return fallback;
            return Color.FromArgb(255, Color.FromArgb(int.Parse(h, NumberStyles.HexNumber)));
        }
    }
}
