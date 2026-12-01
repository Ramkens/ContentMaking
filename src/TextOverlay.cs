using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace ContentMaker
{
    /// <summary>Рисует название (сверху) и номер части (снизу) в прозрачный PNG размером с кадр.</summary>
    public static class TextOverlay
    {
        public static void Render(string pngPath, string title, string part, VideoRect video, Settings s)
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

                float gap = 36 * k;
                // Безопасные зоны: сверху и снизу TikTok рисует свой интерфейс.
                float top = H * 0.07f;
                float titleBottom = Math.Max(video.Y - gap, top + H * 0.11f);
                float partTop = Math.Min(video.Y + video.H + gap + H / 160f, H * 0.76f);
                float partBottom = H * 0.86f;
                float maxW = W - 110 * k;

                Draw(g, family, title, s.TitleSize * k, Parse(s.TitleColor, Color.White), maxW,
                     new RectangleF(0, top, W, titleBottom - top), true, 4, s.TextPlate, k);
                Draw(g, family, part, s.PartSize * k, Parse(s.PartColor, Color.Yellow), maxW,
                     new RectangleF(0, partTop, W, Math.Max(partBottom - partTop, H * 0.08f)), false, 2, s.TextPlate, k);
                bmp.Save(pngPath, ImageFormat.Png);
            }
        }

        static void Draw(Graphics g, FontFamily family, string text, float size, Color color, float maxW,
                         RectangleF area, bool alignBottom, int maxLines, bool plate, float k)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            FontStyle style = family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
            List<string> lines = null;
            float lineH = 0;
            while (true)
            {
                using (var font = new Font(family, size, style, GraphicsUnit.Pixel))
                    lines = Wrap(g, font, text, maxW);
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

            float y = alignBottom ? area.Bottom - lines.Count * lineH : area.Top;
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
            foreach (string w in text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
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
