using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using ContentMaker.Ui;

namespace ContentMaker
{
    /// <summary>Очередь с миниатюрами, автонастройка, отложенный старт и план публикаций.</summary>
    public partial class MainForm
    {
        class Card { public Image Thumb; public MediaInfo Info; }

        RowList _videos, _posts;
        StepTiles _steps;
        CutBar _cutBar;
        TextBox _title;
        Label _tuneNote, _planNote;
        PostWorker _post;
        readonly Dictionary<string, Card> _cards = new Dictionary<string, Card>();
        readonly System.Windows.Forms.Timer _delay = new System.Windows.Forms.Timer();
        DateTime _startAt;
        readonly Dictionary<string, Image> _covers = new Dictionary<string, Image>();
        int _scan, _coverScan;
        bool _tuning;

        static string Hour(double v) { return TimeSpan.FromHours(v).ToString(@"hh\:mm"); }

        // ---------- очередь ----------

        void RefreshVideos()
        {
            var list = new List<string>();
            try { if (Directory.Exists(_s.InputDir)) list = Engine.ListVideos(_s.InputDir); }
            catch (Exception ex) { Append(ex.Message); }
            if (!list.Contains(_selectedVideo)) _selectedVideo = list.Count > 0 ? list[0] : null;
            var rows = new List<RowItem>();
            foreach (string f in list) rows.Add(new RowItem { Tag = f });
            foreach (RowItem r in rows) Describe(r);
            if (_videos.SetItems(rows, _selectedVideo)) foreach (Page p in _pages) if (p.Visible) p.Relayout();
            ShowTitle();
            UpdateHints();
            LoadCards(list);
        }

        void Describe(RowItem row)
        {
            var file = (string)row.Tag;
            Card c;
            _cards.TryGetValue(file, out c);
            row.Title = Titles.Get(file) ?? Path.GetFileNameWithoutExtension(file);
            row.Thumb = c != null ? c.Thumb : null;
            row.Sub = c == null ? "читаю файл..." : c.Info == null ? "не удалось прочитать" :
                TimeSpan.FromSeconds((int)c.Info.Duration) + "   " + c.Info.Width + "x" + c.Info.Height + (c.Info.HasAudio ? "" : "   без звука");
            int parts = 0;
            try { parts = Library.CountFor(_s, file); }
            catch (Exception) { }
            row.Good = parts > 0;
            row.Badge = parts > 0 ? "готово: " + parts : "в очереди";
        }

