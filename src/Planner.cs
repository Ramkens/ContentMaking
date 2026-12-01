using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ContentMaker
{
    public class Segment
    {
        public double Start;
        public double Length;
        public Segment(double start, double length) { Start = start; Length = length; }
    }

    /// <summary>Решает, где резать видео.</summary>
    public static class Planner
    {
        public static List<Segment> Plan(double duration, Settings s, Func<double, double, double?> findPause)
        {
            var result = new List<Segment>();
            double from = s.SkipStartSeconds;
            double to = duration - s.SkipEndSeconds;
            double total = to - from;
            if (total < 1) return result;

            double len = s.PartSeconds * s.Speed;      // в секундах исходника
            var cuts = new List<double> { from };
            if (s.EqualParts)
            {
                int n = Math.Max(1, (int)Math.Round(total / len));
                for (int i = 1; i < n; i++) cuts.Add(from + total * i / n);
            }
            else
            {
                for (int i = 1; from + len * i < to - 0.5; i++) cuts.Add(from + len * i);
                if (cuts.Count > 1 && to - cuts[cuts.Count - 1] < s.MinTailSeconds * s.Speed)
                    cuts.RemoveAt(cuts.Count - 1);
            }
            cuts.Add(to);

            if (s.CutOnSilence && findPause != null)
            {
                for (int i = 1; i < cuts.Count - 1; i++)
                {
                    double window = Math.Min(s.SilenceWindow, len / 4);
                    double? p = findPause(cuts[i], window);
                    if (p.HasValue && p.Value > cuts[i - 1] + 2 && p.Value < cuts[i + 1] - 2) cuts[i] = p.Value;
                }
            }
            for (int i = 0; i + 1 < cuts.Count; i++) result.Add(new Segment(cuts[i], cuts[i + 1] - cuts[i]));
            return result;
        }

        /// <summary>Громкость звука по секундам (дБ).</summary>
        public static List<double> Loudness(FFmpeg ff, string file, double duration, Action<double> onProgress)
        {
            var levels = new List<double>();
            var args = new List<string> {
                "-hide_banner", "-nostdin", "-nostats", "-v", "error", "-i", file, "-map", "0:a:0", "-vn", "-sn", "-af",
                "aresample=8000,asetnsamples=n=8000:p=0,astats=metadata=1:reset=1,ametadata=mode=print:key=lavfi.astats.Overall.RMS_level:file='pipe\\:1'",
                "-f", "null", "-" };
            RunResult r = ff.Run(args, null, delegate(string line)
            {
                const string key = "lavfi.astats.Overall.RMS_level=";
                if (!line.StartsWith(key)) return;
                double v;
                if (!double.TryParse(line.Substring(key.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) v = -90;
                if (double.IsNaN(v) || v < -90) v = -90;
                levels.Add(v);
                if (onProgress != null && levels.Count % 30 == 0) onProgress(Math.Min(1, levels.Count / duration));
            }, null);
            if (r.ExitCode != 0) throw new Exception("не удалось проанализировать звук: " + r.Log);
            return levels;
        }

        /// <summary>Самые громкие непересекающиеся моменты, по порядку в видео.</summary>
        public static List<Segment> Best(double duration, Settings s, IList<double> levels)
        {
            var result = new List<Segment>();
            double from = s.SkipStartSeconds, to = duration - s.SkipEndSeconds;
            double len = s.PartSeconds * s.Speed;
            if (to - from < 1) return result;
            if (to - from <= len) { result.Add(new Segment(from, to - from)); return result; }

            int window = Math.Max(1, (int)Math.Round(len));
            var candidates = new List<KeyValuePair<double, double>>();   // оценка, начало
            // Больший вес у секунд около первой трети отрезка: ролик начинается чуть раньше громкого момента.
            var weight = new double[window];
            double total = 0, peak = Math.Max(1, window * 0.33);
            for (int i = 0; i < window; i++)
            {
                weight[i] = 0.5 + (i < peak ? i / peak : (window - i) / Math.Max(1, window - peak));
                total += weight[i];
            }
            for (int start = (int)Math.Ceiling(from); start + len <= to; start++)
            {
                double score = 0;
                for (int i = 0; i < window; i++)
                    score += weight[i] * (start + i < levels.Count ? Math.Max(-70, levels[start + i]) : -70);
                candidates.Add(new KeyValuePair<double, double>(score / total, start));
            }
            candidates.Sort(delegate(KeyValuePair<double, double> x, KeyValuePair<double, double> y)
            {
                int c = y.Key.CompareTo(x.Key);
                return c != 0 ? c : x.Value.CompareTo(y.Value);
            });
            foreach (KeyValuePair<double, double> c in candidates)
            {
                if (result.Count >= s.BestCount) break;
                if (result.TrueForAll(delegate(Segment g) { return c.Value + len <= g.Start || c.Value >= g.Start + g.Length; }))
                    result.Add(new Segment(c.Value, len));
            }
            result.Sort(delegate(Segment x, Segment y) { return x.Start.CompareTo(y.Start); });
            return result;
        }

        /// <summary>Ищет паузу в речи рядом с точкой разреза (анализируется только небольшое окно).</summary>
        public static double? FindPause(FFmpeg ff, string file, double at, double window)
        {
            double begin = Math.Max(0, at - window);
            var args = new List<string> {
                "-hide_banner", "-nostdin", "-nostats", "-ss", F(begin), "-t", F(window * 2), "-i", file,
                "-vn", "-sn", "-af", "silencedetect=noise=-32dB:d=0.25", "-f", "null", "-" };
            RunResult r = ff.Run(args, null);
            if (r.ExitCode != 0) return null;
            double? best = null;
            double? start = null;
            foreach (Match m in Regex.Matches(r.Log, @"silence_(start|end):\s*(-?\d+(\.\d+)?)"))
            {
                double v = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                if (m.Groups[1].Value == "start") start = v;
                else if (start.HasValue)
                {
                    double mid = begin + (Math.Max(0, start.Value) + v) / 2;
                    if (!best.HasValue || Math.Abs(mid - at) < Math.Abs(best.Value - at)) best = mid;
                    start = null;
                }
            }
            return best;
        }

        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
    }
}
