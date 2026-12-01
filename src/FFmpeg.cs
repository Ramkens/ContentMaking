using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ContentMaker
{
    public class MediaInfo
    {
        public double Duration;
        public int Width;      // с учётом поворота и неквадратных пикселей
        public int Height;
        public bool HasVideo;
        public bool HasAudio;
        public string VideoCodec = "";
        public double Fps;
        public bool Bt601;     // цвета записаны по старому стандарту SD
    }

    public class RunResult
    {
        public int ExitCode;
        public string Log = "";
    }

    /// <summary>Запуск ffmpeg.exe: поиск, разбор информации о файле, прогресс, отмена.</summary>
    public class FFmpeg
    {
        public readonly string Path;
        readonly object _lock = new object();
        readonly List<Process> _running = new List<Process>();
        volatile bool _cancelled;
        public bool LowPriority = true;

        public FFmpeg(string path) { Path = path; }

        public bool Cancelled { get { return _cancelled; } }

        public static string Find(string appDir)
        {
            bool windows = System.IO.Path.DirectorySeparatorChar == '\\';
            string name = windows ? "ffmpeg.exe" : "ffmpeg";
            string env = Environment.GetEnvironmentVariable("CONTENTMAKER_FFMPEG");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            foreach (string c in new[] { System.IO.Path.Combine(appDir, name), System.IO.Path.Combine(System.IO.Path.Combine(appDir, "ffmpeg"), name) })
                if (File.Exists(c)) return c;
            string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathVar.Split(System.IO.Path.PathSeparator))
            {
                try
                {
                    if (dir.Trim().Length == 0) continue;
                    string c = System.IO.Path.Combine(dir.Trim(), name);
                    if (File.Exists(c)) return c;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        /// <summary>Экранирование аргумента по правилам командной строки Windows.</summary>
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '\n', '"', '\'' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in a)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1); sb.Append('"'); slashes = 0; continue; }
                sb.Append('\\', slashes); slashes = 0; sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public RunResult Run(IList<string> args, Action<double> onTime)
        {
            return Run(args, onTime, null, null);
        }

        /// <param name="onLine">каждая строка stdout</param>
        /// <param name="writeInput">пишет данные в stdin ffmpeg (сырые кадры)</param>
        public RunResult Run(IList<string> args, Action<double> onTime, Action<string> onLine, Action<Stream> writeInput)
        {
            var cmd = new StringBuilder();
            foreach (string a in args) cmd.Append(Quote(a)).Append(' ');
            var psi = new ProcessStartInfo(Path, cmd.ToString());
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardInput = true;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.StandardOutputEncoding = Encoding.UTF8;

            var tail = new LinkedList<string>();
            var p = new Process();
            p.StartInfo = psi;
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                lock (tail)
                {
                    tail.AddLast(e.Data);
                    if (tail.Count > 400) tail.RemoveFirst();
                }
            };
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (onLine != null) onLine(e.Data);
                if (onTime == null) return;
                if (e.Data.StartsWith("out_time_us=") || e.Data.StartsWith("out_time_ms="))
                {
                    long us;
                    if (long.TryParse(e.Data.Substring(e.Data.IndexOf('=') + 1), out us) && us >= 0)
                        onTime(us / 1000000.0);
                }
            };

            lock (_lock)
            {
                if (_cancelled) throw new OperationCanceledException();
                p.Start();
                _running.Add(p);
            }
            try
            {
                if (LowPriority)
                {
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
                    catch (Exception) { }
                }
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                if (writeInput != null)
                {
                    // Если ffmpeg упал, запись в его stdin бросит IOException - причина будет в логе.
                    try { writeInput(p.StandardInput.BaseStream); }
                    catch (IOException) { }
                    catch (Exception) { try { p.Kill(); } catch (Exception) { } throw; }
                }
                try { p.StandardInput.Close(); }
                catch (IOException) { }
                p.WaitForExit();
                if (_cancelled) throw new OperationCanceledException();
                var r = new RunResult();
                r.ExitCode = p.ExitCode;
                lock (tail) r.Log = string.Join("\n", new List<string>(tail).ToArray());
                return r;
            }
            finally
            {
                lock (_lock) _running.Remove(p);
                p.Dispose();
            }
        }

        public void CancelAll()
        {
            lock (_lock)
            {
                _cancelled = true;
                foreach (Process p in _running)
                {
                    try { p.Kill(); }
                    catch (Exception) { }
                }
            }
        }

        public MediaInfo Probe(string file)
        {
            // Без ffprobe: "ffmpeg -i файл" печатает всё нужное в stderr.
            RunResult r = Run(new List<string> { "-hide_banner", "-nostdin", "-i", file }, null);
            var m = new MediaInfo();
            string[] lines = r.Log.Split('\n');
            bool inInput = false, inVideo = false;
            double sar = 1, rotation = 0;
            foreach (string line in lines)
            {
                if (line.StartsWith("Input #")) inInput = true;
                if (!inInput) continue;
                Match d = Regex.Match(line, @"^\s*Duration:\s*(\d+):(\d+):(\d+(\.\d+)?)");
                if (d.Success)
                    m.Duration = int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 +
                                 double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture);
                if (Regex.IsMatch(line, @"^\s*Stream #"))
                {
                    inVideo = false;
                    if (line.Contains("Audio:")) m.HasAudio = true;
                    if (!m.HasVideo && line.Contains("Video:") && !line.Contains("(attached pic)"))
                    {
                        Match size = Regex.Match(line, @",\s(\d{2,5})x(\d{2,5})");
                        if (size.Success)
                        {
                            m.HasVideo = true;
                            inVideo = true;
                            m.Width = int.Parse(size.Groups[1].Value);
                            m.Height = int.Parse(size.Groups[2].Value);
                            m.VideoCodec = Regex.Match(line, @"Video:\s*(\w+)").Groups[1].Value;
                            Match fr = Regex.Match(line, @"(\d+(\.\d+)?) fps");
                            if (fr.Success) m.Fps = double.Parse(fr.Groups[1].Value, CultureInfo.InvariantCulture);
                            m.Bt601 = line.Contains("smpte170m") || line.Contains("bt470bg");
                            Match s = Regex.Match(line, @"SAR (\d+):(\d+)");
                            if (s.Success && s.Groups[1].Value != "0" && s.Groups[2].Value != "0")
                                sar = double.Parse(s.Groups[1].Value) / double.Parse(s.Groups[2].Value);
                        }
                    }
                }
                if (inVideo)
                {
                    Match rot = Regex.Match(line, @"(rotation of|rotate\s*:)\s*(-?\d+(\.\d+)?)");
                    if (rot.Success) rotation = double.Parse(rot.Groups[2].Value, CultureInfo.InvariantCulture);
                }
            }
            if (sar > 0.1 && sar < 10) m.Width = (int)Math.Round(m.Width * sar);
            if (Math.Abs(Math.Abs(rotation) % 180 - 90) < 1) { int t = m.Width; m.Width = m.Height; m.Height = t; }
            return m;
        }

        public static string EncoderCodec(string enc)
        {
            if (enc == "nvenc") return "h264_nvenc";
            if (enc == "qsv") return "h264_qsv";
            if (enc == "amf") return "h264_amf";
            return "libx264";
        }

        /// <param name="quality">max | high | fast | safe (минимум опций для старых видеокарт)</param>
        public static List<string> EncoderArgs(string enc, string quality)
        {
            int lvl = quality == "max" ? 0 : (quality == "high" ? 1 : 2);
            var a = new List<string> { "-c:v", EncoderCodec(enc) };
            if (enc == "nvenc")
            {
                if (quality == "safe") a.AddRange(new[] { "-preset", "p4", "-rc", "vbr", "-cq", "21", "-b:v", "0" });
                else
                {
                    a.AddRange(new[] { "-preset", Pick(lvl, "p7", "p6", "p4"), "-tune", "hq", "-rc", "vbr", "-cq", Pick(lvl, "17", "19", "23"),
                                       "-b:v", "0", "-maxrate", Pick(lvl, "30M", "20M", "12M"), "-bufsize", Pick(lvl, "60M", "40M", "24M"),
                                       "-spatial-aq", "1" });
                    if (lvl == 0) a.AddRange(new[] { "-multipass", "fullres", "-rc-lookahead", "20", "-temporal-aq", "1", "-bf", "3" });
                }
                a.AddRange(new[] { "-profile:v", "high", "-pix_fmt", "yuv420p" });
            }
            else if (enc == "qsv")
                a.AddRange(new[] { "-preset", quality == "safe" ? "medium" : Pick(lvl, "veryslow", "slower", "medium"),
                                   "-global_quality", Pick(lvl, "17", "20", "23"), "-pix_fmt", "nv12" });
            else if (enc == "amf")
                a.AddRange(new[] { "-quality", quality == "safe" ? "balanced" : Pick(lvl, "quality", "quality", "balanced"), "-rc", "cqp",
                                   "-qp_i", Pick(lvl, "17", "19", "23"), "-qp_p", Pick(lvl, "19", "21", "25"), "-pix_fmt", "yuv420p" });
            else
                a.AddRange(new[] { "-preset", Pick(lvl, "slow", "medium", "veryfast"), "-crf", Pick(lvl, "17", "19", "22"), "-pix_fmt", "yuv420p" });
            return a;
        }

        static string Pick(int level, string max, string high, string fast) { return level == 0 ? max : (level == 1 ? high : fast); }

        /// <summary>Проверяет аппаратный кодировщик реальным пробным кодированием.</summary>
        public bool TestEncoder(string enc, string quality)
        {
            var a = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=30:d=0.5" };
            a.AddRange(EncoderArgs(enc, quality));
            a.AddRange(new[] { "-f", "null", "-" });
            return Run(a, null).ExitCode == 0;
        }
    }
}
