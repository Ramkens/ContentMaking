using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        public Asset Banner;               // null = без баннера
        public double BannerAt;            // 0..1 от длины части
        public Asset Overlay;
        public Asset BackgroundImage;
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
        /// <summary>Где в кадре окажется основное видео.</summary>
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

        public static Command Build(PartJob job, Settings s, bool useHwDecode, bool withAudio)
        {
            var c = new Command();
            var g = new List<string>();
            int W = s.Width, H = s.Height, fps = s.Fps;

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
            int iBg = -1, iBanner = -1, iOver = -1;
            if (job.BackgroundImage != null)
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

            // ---------- фон + видео по центру ----------
            VideoRect r = Layout(job.SourceInfo.Width, job.SourceInfo.Height, s);
            double zoom = s.Zoom / 100.0;
            double fit = Math.Min((double)W / job.SourceInfo.Width, H * 0.64 / job.SourceInfo.Height) * zoom;
            int sw = Math.Max(r.W, Even(job.SourceInfo.Width * fit));
            int sh = Math.Max(r.H, Even(job.SourceInfo.Height * fit));

            string prep = "[" + iSrc + ":v:0]setpts=(PTS-STARTPTS)/" + F(s.Speed) + ",fps=" + fps +
                          ",tpad=stop_mode=clone:stop_duration=2,trim=end_frame=" + contentFrames;
            string fg = "scale=" + sw + ":" + sh + ":flags=bicubic,crop=" + r.W + ":" + r.H + ",setsar=1";
            if (s.Background == "blur")
            {
                int bw = Even(W / 4.0), bh = Even(H / 4.0);
                g.Add(prep + ",split=2[s1][s2]");
                g.Add("[s1]scale=" + bw + ":" + bh + ":force_original_aspect_ratio=increase:flags=fast_bilinear,crop=" + bw + ":" + bh +
                      ",boxblur=7:2,eq=brightness=-0.12,scale=" + W + ":" + H + ":flags=bilinear,setsar=1,format=yuv420p[bg]");
                g.Add("[s2]" + fg + "[fg]");
                g.Add("[bg][fg]overlay=" + r.X + ":" + r.Y + "[base]");
            }
            else if (iBg >= 0)
            {
                g.Add("[" + iBg + ":v]scale=" + W + ":" + H + ":force_original_aspect_ratio=increase,crop=" + W + ":" + H +
                      ",setsar=1,format=yuv420p[bg]");
                g.Add(prep + "," + fg + "[fg]");
                // фон - одна картинка: framesync повторяет её, пока идёт видео
                g.Add("color=c=black:s=" + W + "x" + H + ":r=" + fps + ":d=" + F(contentSec) + "[canvas]");
                g.Add("[canvas][bg]overlay=0:0[bgl]");
                g.Add("[bgl][fg]overlay=" + r.X + ":" + r.Y + ":shortest=1[base]");
            }
            else
            {
                g.Add(prep + "," + fg + ",pad=" + W + ":" + H + ":" + r.X + ":" + r.Y + ":black[base]");
            }
            string last = "base";

            // Полоса прогресса - до заморозки, поэтому во время баннера она тоже стоит.
            if (s.ProgressBar)
            {
                int ph = Even(H / 160.0);
                int py = Math.Min(H - ph, r.Y + r.H);
                g.Add("color=c=0x" + Hex(s.ProgressColor, "FF2D55") + ":s=" + W + "x" + ph + ":r=" + fps + ":d=" + F(contentSec + 1) + "[bar]");
                g.Add("[" + last + "][bar]overlay=x='-w+w*(n+1)/" + contentFrames + "':y=" + py + ":eval=frame:shortest=1[pb]");
                last = "pb";
            }

            // Заморозка: один кадр повторяется на всё время баннера (почти не ест память).
            if (bFrames > 0)
            {
                string chain = "[" + last + "]loop=loop=" + bFrames + ":size=1:start=" + bStart + ",setpts=N/(" + fps + "*TB)";
                if (s.BannerDim > 0)
                    chain += ",drawbox=x=0:y=0:w=iw:h=ih:color=black@" + F(s.BannerDim / 100.0) + ":t=fill:enable='between(n," + bStart + "," + (bStart + bFrames - 1) + ")'";
                g.Add(chain + "[frz]");
                last = "frz";
            }

            g.Add("[" + last + "][" + iText + ":v]overlay=0:0:eof_action=repeat[txt]");
            last = "txt";

            if (bFrames > 0)
            {
                var chain = new StringBuilder("[" + iBanner + ":v:0]");
                chain.Append("fps=" + fps + ",setpts=PTS-STARTPTS+" + bStart + "/(" + fps + "*TB),");
                if (s.BannerChroma) chain.Append(Chroma(s));
                chain.Append("scale=w=" + Even(W * s.BannerWidth / 100.0) + ":h=" + Even(H * 0.8) +
                             ":force_original_aspect_ratio=decrease:force_divisible_by=2,format=yuva420p,setsar=1[ban]");
                g.Add(chain.ToString());
                // Здесь именно t, а не n: у overlay два входа, и счётчик кадров n берётся то от одного, то от другого.
                g.Add("[" + last + "][ban]overlay=x=(W-w)/2:y=(H-h)/2:eof_action=repeat:enable='between(t," +
                      F((bStart - 0.5) / fps) + "," + F((bStart + bFrames - 0.5) / fps) + ")'[wb]");
                last = "wb";
            }

            // Зацикленный оверлей идёт поверх всего и не останавливается во время баннера.
            if (iOver >= 0)
            {
                var chain = new StringBuilder("[" + iOver + ":v:0]fps=" + fps + ",setpts=N/(" + fps + "*TB),");
                if (s.OverlayChroma) chain.Append(Chroma(s));
                chain.Append("scale=w=" + Even(W * s.OverlayWidth / 100.0) + ":h=" + H +
                             ":force_original_aspect_ratio=decrease:force_divisible_by=2,format=rgba");
                if (s.OverlayOpacity < 100) chain.Append(",colorchannelmixer=aa=" + F(s.OverlayOpacity / 100.0));
                g.Add(chain + "[ov]");
                g.Add("[" + last + "][ov]overlay=x=(W-w)*" + F(s.OverlayX / 100.0) + ":y=(H-h)*" + F(s.OverlayY / 100.0) + ":shortest=1[wo]");
                last = "wo";
            }
            g.Add("[" + last + "]format=yuv420p[vout]");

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

        static string Chroma(Settings s)
        {
            string key = Hex(s.ChromaColor, "00FF00");
            // despill убирает зелёную кайму по краям.
            string despill = key.ToUpperInvariant() == "00FF00" ? "despill=type=green," : "";
            return "format=yuva420p,chromakey=0x" + key + ":0.14:0.08," + despill;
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
