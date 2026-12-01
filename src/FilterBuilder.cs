using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ContentMaker
{
    public class Asset
    {
        public string Path;
        public MediaInfo Info;
        public bool IsStill
        {
            get
            {
                string e = System.IO.Path.GetExtension(Path).ToLowerInvariant();
                return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".webp";
            }
        }
        public bool IsGif { get { return System.IO.Path.GetExtension(Path).ToLowerInvariant() == ".gif"; } }
    }

    public class VideoRect { public int X, Y, W, H; }

    public class PartJob
    {
        public string Source;
        public MediaInfo SourceInfo;
        public Segment Segment;
        public string TextPng;
        public int Fps = 30;
        public Asset Banner;               // null = без баннера
        public string BannerKey;           // цвет хромакея или null
        public double BannerAt;            // 0..1 от длины части
        public Asset Overlay;
        public string OverlayKey;
        public Asset BackgroundImage;
        public Asset Bottom;               // нижний ролик (режим split)
        public double BottomOffset;        // с какой секунды его начинать
    }

    public class Command
    {
        public List<string> Inputs = new List<string>();
        public string Graph;
        public double Duration;            // итоговая длительность ролика
        public double BannerStart = -1;
        public double BannerDuration;
    }

    /// <summary>Собирает входы и filter_complex для одной части.</summary>
    public static class FilterBuilder
    {
        /// <summary>Где в кадре окажется основное видео в классическом режиме.</summary>
        public static VideoRect Layout(int srcW, int srcH, Settings s)
        {
            int W = s.Width, H = s.Height;
            // Горизонтальное видео - по ширине; вертикальное/квадратное ограничиваем по высоте, чтобы влез текст.
            double boxH = H * 0.64;
            double scale = Math.Min((double)W / srcW, boxH / srcH) * (s.Zoom / 100.0);
            var r = new VideoRect();
            r.W = Even(Math.Min(W, srcW * scale));
            r.H = Even(Math.Min(boxH, srcH * scale));
            r.X = Even0((W - r.W) / 2);
            r.Y = Even0((H - r.H) / 2);
            return r;
        }

        /// <summary>Высота верхнего блока в режимах split и facecam.</summary>
        public static int Seam(Settings s)
        {
            return Even(s.Height * (s.Mode == "facecam" ? s.CamTop : s.SplitTop) / 100.0);
        }

        public static Command Build(PartJob job, Settings s, bool useHwDecode, bool withAudio)
        {
            var c = new Command();
            var g = new List<string>();
            int W = s.Width, H = s.Height, fps = job.Fps;

            double contentSec = job.Segment.Length / s.Speed;
            int contentFrames = Math.Max(1, (int)Math.Floor(contentSec * fps));
            contentSec = (double)contentFrames / fps;

            // Баннер: целое число кадров, чтобы звук и картинка не расходились.
            int bFrames = 0, bStart = 0;
            if (job.Banner != null)
            {
                double d = job.Banner.IsStill || job.Banner.Info.Duration <= 0.05 ? s.BannerImageSeconds : job.Banner.Info.Duration;
                if (job.Banner.IsGif) d = Math.Max(s.BannerImageSeconds, job.Banner.Info.Duration);
                bFrames = Math.Max(1, (int)Math.Round(d * fps));
                bStart = (int)Math.Round(job.BannerAt * (contentFrames - 1));
                bStart = Math.Max(0, Math.Min(contentFrames - 1, bStart));
                c.BannerStart = (double)bStart / fps;
                c.BannerDuration = (double)bFrames / fps;
            }
            c.Duration = (double)(contentFrames + bFrames) / fps;

            // ---------- входы ----------
            int n = 0;
            if (useHwDecode) c.Inputs.AddRange(new[] { "-hwaccel", "auto" });
            // Для AV1 аппаратное декодирование умеет только встроенный декодер "av1".
            if (useHwDecode && job.SourceInfo.VideoCodec == "av1") c.Inputs.AddRange(new[] { "-c:v", "av1" });
            c.Inputs.AddRange(new[] { "-ss", F(job.Segment.Start), "-t", F(job.Segment.Length), "-i", job.Source });
            int iSrc = n++;
            c.Inputs.AddRange(new[] { "-i", job.TextPng });
            int iText = n++;
            int iBg = -1, iBanner = -1, iOver = -1, iBottom = -1;
            if (job.BackgroundImage != null && s.Mode == "classic" && s.Background == "image")
            {
                c.Inputs.AddRange(new[] { "-i", job.BackgroundImage.Path });
                iBg = n++;
            }
            if (job.Banner != null)
            {
                AddAssetInput(c.Inputs, job.Banner, fps, !job.Banner.IsStill && job.Banner.IsGif, c.BannerDuration);
                iBanner = n++;
            }
            if (job.Overlay != null)
            {
                AddAssetInput(c.Inputs, job.Overlay, fps, true, c.Duration + 1);
                iOver = n++;
            }
            if (job.Bottom != null && s.Mode == "split")
            {
                AddAssetInput(c.Inputs, job.Bottom, fps, true, c.Duration + job.BottomOffset + 1);
                iBottom = n++;
            }

            // ---------- основное видео ----------
            string matrix = job.SourceInfo.Bt601 ? ":in_color_matrix=bt601:out_color_matrix=bt709" : "";
            string sharp = s.Sharpen ? ",unsharp=5:5:0.6:5:5:0" : "";
            string prep = "[" + iSrc + ":v:0]setpts=(PTS-STARTPTS)/" + F(s.Speed) + ",fps=" + fps +
                          ",tpad=stop_mode=clone:stop_duration=2,trim=end_frame=" + contentFrames;
            int seam;
            if (s.Mode == "split")
            {
                seam = Seam(s);
                if (s.SplitView == "fill")
                    g.Add(prep + "," + Cover(job.SourceInfo.Width, job.SourceInfo.Height, W, seam, s.FocusX, matrix) + sharp +
                          ",format=yuv420p,pad=" + W + ":" + H + ":0:0:black[base]");
                else
                {
                    Whole(g, prep, "top", W, seam, s.SplitView == "black", s.SplitVideoY, matrix, sharp);
                    g.Add("[top]pad=" + W + ":" + H + ":0:0:black[base]");
                }
            }
            else if (s.Mode == "facecam")
            {
                seam = Seam(s);
                int fw = Even(job.SourceInfo.Width), fh = Even(job.SourceInfo.Height);
                g.Add(prep + ",scale=" + fw + ":" + fh + ",setsar=1,split=2[s1][s2]");
                Block(g, "s1", "cam", fw, fh, new[] { s.CamX, s.CamY, s.CamW, s.CamH }, W, seam, s.CamFit, 50, matrix, sharp);
                Block(g, "s2", "game", fw, fh, new[] { s.GameX, s.GameY, s.GameW, s.GameH }, W, H - seam, s.GameFit, s.GameFocusX, matrix, sharp);
                g.Add("[cam][game]vstack[base]");
            }
            else
            {
                VideoRect r = Layout(job.SourceInfo.Width, job.SourceInfo.Height, s);
                double fit = Math.Min((double)W / job.SourceInfo.Width, H * 0.64 / job.SourceInfo.Height) * (s.Zoom / 100.0);
                int sw = Math.Max(r.W, Even(job.SourceInfo.Width * fit));
                int sh = Math.Max(r.H, Even(job.SourceInfo.Height * fit));
                string fg = "scale=" + sw + ":" + sh + ":flags=lanczos" + matrix + ",crop=" + r.W + ":" + r.H + sharp + ",setsar=1,format=yuv420p";
                seam = r.Y + r.H;
                if (s.Background == "blur")
                {
                    g.Add(prep + ",split=2[s1][s2]");
                    g.Add("[s1]" + Blur(W, H) + matrix + ",setsar=1,format=yuv420p[bg]");
                    g.Add("[s2]" + fg + "[fg]");
                    g.Add("[bg][fg]overlay=" + r.X + ":" + r.Y + "[base]");
                }
                else if (iBg >= 0)
                {
                    g.Add("[" + iBg + ":v]scale=" + W + ":" + H + ":force_original_aspect_ratio=increase:flags=lanczos:out_color_matrix=bt709:out_range=tv,crop=" + W + ":" + H +
                          ",setsar=1,format=yuv420p[bg]");
                    g.Add(prep + "," + fg + "[fg]");
                    // фон - одна картинка: framesync повторяет её, пока идёт видео
                    g.Add("color=c=black:s=" + W + "x" + H + ":r=" + fps + ":d=" + F(contentSec) + "[canvas]");
                    g.Add("[canvas][bg]overlay=0:0[bgl]");
                    g.Add("[bgl][fg]overlay=" + r.X + ":" + r.Y + ":shortest=1[base]");
                }
                else
                    g.Add(prep + "," + fg + ",pad=" + W + ":" + H + ":" + r.X + ":" + r.Y + ":black[base]");
            }
            string last = "base";

            if (iBottom >= 0)
            {
                int bh = H - seam;
                g.Add("[" + iBottom + ":v:0]fps=" + fps + ",trim=start=" + F(job.BottomOffset) + ",setpts=N/(" + fps + "*TB),scale=" + W + ":" + bh +
                      ":force_original_aspect_ratio=increase:force_divisible_by=2:flags=lanczos,crop=" + W + ":" + bh + ",setsar=1,format=yuv420p[btm]");
            }
            // Нижний ролик либо замирает вместе с видео (накладываем до заморозки), либо крутится дальше.
            if (iBottom >= 0 && s.FreezeBottom)
            {
                g.Add("[" + last + "][btm]overlay=0:" + seam + ":shortest=1[wbt]");
                last = "wbt";
            }

            // Полоса прогресса - до заморозки, поэтому во время баннера она тоже стоит.
            string bar = null;
            if (s.ProgressBar)
            {
                int ph = Even(H / 160.0);
                int py = s.Mode == "classic" ? Math.Min(H - ph, seam) : seam - ph / 2;
                bar = "overlay=x='-w+w*(n+1)/" + contentFrames + "':y=" + py + ":eval=frame";
                g.Add("color=c=0x" + Hex(s.ProgressColor, "FF2D55") + ":s=" + W + "x" + ph + ":r=" + fps + ":d=" + F(contentSec + 1) +
                      ",scale=out_color_matrix=bt709:out_range=tv,format=yuv420p[bar]");
            }
            if (bar != null)
            {
                // Если нижний ролик накладывается позже, поднимаем полосу над стыком, чтобы он её не закрыл.
                if (iBottom >= 0 && !s.FreezeBottom) bar = bar.Replace(":y=" + (seam - Even(H / 160.0) / 2), ":y=" + (seam - Even(H / 160.0)));
                g.Add("[" + last + "][bar]" + bar + ":shortest=1[pb]");
                last = "pb";
            }

            // Заморозка: один кадр повторяется на всё время баннера (почти не ест память).
            if (bFrames > 0)
            {
                g.Add("[" + last + "]loop=loop=" + bFrames + ":size=1:start=" + bStart + ",setpts=N/(" + fps + "*TB)[frz]");
                last = "frz";
            }
            if (iBottom >= 0 && !s.FreezeBottom)
            {
                g.Add("[" + last + "][btm]overlay=0:" + seam + ":shortest=1[wbt]");
                last = "wbt";
            }
            if (bFrames > 0 && s.BannerDim > 0)
            {
                g.Add("[" + last + "]drawbox=x=0:y=0:w=iw:h=ih:color=black@" + F(s.BannerDim / 100.0) + ":t=fill:enable='between(n," + bStart + "," + (bStart + bFrames - 1) + ")'[dim]");
                last = "dim";
            }

            g.Add("[" + iText + ":v]scale=out_color_matrix=bt709:out_range=tv,format=yuva420p[tx]");
            g.Add("[" + last + "][tx]overlay=0:0:eof_action=repeat[txt]");
            last = "txt";

            if (bFrames > 0)
            {
                var chain = new StringBuilder("[" + iBanner + ":v:0]");
                chain.Append("fps=" + fps + ",setpts=PTS-STARTPTS+" + bStart + "/(" + fps + "*TB),");
                chain.Append(Key(job.BannerKey, s));
                chain.Append("scale=w=" + Even(W * s.BannerWidth / 100.0) + ":h=" + Even(H * 0.9) +
                             ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,format=rgba," +
                             "scale=out_color_matrix=bt709:out_range=tv,format=yuva420p,setsar=1[ban]");
                g.Add(chain.ToString());
                // Здесь именно t, а не n: у overlay два входа, и счётчик кадров n берётся то от одного, то от другого.
                g.Add("[" + last + "][ban]overlay=x=(W-w)/2:y='max(0,min(H-h,H*" + F(s.BannerY / 100.0) + "-h/2))':eof_action=repeat:enable='between(t," +
                      F((bStart - 0.5) / fps) + "," + F((bStart + bFrames - 0.5) / fps) + ")'[wb]");
                last = "wb";
            }

            // Зацикленный оверлей идёт поверх всего и не останавливается во время баннера.
            if (iOver >= 0)
            {
                var chain = new StringBuilder("[" + iOver + ":v:0]fps=" + fps + ",setpts=N/(" + fps + "*TB),");
                chain.Append(Key(job.OverlayKey, s));
                chain.Append("scale=w=" + Even(W * s.OverlayWidth / 100.0) + ":h=" + H +
                             ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,format=rgba");
                if (s.OverlayOpacity < 100) chain.Append(",colorchannelmixer=aa=" + F(s.OverlayOpacity / 100.0));
                g.Add(chain + ",scale=out_color_matrix=bt709:out_range=tv,format=yuva420p[ov]");
                g.Add("[" + last + "][ov]overlay=x=(W-w)*" + F(s.OverlayX / 100.0) + ":y=(H-h)*" + F(s.OverlayY / 100.0) + ":shortest=1[wo]");
                last = "wo";
            }
            g.Add("[" + last + "]format=yuv420p,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv[vout]");

            // ---------- звук ----------
            if (withAudio)
            {
                const string fmt = "aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo";
                string main;
                if (job.SourceInfo.HasAudio)
                {
                    main = "[" + iSrc + ":a:0]aresample=async=1:first_pts=0,asetpts=PTS-STARTPTS";
                    if (Math.Abs(s.Speed - 1) > 0.001) main += ",atempo=" + F(s.Speed);
                    if (s.NormalizeAudio) main += ",loudnorm=I=-14:TP=-1.5:LRA=11";
                    main += ",aresample=48000," + fmt + ",apad,atrim=end=" + F(contentSec);
                }
                else main = "anullsrc=r=48000:cl=stereo,atrim=end=" + F(contentSec) + "," + fmt;

                if (bFrames == 0) g.Add(main + "[aout]");
                else
                {
                    string ban;
                    if (s.BannerSound && job.Banner.Info.HasAudio && !job.Banner.IsStill)
                        ban = "[" + iBanner + ":a:0]aresample=48000,asetpts=PTS-STARTPTS,volume=" + F(s.BannerVolume / 100.0) +
                              "," + fmt + ",apad,atrim=end=" + F(c.BannerDuration);
                    else ban = "anullsrc=r=48000:cl=stereo,atrim=end=" + F(c.BannerDuration) + "," + fmt;
                    g.Add(ban + "[ab]");

                    if (bStart == 0)
                    {
                        g.Add(main + "[am]");
                        g.Add("[ab][am]concat=n=2:v=0:a=1[aout]");
                    }
                    else
                    {
                        g.Add(main + ",asplit=2[a1][a2]");
                        g.Add("[a1]atrim=end=" + F(c.BannerStart) + ",asetpts=PTS-STARTPTS[ah]");
                        g.Add("[a2]atrim=start=" + F(c.BannerStart) + ",asetpts=PTS-STARTPTS[at]");
                        g.Add("[ah][ab][at]concat=n=3:v=0:a=1[aout]");
                    }
                }
            }
            c.Graph = string.Join(";", g.ToArray());
            return c;
        }

        /// <summary>Вырезает выделенную область кадра и вписывает её в блок w x h.</summary>
        static void Block(List<string> g, string input, string output, int srcW, int srcH, double[] region, int w, int h,
                          string fit, double focus, string matrix, string sharp)
        {
            int cw = Math.Min(srcW, Even(srcW * region[2] / 100.0)), ch = Math.Min(srcH, Even(srcH * region[3] / 100.0));
            int x = Math.Max(0, Math.Min(srcW - cw, Even0((int)Math.Round(srcW * region[0] / 100.0))));
            int y = Math.Max(0, Math.Min(srcH - ch, Even0((int)Math.Round(srcH * region[1] / 100.0))));
            string crop = "[" + input + "]crop=" + cw + ":" + ch + ":" + x + ":" + y;
            if (fit == "fit") Whole(g, crop, output, w, h, false, 50, matrix, sharp);
            else g.Add(crop + "," + Cover(cw, ch, w, h, focus, matrix) + sharp + ",format=yuv420p[" + output + "]");
        }

        /// <summary>Картинка целиком внутри блока w x h; свободное место - размытая копия или чёрный цвет.</summary>
        static void Whole(List<string> g, string chain, string output, int w, int h, bool black, double position, string matrix, string sharp)
        {
            string fg = "scale=" + w + ":" + h + ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos" + matrix + sharp + ",setsar=1";
            string y = F(position / 100.0);
            if (black)
            {
                g.Add(chain + "," + fg + ",format=yuv420p,pad=" + w + ":" + h + ":(ow-iw)/2:(oh-ih)*" + y + ":black[" + output + "]");
                return;
            }
            string a = "[" + output + "_a]", b = "[" + output + "_b]", back = "[" + output + "_bg]", front = "[" + output + "_fg]";
            g.Add(chain + ",split=2" + a + b);
            g.Add(a + Blur(w, h) + matrix + ",setsar=1,format=yuv420p" + back);
            g.Add(b + fg + front);
            g.Add(back + front + "overlay=(W-w)/2:(H-h)*" + y + ",format=yuv420p[" + output + "]");
        }

        /// <summary>Заполнить прямоугольник W x H с обрезкой, focus - какую часть по горизонтали оставить.</summary>
        static string Cover(int srcW, int srcH, int w, int h, double focus, string matrix)
        {
            double k = Math.Max((double)w / srcW, (double)h / srcH);
            int sw = Math.Max(w, Even(srcW * k)), sh = Math.Max(h, Even(srcH * k));
            return "scale=" + sw + ":" + sh + ":flags=lanczos" + matrix + ",crop=" + w + ":" + h + ":(iw-ow)*" + F(focus / 100.0) + ":(ih-oh)/2,setsar=1";
        }

        /// <summary>Дешёвое размытие: уменьшить, размыть, увеличить.</summary>
        static string Blur(int w, int h)
        {
            int bw = Even(w / 4.0), bh = Even(h / 4.0);
            return "scale=" + bw + ":" + bh + ":force_original_aspect_ratio=increase:flags=fast_bilinear,crop=" + bw + ":" + bh +
                   ",boxblur=7:2,eq=brightness=-0.12,scale=" + w + ":" + h + ":flags=bilinear";
        }

        static void AddAssetInput(List<string> inputs, Asset a, int fps, bool loop, double limit)
        {
            if (a.IsStill)
            {
                inputs.AddRange(new[] { "-loop", "1", "-framerate", fps.ToString(), "-t", F(limit), "-i", a.Path });
                return;
            }
            if (loop) inputs.AddRange(new[] { "-stream_loop", "-1" });
            // Прозрачность в WebM VP9/VP8 читает только декодер libvpx.
            if (a.Info.VideoCodec == "vp9") inputs.AddRange(new[] { "-c:v", "libvpx-vp9" });
            else if (a.Info.VideoCodec == "vp8") inputs.AddRange(new[] { "-c:v", "libvpx" });
            inputs.AddRange(new[] { "-t", F(limit), "-i", a.Path });
        }

        /// <summary>Вырезание цветного фона. Кадр переводится в RGB, чтобы цвет ключа совпал независимо от стандарта видео.</summary>
        static string Key(string color, Settings s)
        {
            if (color == null) return "";
            string key = Hex(color, "00FF00");
            int r = int.Parse(key.Substring(0, 2), NumberStyles.HexNumber), gr = int.Parse(key.Substring(2, 2), NumberStyles.HexNumber),
                b = int.Parse(key.Substring(4, 2), NumberStyles.HexNumber);
            // despill убирает цветную кайму по краям
            string despill = gr > r + 40 && gr > b + 40 ? "despill=type=green," : (b > r + 40 && b > gr + 40 ? "despill=type=blue," : "");
            return "format=rgb24,format=yuva444p,chromakey=0x" + key + ":" + F(s.ChromaStrength / 100.0) + ":0.06," + despill;
        }

        public static string Hex(string v, string fallback)
        {
            v = (v ?? "").Trim().TrimStart('#');
            if (v.Length != 6) return fallback;
            foreach (char ch in v) if (!Uri.IsHexDigit(ch)) return fallback;
            return v;
        }

        public static string F(double v) { return v.ToString("0.######", CultureInfo.InvariantCulture); }
        static int Even(double v) { return Math.Max(2, (int)Math.Round(v / 2.0) * 2); }
        static int Even0(int v) { return v - (v % 2); }
    }
}
