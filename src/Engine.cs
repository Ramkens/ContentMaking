using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ContentMaker
{
    /// <summary>Очередь: берёт видео из папки, режет на части и рендерит их параллельно.</summary>
    public class Engine
    {
        static readonly string[] VideoExt = { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".flv", ".ts", ".m4v", ".wmv" };
        static readonly string[] AssetExt = { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".gif", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".m4v" };

        readonly Settings _s;
        readonly FFmpeg _ff;
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        readonly Random _random = new Random();
        readonly Dictionary<string, Asset> _assets = new Dictionary<string, Asset>();
        string _encoder;
        string _temp;
        int _parallel;

        public Action<string> Log = delegate { };
        /// <summary>Общий прогресс по текущему видео (0..1) и подпись.</summary>
        public Action<double, string> Progress = delegate { };
        public int Done, Skipped, Failed;

        public Engine(Settings s, FFmpeg ff)
        {
            _s = s.Clone();
            _s.Sanitize();
            _ff = ff;
            _ff.LowPriority = _s.LowPriority;
        }

        public void Cancel()
        {
            _stop.Set();
            _ff.CancelAll();
        }

        bool Stopping { get { return _stop.WaitOne(0); } }

        public void Run()
        {
            Validate();
            _temp = Path.Combine(Path.GetTempPath(), "ContentMaker_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(_temp);
            try
            {
                PrepareEncoder();
                var failedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                bool announced = false;
                while (!Stopping)
                {
                    var queue = new List<string>();
                    foreach (string f in ListVideos(_s.InputDir))
                    {
                        var info = new FileInfo(f);
                        string key = f + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
                        if (handled.Contains(key) || failedFiles.Contains(key)) continue;
                        if (_s.WatchFolder)
                        {
                            // Берём файл, только когда он перестал расти (докачался).
                            long previous;
                            bool stable = sizes.TryGetValue(f, out previous) && previous == info.Length && CanOpen(f);
                            sizes[f] = info.Length;
                            if (!stable) continue;
                        }
                        queue.Add(f);
                    }
                    if (queue.Count > 0) Log("Видео в очереди: " + queue.Count);
                    foreach (string f in queue)
                    {
                        if (Stopping) break;
                        var info = new FileInfo(f);
                        string key = f + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
                        bool ok = false;
                        try { ok = ProcessVideo(f); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            Failed++;
                            Log("ОШИБКА [" + Path.GetFileName(f) + "]: " + ex.Message);
                        }
                        if (ok) handled.Add(key); else failedFiles.Add(key);
                    }
                    if (!_s.WatchFolder)
                    {
                        if (handled.Count + failedFiles.Count == 0) Log("В папке нет видеофайлов: " + _s.InputDir);
                        break;
                    }
                    if (!announced || queue.Count > 0)
                    {
                        Log("Слежу за папкой, жду новые видео...");
                        Progress(0, "Ожидание новых видео");
                        announced = true;
                    }
                    _stop.WaitOne(5000);
                }
            }
            finally
            {
                try { Directory.Delete(_temp, true); }
                catch (Exception) { }
            }
        }

        void Validate()
        {
            if (!Directory.Exists(_s.InputDir)) throw new Exception("Не найдена папка с видео: " + _s.InputDir);
            if (string.IsNullOrEmpty(_s.OutputDir)) throw new Exception("Не указана папка для готовых роликов.");
            if (SamePath(_s.InputDir, _s.OutputDir)) throw new Exception("Папка результата должна отличаться от папки с видео.");
            Directory.CreateDirectory(_s.OutputDir);
            if (_s.BannerEnabled && ListAssets(_s.BannerPath).Count == 0) throw new Exception("Баннер включён, но файл/папка не найдены: " + _s.BannerPath);
            if (_s.OverlayEnabled && !File.Exists(_s.OverlayPath)) throw new Exception("Оверлей включён, но файл не найден: " + _s.OverlayPath);
            if (_s.Background == "image" && !File.Exists(_s.BackgroundImage)) throw new Exception("Не найдена картинка фона: " + _s.BackgroundImage);
        }

        void PrepareEncoder()
        {
            Progress(0, "Проверяю видеокарту...");
            if (_s.Encoder == "auto") _encoder = _ff.DetectEncoder();
            else if (_s.Encoder != "cpu" && !_ff.TestEncoder(_s.Encoder))
            {
                Log("Кодировщик " + _s.Encoder + " не запустился (проверь драйвер видеокарты). Переключаюсь на процессор.");
                _encoder = "cpu";
            }
            else _encoder = _s.Encoder;

            _parallel = _s.Parallel;
            if (_parallel == 0)
            {
                int cores = Environment.ProcessorCount;
                if (_encoder == "cpu") _parallel = cores >= 12 ? 2 : 1;
                else _parallel = cores >= 12 ? 3 : (cores >= 6 ? 2 : 1);
            }
            Log("Кодировщик: " + FFmpeg.EncoderCodec(_encoder) + ", одновременно частей: " + _parallel);
        }

        bool ProcessVideo(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            Log("--- " + Path.GetFileName(file));
            MediaInfo info = _ff.Probe(file);
            if (!info.HasVideo || info.Duration <= 0) throw new Exception("не удалось прочитать видео (повреждено или без длительности).");

            string title = DisplayTitle(name, _s.StripVideoId);
            // У каждого исходника своя папка, даже если названия совпадают.
            string baseName = SafeName(title);
            string safe = baseName;
            for (int k = 2; BelongsToOther(Path.Combine(_s.OutputDir, safe), Path.GetFileName(file)); k++)
                safe = baseName + " (" + k + ")";
            string dir = Path.Combine(_s.OutputDir, safe);
            Directory.CreateDirectory(dir);

            // План разрезов сохраняется, чтобы после перезапуска части совпали с уже готовыми.
            string planKey = FilterBuilder.F(info.Duration) + "|" + _s.PartSeconds + "|" + _s.EqualParts + "|" + _s.MinTailSeconds + "|" +
                             _s.SkipStartSeconds + "|" + _s.SkipEndSeconds + "|" + _s.CutOnSilence + "|" + _s.SilenceWindow + "|" + _s.Speed;
            string planFile = Path.Combine(dir, "plan.txt");
            List<Segment> segments = _s.SkipExisting ? LoadPlan(planFile, planKey) : null;
            if (segments == null)
            {
                if (_s.SkipExisting && File.Exists(planFile)) ArchiveOldParts(dir, safe);
                Progress(0, "Ищу удобные места для разреза: " + title);
                Func<double, double, double?> pause = null;
                if (info.HasAudio) pause = delegate(double at, double w) { return Planner.FindPause(_ff, file, at, w); };
                segments = Planner.Plan(info.Duration, _s, pause);
                SavePlan(planFile, planKey, Path.GetFileName(file), segments);
            }
            if (segments.Count == 0) throw new Exception("после обрезки начала/конца ничего не осталось.");
            Log("Длительность " + TimeSpan.FromSeconds((int)info.Duration) + ", частей: " + segments.Count);

            var jobs = new List<int>();
            for (int i = 0; i < segments.Count; i++)
            {
                if (_s.SkipExisting && File.Exists(PartPath(dir, safe, i + 1))) Skipped++;
                else jobs.Add(i);
            }
            if (jobs.Count < segments.Count) Log("Уже готово и пропущено: " + (segments.Count - jobs.Count));

            var progress = new double[segments.Count];
            for (int i = 0; i < segments.Count; i++) progress[i] = jobs.Contains(i) ? 0 : 1;
            int next = -1, failedHere = 0;
            Action report = delegate
            {
                double sum = 0; int ready = 0;
                foreach (double p in progress) { sum += p; if (p >= 1) ready++; }
                Progress(sum / progress.Length, title + " - готово " + ready + " из " + progress.Length);
            };
            report();

            var threads = new List<Thread>();
            for (int t = 0; t < Math.Min(_parallel, jobs.Count); t++)
            {
                var th = new Thread(delegate()
                {
                    while (!Stopping)
                    {
                        int k = Interlocked.Increment(ref next);
                        if (k >= jobs.Count) return;
                        int i = jobs[k];
                        try
                        {
                            RenderPart(file, info, title, segments, i, dir, safe,
                                       delegate(double p) { progress[i] = Math.Min(0.999, p); report(); });
                            progress[i] = 1;
                            Interlocked.Increment(ref Done);
                            Log("Готово: часть " + (i + 1) + "/" + segments.Count);
                            report();
                        }
                        catch (OperationCanceledException) { return; }
                        catch (Exception ex)
                        {
                            Interlocked.Increment(ref failedHere);
                            Interlocked.Increment(ref Failed);
                            Log("ОШИБКА в части " + (i + 1) + ": " + ex.Message);
                        }
                    }
                });
                th.IsBackground = true;
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads) th.Join();
            if (Stopping) throw new OperationCanceledException();

            if (failedHere == 0 && _s.MoveDone) MoveToDone(file);
            return failedHere == 0;
        }

        void RenderPart(string file, MediaInfo info, string title, List<Segment> segments, int i, string dir, string safe, Action<double> onProgress)
        {
            int number = i + 1;
            string label = _s.PartTemplate.Replace("{n}", number.ToString()).Replace("{total}", segments.Count.ToString());
            string png = Path.Combine(_temp, "text_" + Guid.NewGuid().ToString("N") + ".png");
            var job = MakeJob(file, info, segments[i], number, png);
            TextOverlay.Render(png, title, label, FilterBuilder.Layout(info.Width, info.Height, _s), _s);

            string final = PartPath(dir, safe, number);
            string temp = final.Substring(0, final.Length - 4) + ".rendering.mp4";

            // Запасные варианты: без аппаратного декодера, затем целиком на процессоре.
            var attempts = new List<KeyValuePair<string, bool>>();
            attempts.Add(new KeyValuePair<string, bool>(_encoder, _s.HwDecode));
            if (_s.HwDecode) attempts.Add(new KeyValuePair<string, bool>(_encoder, false));
            if (_encoder != "cpu") attempts.Add(new KeyValuePair<string, bool>("cpu", false));

            string error = "";
            try
            {
                for (int a = 0; a < attempts.Count; a++)
                {
                    Command c = FilterBuilder.Build(job, _s, attempts[a].Value, true);
                    var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "warning", "-nostats", "-progress", "pipe:1" };
                    args.AddRange(c.Inputs);
                    args.AddRange(new[] { "-filter_complex", c.Graph, "-map", "[vout]", "-map", "[aout]" });
                    args.AddRange(FFmpeg.EncoderArgs(attempts[a].Key, _s.Quality));
                    args.AddRange(new[] { "-r", _s.Fps.ToString(), "-c:a", "aac", "-b:a", "192k", "-ar", "48000",
                                          "-map_metadata", "-1", "-map_chapters", "-1", "-movflags", "+faststart",
                                          "-t", FilterBuilder.F(c.Duration), temp });
                    RunResult r = _ff.Run(args, delegate(double sec) { onProgress(sec / c.Duration); });
                    if (r.ExitCode == 0 && File.Exists(temp) && new FileInfo(temp).Length > 1000)
                    {
                        if (File.Exists(final)) File.Delete(final);
                        File.Move(temp, final);
                        if (_s.WriteCaptions)
                            File.WriteAllText(final.Substring(0, final.Length - 4) + ".txt",
                                              (title + " | " + label + "\r\n" + _s.Hashtags).Trim() + "\r\n", new UTF8Encoding(true));
                        return;
                    }
                    error = LastLines(r.Log, 8);
                    if (a + 1 < attempts.Count) Log("Часть " + number + ": попытка не удалась, пробую запасной режим.");
                }
                throw new Exception("ffmpeg не смог отрендерить:\r\n" + error);
            }
            finally
            {
                TryDelete(temp);
                TryDelete(png);
            }
        }

        PartJob MakeJob(string file, MediaInfo info, Segment segment, int number, string png)
        {
            var job = new PartJob();
            job.Source = file;
            job.SourceInfo = info;
            job.Segment = segment;
            job.TextPng = png;
            if (_s.BannerEnabled && number % _s.BannerEveryNth == 0)
            {
                List<string> list = ListAssets(_s.BannerPath);
                string pick; double jitter;
                lock (_random)
                {
                    pick = list[_random.Next(list.Count)];
                    jitter = (_random.NextDouble() * 2 - 1) * _s.BannerJitter;
                }
                job.Banner = GetAsset(pick);
                job.BannerAt = Math.Max(0, Math.Min(1, (_s.BannerPosition + jitter) / 100.0));
            }
            if (_s.OverlayEnabled) job.Overlay = GetAsset(_s.OverlayPath);
            if (_s.Background == "image") job.BackgroundImage = GetAsset(_s.BackgroundImage);
            return job;
        }

        Asset GetAsset(string path)
        {
            lock (_assets)
            {
                Asset a;
                if (_assets.TryGetValue(path, out a)) return a;
                a = new Asset();
                a.Path = path;
                a.Info = _ff.Probe(path);
                if (!a.Info.HasVideo) throw new Exception("Файл не читается как картинка/видео: " + path);
                _assets[path] = a;
                return a;
            }
        }

        /// <summary>Два кадра-примера: обычный и в момент баннера.</summary>
        public List<string> Preview(string outDir)
        {
            List<string> videos = Directory.Exists(_s.InputDir) ? ListVideos(_s.InputDir) : new List<string>();
            if (videos.Count == 0) throw new Exception("Для предпросмотра положи хотя бы одно видео в папку.");
            _temp = outDir;
            Directory.CreateDirectory(outDir);
            string file = videos[0];
            MediaInfo info = _ff.Probe(file);
            if (!info.HasVideo || info.Duration <= 0) throw new Exception("Не удалось прочитать " + Path.GetFileName(file));
            string title = DisplayTitle(Path.GetFileNameWithoutExtension(file), _s.StripVideoId);
            string png = Path.Combine(outDir, "text.png");
            TextOverlay.Render(png, title, _s.PartTemplate.Replace("{n}", "1").Replace("{total}", "5"),
                               FilterBuilder.Layout(info.Width, info.Height, _s), _s);
            double length = Math.Min(6, info.Duration);
            var segment = new Segment(Math.Max(0, Math.Min(info.Duration * 0.3, info.Duration - length)), length);
            _s.BannerEveryNth = 1;
            _s.BannerJitter = 0;
            _s.BannerPosition = 50;
            if (_s.BannerEnabled && ListAssets(_s.BannerPath).Count == 0) _s.BannerEnabled = false;
            if (_s.OverlayEnabled && !File.Exists(_s.OverlayPath)) _s.OverlayEnabled = false;
            if (_s.Background == "image" && !File.Exists(_s.BackgroundImage)) _s.Background = "blur";
            PartJob job = MakeJob(file, info, segment, 1, png);

            var result = new List<string>();
            Command c = FilterBuilder.Build(job, _s, false, false);
            var times = new List<double> { 1.0 };
            if (c.BannerStart >= 0) times.Add(c.BannerStart + Math.Min(1.0, c.BannerDuration / 2));
            for (int i = 0; i < times.Count; i++)
            {
                string outPng = Path.Combine(outDir, "preview" + i + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".png");
                var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error" };
                args.AddRange(c.Inputs);
                args.AddRange(new[] { "-filter_complex", c.Graph, "-map", "[vout]", "-ss", FilterBuilder.F(Math.Min(times[i], c.Duration - 0.2)),
                                      "-frames:v", "1", "-update", "1", outPng });
                RunResult r = _ff.Run(args, null);
                if (r.ExitCode != 0 || !File.Exists(outPng)) throw new Exception("Предпросмотр не получился:\r\n" + LastLines(r.Log, 8));
                result.Add(outPng);
            }
            return result;
        }

        // ---------- вспомогательное ----------

        public static List<string> ListVideos(string dir)
        {
            var list = new List<string>();
            foreach (string f in Directory.GetFiles(dir))
                if (Array.IndexOf(VideoExt, Path.GetExtension(f).ToLowerInvariant()) >= 0 && !Path.GetFileName(f).StartsWith("._")
                    && !Regex.IsMatch(Path.GetFileName(f), @"\.(temp|f\d+)\.\w+$"))   // незаконченные файлы yt-dlp
                    list.Add(f);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        static List<string> ListAssets(string path)
        {
            var list = new List<string>();
            if (File.Exists(path)) list.Add(path);
            else if (Directory.Exists(path))
                foreach (string f in Directory.GetFiles(path))
                    if (Array.IndexOf(AssetExt, Path.GetExtension(f).ToLowerInvariant()) >= 0) list.Add(f);
            return list;
        }

        public static string DisplayTitle(string fileName, bool stripId)
        {
            string t = fileName;
            if (stripId) t = Regex.Replace(t, @"\s*\[[A-Za-z0-9_-]{11}\]$|\s*\[v?\d{8,12}\]$", "");
            // yt-dlp заменяет запрещённые в именах файлов символы на "двойников" - возвращаем обычные.
            const string odd = "\uFF1A\uFF5C\uFF1F\uFF02\uFF0A\uFF1C\uFF1E\u29F8\u29F9";
            const string normal = ":|?\"*<>/\\";
            var sb = new StringBuilder();
            foreach (char c in t)
            {
                // Эмодзи шрифт не нарисует (будут квадратики) - убираем.
                if (char.IsSurrogate(c) || (c >= '\u2600' && c <= '\u27BF') || c == '\uFE0F' || c == '\u200D') continue;
                int i = odd.IndexOf(c);
                sb.Append(i >= 0 ? normal[i] : c);
            }
            t = Regex.Replace(sb.ToString().Replace('_', ' '), @"\s+", " ").Trim();
            return t.Length == 0 ? fileName : t;
        }

        public static string SafeName(string title)
        {
            var sb = new StringBuilder();
            foreach (char c in title) sb.Append("<>:\"/\\|?*".IndexOf(c) >= 0 || c < 32 ? ' ' : c);
            string s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim(' ', '.');
            if (s.Length > 70)
            {
                // Длинные названия укорачиваем и добавляем метку, чтобы два похожих не склеились.
                uint hash = 2166136261;
                foreach (char c in title) hash = unchecked((hash ^ c) * 16777619);
                int cut = char.IsHighSurrogate(s[59]) ? 59 : 60;
                s = s.Substring(0, cut).Trim() + " " + hash.ToString("x8");
            }
            if (s.Length == 0 || Regex.IsMatch(s, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$", RegexOptions.IgnoreCase)) s = "video_" + s;
            return s;
        }

        static string PartPath(string dir, string safe, int number)
        {
            return Path.Combine(dir, safe + " - part " + number.ToString("000") + ".mp4");
        }

        // Формат plan.txt: настройки нарезки, имя исходника, затем "начало длина" для каждой части.
        static bool BelongsToOther(string dir, string sourceName)
        {
            string plan = Path.Combine(dir, "plan.txt");
            if (!File.Exists(plan)) return false;
            string[] lines = File.ReadAllLines(plan, Encoding.UTF8);
            return lines.Length > 1 && !string.Equals(lines[1], sourceName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Если настройки нарезки изменились, старые части не смешиваются с новыми.</summary>
        void ArchiveOldParts(string dir, string safe)
        {
            string[] old = Directory.GetFiles(dir);
            string target = Path.Combine(dir, "_старые " + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            int moved = 0;
            foreach (string f in old)
            {
                string n = Path.GetFileName(f);
                if (!n.StartsWith(safe + " - part ") || !(n.EndsWith(".mp4") || n.EndsWith(".txt"))) continue;
                Directory.CreateDirectory(target);
                File.Move(f, Path.Combine(target, n));
                moved++;
            }
            if (moved > 0) Log("Настройки нарезки изменились: старые части перенесены в " + Path.GetFileName(target));
        }

        static List<Segment> LoadPlan(string file, string key)
        {
            try
            {
                if (!File.Exists(file)) return null;
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                if (lines.Length < 3 || lines[0] != key) return null;
                var list = new List<Segment>();
                for (int i = 2; i < lines.Length; i++)
                {
                    string[] p = lines[i].Split(' ');
                    list.Add(new Segment(double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture),
                                         double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)));
                }
                return list;
            }
            catch (Exception) { return null; }
        }

        static void SavePlan(string file, string key, string sourceName, List<Segment> segments)
        {
            var lines = new List<string> { key, sourceName };
            foreach (Segment s in segments) lines.Add(FilterBuilder.F(s.Start) + " " + FilterBuilder.F(s.Length));
            File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(false));
        }

        void MoveToDone(string file)
        {
            try
            {
                string dir = Path.Combine(_s.InputDir, "_готово");
                Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, Path.GetFileName(file));
                if (File.Exists(target))
                    target = Path.Combine(dir, Path.GetFileNameWithoutExtension(file) + " " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(file));
                File.Move(file, target);
            }
            catch (Exception ex) { Log("Не удалось переместить исходник: " + ex.Message); }
        }

        static bool CanOpen(string file)
        {
            try { using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; }
            catch (Exception) { return false; }
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        static string LastLines(string log, int n)
        {
            string[] l = log.Split('\n');
            int from = Math.Max(0, l.Length - n);
            return string.Join("\r\n", l, from, l.Length - from);
        }

        static void TryDelete(string f)
        {
            try { if (File.Exists(f)) File.Delete(f); }
            catch (Exception) { }
        }
    }
}
