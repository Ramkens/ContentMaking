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