        /// <summary>Миниатюры и длительность читаются в фоне, чтобы окно не подвисало.</summary>
        void LoadCards(List<string> files)
        {
            int scan = ++_scan;
            List<string> todo = files.FindAll(delegate(string f) { return !_cards.ContainsKey(f); });
            string path = FFmpeg.Find(_appDir);
            if (todo.Count == 0 || path == null) return;
            var ff = new FFmpeg(path);
            var th = new Thread(delegate()
            {
                foreach (string f in todo)
                {
                    if (scan != _scan || _closing) return;
                    var card = new Card();
                    string jpg = Path.Combine(Path.GetTempPath(), "ContentMaker_thumb_" + Guid.NewGuid().ToString("N") + ".jpg");
                    try
                    {
                        MediaInfo info = ff.Probe(f);
                        if (info.HasVideo && info.Duration > 0) card.Info = info;
                        ff.Run(new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error", "-ss", FilterBuilder.F(info.Duration * 0.3), "-i", f,
                                                  "-frames:v", "1", "-vf", "scale=240:-2", "-update", "1", jpg }, null);
                        if (File.Exists(jpg))
                            using (var ms = new MemoryStream(File.ReadAllBytes(jpg)))
                            using (Image loaded = Image.FromStream(ms)) card.Thumb = new Bitmap(loaded);
                    }
                    catch (Exception) { }
                    finally { try { File.Delete(jpg); } catch (Exception) { } }
                    string file = f;
                    Ui(delegate
                    {
                        _cards[file] = card;
                        foreach (RowItem r in _videos.Items) if (Equals(r.Tag, file)) Describe(r);
                        _videos.Invalidate();
                        UpdateHints();
                    });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void ShowTitle()
        {
            bool was = _syncing;
            _syncing = true;
            _title.Text = _selectedVideo == null ? "" : Titles.Get(_selectedVideo) ?? "";
            _title.Enabled = _selectedVideo != null;
            _syncing = was;
        }

        void SaveTitle()
        {
            if (_syncing || _selectedVideo == null) return;
            try
            {
                Titles.Set(_selectedVideo, _title.Text);
                if (_videos.Selected != null) { Describe(_videos.Selected); _videos.Invalidate(); }
                SchedulePreview();
            }
            catch (Exception ex) { Append("Не удалось сохранить подпись: " + ex.Message); }
        }

        /// <summary>Шаги на главной и схема разрезов.</summary>
        void UpdateHints()
        {
            int n = _videos.Items.Count;
            _steps.Done[0] = n > 0;
            _steps.Subs[0] = n > 0 ? "в очереди: " + n : "выбери папку";
            _steps.Done[1] = _s.OutputDir.Length > 0 || n > 0;
            _steps.Subs[1] = _s.OutputDir.Length > 0 ? Path.GetFileName(_s.OutputDir.TrimEnd('\\', '/')) : n > 0 ? "создам рядом с видео" : "выбери папку";
            _steps.Done[2] = true;
            _steps.Subs[2] = _s.Mode == "split" ? "Как в ленте" : _s.Mode == "facecam" ? "Стрим" : "Классика";
            _steps.Invalidate();

            Card c = null;
            if (_selectedVideo != null) _cards.TryGetValue(_selectedVideo, out c);
            _cutBar.Parts = new List<Segment>();
            _cutBar.Duration = c != null && c.Info != null ? c.Info.Duration : 0;
            if (_cutBar.Duration <= 0) _cutBar.Note = "Выбери видео на главной - здесь появится схема разрезов";
            else if (_s.CutMode == "best") _cutBar.Note = "До " + _s.BestCount + " лучших моментов: места найдутся по звуку при старте";
            else
            {
                Settings copy = _s.Clone();
                copy.Sanitize();
                _cutBar.Parts = Planner.Plan(_cutBar.Duration, copy, null);
                double sum = 0;
                foreach (Segment s in _cutBar.Parts) sum += s.Length;
                _cutBar.Note = _cutBar.Parts.Count == 0 ? "После пропуска начала и конца ничего не осталось" :
                    "Получится роликов: " + _cutBar.Parts.Count + ", в среднем по " + (int)Math.Round(sum / _cutBar.Parts.Count / copy.Speed) + " с";
            }
            _cutBar.Invalidate();
        }

        // ---------- автонастройка ----------

        void AutoSetup()
        {
            if (_tuning || _engine != null) return;
            if (_selectedVideo == null || !File.Exists(_selectedVideo)) { Fail("Сначала выбери папку с видео на главной."); return; }
            FFmpeg ff;
            try { ff = MakeFFmpeg(); }
            catch (Exception ex) { Fail(ex.Message); return; }
            string file = _selectedVideo;
            _tuning = true;
            ShowPage(4);
            _tuneNote.Text = "Анализирую видео...";
            var th = new Thread(delegate()
            {
                AutoTune tune = null;
                string error = null;
                try { tune = AutoTune.Analyze(ff, file); }
                catch (Exception ex) { error = ex.Message; }
                Ui(delegate
                {
                    _tuning = false;
                    if (error != null) { _tuneNote.Text = error; return; }
                    if (_engine != null) { _tuneNote.Text = "Рендер уже идёт, настройки не менял."; return; }
                    tune.ApplyTo(_s);
                    _tuneNote.Text = "Настроено под \"" + Path.GetFileNameWithoutExtension(file) + "\":\n- " + string.Join("\n- ", tune.Notes.ToArray());
                    _tuneNote.Height = Theme.Px(6 + 18 * (tune.Notes.Count + 1));
                    SyncAll();
                    UpdateHints();
                    SchedulePreview();
                });
            });
            th.IsBackground = true;
            th.Start();
        }

        // ---------- отложенный старт ----------

        void InitDelay()
        {
            _delay.Interval = 1000;
            _delay.Tick += delegate
            {
                TimeSpan left = _startAt - DateTime.Now;
                if (left > TimeSpan.Zero) { _status.Text = "Начну в " + _startAt.ToString("HH:mm") + ", осталось " + (int)left.TotalHours + left.ToString(@"\:mm\:ss"); return; }
                EndDelay();
                StartNow();
            };
        }

        void StartWork()
        {
            if (_engine != null || _delay.Enabled) return;
            if (!_s.DelayStart) { StartNow(); return; }
            if (!Directory.Exists(_s.InputDir)) { Fail("Сначала выбери папку с видео на главной."); return; }
            _startAt = DateTime.Today.AddHours(_s.StartHour);
            if (_startAt <= DateTime.Now) _startAt = _startAt.AddDays(1);
            _start.Enabled = false;
            _stop.Enabled = true;
            _status.Text = "Начну в " + _startAt.ToString("HH:mm");
            KeepAwake(true);
            _delay.Start();
        }

        void EndDelay()
        {
            _delay.Stop();
            KeepAwake(false);
            _start.Enabled = true;
            _stop.Enabled = false;
        }

        // ---------- план публикаций ----------

        void RefreshPosts()
        {
            List<Post> posts;
            try { posts = Directory.Exists(_s.OutputDir) ? Schedule.Load(_s.OutputDir) : new List<Post>(); }
            catch (Exception ex) { Append("План публикаций: " + ex.Message); return; }
            string selected = _posts.Selected != null ? (string)_posts.Selected.Tag : null;
            var rows = new List<RowItem>();
            var todo = new List<KeyValuePair<string, RowItem>>();
            int waiting = 0;
            foreach (Post p in posts)
            {
                if (!p.Done) waiting++;
                string jpg = Library.Sibling(Path.Combine(_s.OutputDir, p.File), ".jpg");
                Image cover;
                _covers.TryGetValue(CoverKey(jpg), out cover);
                var row = new RowItem
                {
                    Tag = p.File, Title = Path.GetFileNameWithoutExtension(p.File), Good = p.Done, Badge = p.Done ? "опубликовано" : "ждёт",
                    Sub = p.When.ToString("dd.MM.yyyy") + "  в  " + p.When.ToString("HH:mm"), Thumb = cover
                };
                rows.Add(row);
                if (cover == null && File.Exists(jpg)) todo.Add(new KeyValuePair<string, RowItem>(jpg, row));
            }
            // Сначала то, что ещё предстоит выложить.
            var order = rows.FindAll(delegate(RowItem r) { return !r.Good; });
            order.AddRange(rows.FindAll(delegate(RowItem r) { return r.Good; }));
            _posts.SetItems(order, selected);
            _planNote.Text = posts.Count == 0 ? "План появится сам, когда будут готовы первые ролики." : "Ждут публикации: " + waiting + ", уже выложено: " + (posts.Count - waiting);
            foreach (Page p in _pages) if (p.Visible) p.Relayout();
            LoadCovers(todo);
        }

        static string CoverKey(string jpg) { return jpg + "|" + File.GetLastWriteTimeUtc(jpg).Ticks; }

        void LoadCovers(List<KeyValuePair<string, RowItem>> todo)
        {
            int scan = ++_coverScan;
            if (todo.Count == 0) return;
            var th = new Thread(delegate()
            {
                foreach (KeyValuePair<string, RowItem> pair in todo)
                {
                    if (scan != _coverScan || _closing) return;
                    string key = CoverKey(pair.Key);
                    Image image = Small(pair.Key);
                    if (image == null) continue;
                    RowItem row = pair.Value;
                    Ui(delegate { _covers[key] = image; row.Thumb = image; _posts.Invalidate(); });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        static Image Small(string jpg)
        {
            try
            {
                if (!File.Exists(jpg)) return null;
                using (var ms = new MemoryStream(File.ReadAllBytes(jpg)))
                using (Image full = Image.FromStream(ms)) return new Bitmap(full, 120, Math.Max(1, 120 * full.Height / full.Width));
            }
            catch (Exception) { return null; }
        }

        string SelectedPost()
        {
            if (_posts.Selected == null) { _planNote.Text = "В плане пока нет роликов."; return null; }
            string f = Path.Combine(_s.OutputDir, (string)_posts.Selected.Tag);
            if (File.Exists(f)) return f;
            _planNote.Text = "Файл не найден: " + _posts.Selected.Tag;
            return null;
        }

        void CopyPost()
        {
            string f = SelectedPost();
            if (f == null) return;
            try { Clipboard.SetText(Library.Description(f)); _planNote.Text = "Описание скопировано - вставь его при публикации."; }
            catch (Exception ex) { Fail("Не удалось скопировать: " + ex.Message); }
        }

        void ShowPost()
        {
            string f = SelectedPost();
            if (f == null) return;
            try
            {
                if (Path.DirectorySeparatorChar == '\\') Process.Start("explorer.exe", "/select,\"" + f + "\"");
                else Process.Start(Path.GetDirectoryName(f));
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void MarkPost()
        {
            if (_posts.Selected == null) return;
            var file = (string)_posts.Selected.Tag;
            try
            {
                List<Post> posts = Schedule.Load(_s.OutputDir);
                foreach (Post p in posts) if (p.File == file) p.Done = !p.Done;
                Schedule.Save(_s.OutputDir, posts);
            }
            catch (Exception ex) { Fail(ex.Message); }
            RefreshPosts();
        }

        void RebuildPlan()
        {
            if (!Directory.Exists(_s.OutputDir)) { Fail("Папка результата ещё не создана."); return; }
            try { _s.Sanitize(); Schedule.Update(_s, true, DateTime.Now); }
            catch (Exception ex) { Fail(ex.Message); }
            RefreshPosts();
        }
    }
}
