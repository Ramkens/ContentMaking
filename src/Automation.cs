using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ContentMaker
{
    /// <summary>Готовые части на диске: папка результата / папка видео / "название - part 001.mp4".</summary>
    public static class Library
    {
        static readonly Regex PartName = new Regex(@" - part \d{3,}\.mp4$", RegexOptions.IgnoreCase);

        public static List<string> Parts(string outputDir)
        {
            var list = new List<string>();
            if (!Directory.Exists(outputDir)) return list;
            string[] dirs = Directory.GetDirectories(outputDir);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string d in dirs) list.AddRange(PartsIn(d));
            return list;
        }

        static List<string> PartsIn(string dir)
        {
            var list = new List<string>();
            foreach (string f in Directory.GetFiles(dir, "*.mp4"))
                if (PartName.IsMatch(Path.GetFileName(f))) list.Add(f);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>Сколько частей уже сделано из этого исходника (папку узнаём по plan.txt).</summary>
        public static int CountFor(Settings s, string video)
        {
            if (!Directory.Exists(s.OutputDir)) return 0;
            string name = Engine.SafeName(Engine.DisplayTitle(Path.GetFileNameWithoutExtension(video), s.StripVideoId));
            for (int k = 1; k < 100; k++)
            {
                string dir = Path.Combine(s.OutputDir, k == 1 ? name : name + " (" + k + ")"), plan = Path.Combine(dir, "plan.txt");
                if (!File.Exists(plan)) return 0;
                string[] lines = File.ReadAllLines(plan, Encoding.UTF8);
                if (lines.Length > 1 && string.Equals(lines[1], Path.GetFileName(video), StringComparison.OrdinalIgnoreCase)) return PartsIn(dir).Count;
            }
            return 0;
        }

        public static string Sibling(string part, string extension) { return part.Substring(0, part.Length - 4) + extension; }

        public static string Description(string part)
        {
            string f = Sibling(part, ".txt");
            return File.Exists(f) ? File.ReadAllText(f, Encoding.UTF8).Trim() : Path.GetFileNameWithoutExtension(part);
        }
    }

    /// <summary>Хэштеги из слов названия: "Стрим по Minecraft" -> #стрим #minecraft.</summary>
    public static class Tags
    {
        static readonly HashSet<string> Skip = new HashSet<string> {
            "часть", "серия", "выпуск", "этот", "этого", "когда", "чтобы", "если", "него", "только", "очень", "себя", "меня", "тебя", "потому", "после",
            "перед", "через", "самый", "самые", "было", "будет", "есть", "what", "with", "this", "that", "from", "your", "have", "part", "video", "official" };

        public static List<string> FromTitle(string title, int max)
        {
            var result = new List<string>();
            foreach (Match m in Regex.Matches(title.ToLowerInvariant(), @"[\p{L}\p{Nd}]+"))
            {
                string w = m.Value;
                if (w.Length < 4 || Skip.Contains(w) || Regex.IsMatch(w, @"^\d+$") || result.Contains("#" + w)) continue;
                result.Add("#" + w);
                if (result.Count >= max) break;
            }
            return result;
        }

        /// <summary>Дописывает недостающие хэштеги к описанию. Первая строка описания - "название | часть".</summary>
        public static string Extend(string description, int max)
        {
            string text = description.Trim();
            string title = text.Split('\n')[0];
            int bar = title.LastIndexOf(" | ", StringComparison.Ordinal);
            if (bar > 0) title = title.Substring(0, bar);
            var have = new HashSet<string>(text.ToLowerInvariant().Split(' ', '\r', '\n'));
            var add = FromTitle(title, max).FindAll(delegate(string t) { return !have.Contains(t); });
            if (add.Count == 0) return text;
            return text + (text.IndexOf('\n') < 0 ? "\r\n" : " ") + string.Join(" ", add.ToArray());
        }
    }

    public class Post
    {
        public DateTime When;
        public string File = "";   // путь относительно папки результата
        public bool Done;
    }

    /// <summary>
    /// План публикаций. Хранится в "schedule.tsv", рядом кладётся таблица для Excel.
    /// Сама программа ничего не публикует: план подсказывает, что и когда выложить.
    /// </summary>
    public static class Schedule
    {
        const string Format = "yyyy-MM-dd HH:mm";
        static readonly object Gate = new object();

        public static string TablePath(string outputDir) { return Path.Combine(outputDir, "План публикаций.csv"); }
        static string StorePath(string outputDir) { return Path.Combine(outputDir, "schedule.tsv"); }

        public static List<Post> Load(string outputDir)
        {
            lock (Gate)
            {
                var list = new List<Post>();
                string f = StorePath(outputDir);
                if (!File.Exists(f)) return list;
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    string[] p = line.Split('\t');
                    DateTime when;
                    if (p.Length < 3 || !DateTime.TryParseExact(p[0], Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out when)) continue;
                    list.Add(new Post { When = when, Done = p[1] == "1", File = p[2] });
                }
                return list;
            }
        }

        public static void Save(string outputDir, List<Post> posts)
        {
            lock (Gate)
            {
                var store = new List<string>();
                var table = new StringBuilder("Дата;Время;Файл;Описание;Опубликовано\r\n");
                foreach (Post p in posts)
                {
                    store.Add(p.When.ToString(Format, CultureInfo.InvariantCulture) + "\t" + (p.Done ? "1" : "0") + "\t" + p.File);
                    string full = Path.Combine(outputDir, p.File);
                    table.Append(p.When.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)).Append(';').Append(p.When.ToString("HH:mm", CultureInfo.InvariantCulture)).Append(';')
                         .Append(Cell(p.File)).Append(';').Append(Cell(File.Exists(full) ? Library.Description(full) : "")).Append(';').Append(p.Done ? "да" : "").Append("\r\n");
                }
                File.WriteAllLines(StorePath(outputDir), store.ToArray(), new UTF8Encoding(false));
                try { File.WriteAllText(TablePath(outputDir), table.ToString(), new UTF8Encoding(true)); }
                catch (IOException) { }   // таблица открыта в Excel - обновится в следующий раз
            }
        }

        static string Cell(string v)
        {
            v = v.Replace("\r", "").Replace("\n", " ");
            if (v.Length > 0 && "=+-@".IndexOf(v[0]) >= 0) v = "'" + v;   // чтобы Excel не принял текст за формулу
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>Время публикаций внутри дня: равномерно от PostFrom до PostTo.</summary>
        public static List<TimeSpan> Slots(Settings s)
        {
            var list = new List<TimeSpan>();
            int n = s.PostTo > s.PostFrom ? s.PostsPerDay : 1;
            for (int i = 0; i < n; i++)
                list.Add(TimeSpan.FromMinutes(Math.Round((s.PostFrom + (n == 1 ? 0 : (s.PostTo - s.PostFrom) * i / (n - 1))) * 60)));
            return list;
        }

        /// <summary>
        /// Добавляет в план новые части и убирает удалённые. rebuild - заново расставить всё неопубликованное с завтрашнего дня.
        /// </summary>
        public static List<Post> Update(Settings s, bool rebuild, DateTime now)
        {
            lock (Gate)
            {
                List<Post> posts = Load(s.OutputDir);
                posts.RemoveAll(delegate(Post p) { return !p.Done && (rebuild || !File.Exists(Path.Combine(s.OutputDir, p.File))); });
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                DateTime last = now.Date.AddDays(1).AddMinutes(-1);   // первая публикация не раньше завтра
                foreach (Post p in posts)
                {
                    known.Add(p.File);
                    if (!p.Done && p.When > last) last = p.When;
                }
                List<TimeSpan> slots = Slots(s);
                string root = s.OutputDir.TrimEnd('\\', '/');
                foreach (string part in Library.Parts(s.OutputDir))
                {
                    string relative = part.Substring(root.Length).TrimStart('\\', '/');
                    if (!known.Add(relative)) continue;
                    last = NextSlot(last, slots);
                    posts.Add(new Post { When = last, File = relative });
                }
                posts.Sort(delegate(Post a, Post b) { int c = a.When.CompareTo(b.When); return c != 0 ? c : string.CompareOrdinal(a.File, b.File); });
                Save(s.OutputDir, posts);
                return posts;
            }
        }

        static DateTime NextSlot(DateTime after, List<TimeSpan> slots)
        {
            for (DateTime day = after.Date; ; day = day.AddDays(1))
                foreach (TimeSpan t in slots)
                    if (day + t > after) return day + t;
        }
    }

    /// <summary>
    /// Работает рядом с рендером: как только часть готова, делает обложку, дописывает хэштеги и ставит её в план.
    /// Повторный проход ничего не портит: готовое пропускается.
    /// </summary>
    public class PostWorker : IDisposable
    {
        readonly Settings _s;
        readonly FFmpeg _ff;
        readonly Action<string> _log;
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        readonly HashSet<string> _bad = new HashSet<string>();
        Thread _thread;
        int _planned = -1;
        /// <summary>Вызывается (не из потока окна), когда план изменился.</summary>
        public Action Changed = delegate { };

        public PostWorker(Settings s, FFmpeg ff, Action<string> log)
        {
            _s = s.Clone();
            _s.Sanitize();
            _ff = ff;
            _ff.LowPriority = _s.LowPriority;
            _log = log;
        }

        public void Start()
        {
            _thread = new Thread(delegate()
            {
                while (!_stop.WaitOne(8000)) Pass(false);
            });
            _thread.IsBackground = true;
            _thread.Start();
        }

        /// <summary>Рендер закончен: дождаться фонового прохода и доделать остаток.</summary>
        public void Finish()
        {
            _stop.Set();
            if (_thread != null) _thread.Join();
            Pass(true);
        }

        public void Cancel() { _stop.Set(); _ff.CancelAll(); }
        public void Dispose() { Cancel(); }

        void Pass(bool final)
        {
            try
            {
                List<string> parts = Library.Parts(_s.OutputDir);
                foreach (string part in parts)
                {
                    if (!final && _stop.WaitOne(0)) return;
                    if (_bad.Contains(part)) continue;
                    DateTime made = File.GetLastWriteTimeUtc(part);
                    // Описание появляется сразу после видео - даём ему время записаться.
                    if (!final && (DateTime.UtcNow - made).TotalSeconds < 3) continue;
                    try
                    {
                        if (_s.SmartTags) AddTags(part, made);
                        if (_s.MakeCovers) MakeCover(part, made);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _bad.Add(part);
                        _log("Обложка или описание не получились [" + Path.GetFileName(part) + "]: " + ex.Message);
                    }
                }
                if (_s.ScheduleEnabled && (final || parts.Count != _planned) && Directory.Exists(_s.OutputDir))
                {
                    _planned = parts.Count;
                    List<Post> posts = Schedule.Update(_s, false, DateTime.Now);
                    if (final && posts.Count > 0) _log("План публикаций обновлён, роликов в нём: " + posts.Count);
                    Changed();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log("Автоматизация: " + ex.Message); }
        }

        void AddTags(string part, DateTime made)
        {
            string f = Library.Sibling(part, ".txt");
            // Описание, которое правили руками позже, не трогаем.
            if (!File.Exists(f) || File.GetLastWriteTimeUtc(f) > made.AddSeconds(15)) return;
            string old = File.ReadAllText(f, Encoding.UTF8).Trim(), text = Tags.Extend(old, 3);
            if (text == old) return;
            File.WriteAllText(f, text + "\r\n", new UTF8Encoding(true));
            File.SetLastWriteTimeUtc(f, made);
        }

        void MakeCover(string part, DateTime made)
        {
            string jpg = Library.Sibling(part, ".jpg");
            if (File.Exists(jpg) && File.GetLastWriteTimeUtc(jpg) >= made) return;
            // thumbnail выбирает самый характерный кадр, а не чёрный или смазанный.
            RunResult r = _ff.Run(new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error", "-ss", "0.5", "-t", "12", "-i", part,
                "-vf", "fps=5,thumbnail=60", "-frames:v", "1", "-update", "1", "-q:v", "2", jpg }, null);
            if (r.ExitCode != 0 || !File.Exists(jpg)) throw new Exception("ffmpeg: " + r.Log);
        }
    }

    /// <summary>Автонастройка: смотрит на видео и подбирает разумные параметры, объясняя каждый.</summary>
    public class AutoTune
    {
        readonly List<Action<Settings>> _actions = new List<Action<Settings>>();
        public readonly List<string> Notes = new List<string>();

        void Set(string note, Action<Settings> action) { Notes.Add(note); _actions.Add(action); }
        public void ApplyTo(Settings s) { foreach (Action<Settings> a in _actions) a(s); s.Sanitize(); }

        public static AutoTune Analyze(FFmpeg ff, string file)
        {
            MediaInfo info = ff.Probe(file);
            if (!info.HasVideo || info.Duration <= 0) throw new Exception("Не удалось прочитать " + Path.GetFileName(file));
            AutoTune t = Decide(info);
            if (info.HasAudio)
            {
                int quiet = (int)LeadingSilence(ff, file, Math.Min(180, info.Duration / 3));
                if (quiet >= 3) t.Set("Тишина в начале: пропускаю " + quiet + " с", delegate(Settings s) { s.SkipStartSeconds = quiet; });
                else t.Set("Тишины в начале нет: начинаю с первой секунды", delegate(Settings s) { s.SkipStartSeconds = 0; });
            }
            return t;
        }

        public static AutoTune Decide(MediaInfo info)
        {
            var t = new AutoTune();
            double min = info.Duration / 60;
            if (info.Height > info.Width)
                t.Set("Видео уже вертикальное: режим \"Классика\" без обрезки", delegate(Settings s) { s.Mode = "classic"; s.Zoom = 100; });
            if (min >= 40 && info.HasAudio)
            {
                int count = Math.Max(5, Math.Min(20, (int)Math.Round(min / 10)));
                t.Set("Длинная запись (" + (int)min + " мин): беру " + count + " самых громких моментов по 70 с",
                      delegate(Settings s) { s.CutMode = "best"; s.BestCount = count; s.PartSeconds = 70; });
            }
            else if (info.Duration <= 90)
                t.Set("Короткое видео: один ролик целиком", delegate(Settings s) { s.CutMode = "all"; s.EqualParts = false; s.PartSeconds = 90; });
            else
                t.Set("Режу всё видео на равные части примерно по 70 с", delegate(Settings s) { s.CutMode = "all"; s.EqualParts = true; s.PartSeconds = 70; });
            if (Math.Min(info.Width, info.Height) <= 720) t.Set("Разрешение " + info.Width + "x" + info.Height + ": включаю чёткость", delegate(Settings s) { s.Sharpen = true; });
            else t.Set("Разрешение " + info.Width + "x" + info.Height + ": чёткость не нужна", delegate(Settings s) { s.Sharpen = false; });
            if (info.HasAudio)
                t.Set("Звук есть: режу в паузах и выравниваю громкость", delegate(Settings s) { s.CutOnSilence = true; s.NormalizeAudio = true; });
            else
                t.Set("Звука нет: паузы и громкость отключаю", delegate(Settings s) { s.CutOnSilence = false; s.NormalizeAudio = false; });
            return t;
        }

        static double LeadingSilence(FFmpeg ff, string file, double limit)
        {
            RunResult r = ff.Run(new List<string> { "-hide_banner", "-nostdin", "-nostats", "-t", FilterBuilder.F(limit), "-i", file,
                "-vn", "-sn", "-af", "silencedetect=noise=-45dB:d=1", "-f", "null", "-" }, null);
            Match start = Regex.Match(r.Log, @"silence_start:\s*(-?\d+(\.\d+)?)"), end = Regex.Match(r.Log, @"silence_end:\s*(\d+(\.\d+)?)");
            if (r.ExitCode != 0 || !start.Success || !end.Success) return 0;
            if (double.Parse(start.Groups[1].Value, CultureInfo.InvariantCulture) > 0.3) return 0;
            return double.Parse(end.Groups[1].Value, CultureInfo.InvariantCulture);
        }
    }
}
