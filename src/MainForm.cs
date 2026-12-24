using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ContentMaker.Ui;

namespace ContentMaker
{
    public partial class MainForm : Form
    {
        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        readonly string _settingsPath;
        readonly string _appDir = AppDomain.CurrentDomain.BaseDirectory;
        Settings _s;
        bool _syncing;
        bool _closing;
        readonly List<Action> _sync = new List<Action>();
        readonly List<Page> _pages = new List<Page>();
        readonly List<NavButton> _nav = new List<NavButton>();

        // низ окна
        FlatButton _start, _stop, _open, _logButton;
        ProgressLine _bar;
        Label _status;
        TextBox _log;
        Panel _bottom;

        // предпросмотр
        PhoneView _phone;
        Segments _previewKind;
        Slider _previewAt;
        readonly System.Windows.Forms.Timer _previewTimer = new System.Windows.Forms.Timer();
        Engine _previewEngine;
        int _previewVersion;
        string _selectedVideo;

        Engine _engine;
        Thread _worker;

        public MainForm(string settingsPath)
        {
            _settingsPath = settingsPath;
            _s = Settings.Load(settingsPath);
            _s.Sanitize();
            using (Graphics g = CreateGraphics()) Theme.Scale = Math.Max(1f, g.DpiX / 96f);

            Text = "ContentMaker 3 - автонарезчик в TikTok / Shorts / Reels";
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Normal;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min(Theme.Px(1000), area.Width), Math.Min(Theme.Px(640), area.Height));
            ClientSize = new Size(Math.Min(Theme.Px(1280), area.Width - 20), Math.Min(Theme.Px(840), area.Height - 60));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            var center = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back };
            Panel preview = BuildPreview();
            Panel nav = BuildNav();
            _bottom = BuildBottom();
            Controls.Add(center);
            Controls.Add(preview);
            Controls.Add(nav);
            Controls.Add(_bottom);

            BuildHomePage();
            BuildStylePage();
            BuildCutPage();
            BuildBannerPage();
            BuildAutoPage();
            BuildPlanPage();
            BuildExportPage();
            InitDelay();
            foreach (Page p in _pages) { p.Visible = false; center.Controls.Add(p); }

            _previewTimer.Interval = 650;
            _previewTimer.Tick += delegate { _previewTimer.Stop(); RunPreview(); };

            EnableDrop(this);
            SyncAll();
            ShowPage(0);

            Shown += delegate
            {
                ActiveControl = _start;
                RefreshVideos();
                RefreshPosts();
                SchedulePreview();
                if (_s.AutoRun && Directory.Exists(_s.InputDir)) StartWork();
            };
            FormClosing += delegate
            {
                _closing = true;
                TrySave();
                _delay.Stop();
                _previewTimer.Stop();
                if (_previewEngine != null) _previewEngine.Cancel();
                if (_engine != null) _engine.Cancel();
                PostWorker post = _post;
                if (post != null) post.Cancel();
                if (_worker != null) _worker.Join(5000);
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); }   // тёмный заголовок окна
            catch (Exception) { }
        }

        // =====================================================================
        //  Каркас окна
        // =====================================================================

        Panel BuildNav()
        {
            var nav = new Panel { Dock = DockStyle.Left, Width = Theme.Px(228), BackColor = Theme.Panel };
            nav.Controls.Add(new Logo { Bounds = new Rectangle(Theme.Px(20), Theme.Px(18), Theme.Px(200), Theme.Px(48)) });
            string[] names = { "Главная", "Стиль", "Нарезка", "Баннер", "Автоматизация", "Публикации", "Экспорт" };
            string[] subs = { "видео и очередь", "как выглядит ролик", "как делить видео", "вставки и оверлей", "пусть работает само", "что и когда выложить", "качество и пресеты" };
            string[] icons = { "home", "style", "cut", "banner", "auto", "plan", "export" };
            for (int i = 0; i < names.Length; i++)
            {
                var b = new NavButton { Icon = icons[i], Text = names[i], Sub = subs[i] };
                b.SetBounds(0, Theme.Px(84) + i * Theme.Px(57), Theme.Px(228), Theme.Px(54));
                int index = i;
                b.Click += delegate { ShowPage(index); };
                _nav.Add(b);
                nav.Controls.Add(b);
            }
            return nav;
        }

        Panel BuildPreview()
        {
            var panel = new Panel { Dock = DockStyle.Right, Width = Theme.Px(340), BackColor = Theme.Panel };
            var title = new Label { Text = "Предпросмотр", Font = Theme.Section, ForeColor = Theme.Text, AutoSize = false };
            _phone = new PhoneView();
            _previewKind = new Segments(null, new[] { "Обычный кадр", "С баннером" });
            _previewAt = new Slider("Момент видео", 0, 99, 1, delegate(double v) { return v + "%"; }, null);
            _previewAt.Value = 30;
            _previewKind.IndexChanged += delegate { SchedulePreview(); };
            _previewAt.ValueChanged += delegate { SchedulePreview(); };
            var zones = new Toggle("Показать кнопки TikTok", null);
            zones.CheckedChanged += delegate { _phone.SafeZones = zones.Checked; _phone.Invalidate(); };
            panel.Controls.AddRange(new Control[] { title, _phone, _previewKind, _previewAt, zones });
            panel.Resize += delegate
            {
                int pad = Theme.Px(18), w = panel.Width - pad * 2;
                title.SetBounds(pad, Theme.Px(16), w, Theme.Px(26));
                int controls = _previewKind.Height + _previewAt.Height + zones.Height + Theme.Px(34);
                _phone.SetBounds(pad, Theme.Px(50), w, Math.Max(Theme.Px(100), panel.Height - Theme.Px(50) - controls));
                _previewKind.SetBounds(pad, _phone.Bottom + Theme.Px(8), w, _previewKind.Height);
                _previewAt.SetBounds(pad, _previewKind.Bottom + Theme.Px(8), w, _previewAt.Height);
                zones.SetBounds(pad, _previewAt.Bottom + Theme.Px(2), w, zones.Height);
            };
            return panel;
        }

        Panel BuildBottom()
        {
            var panel = new Panel { Dock = DockStyle.Bottom, Height = Theme.Px(92), BackColor = Theme.Panel };
            _start = new FlatButton("СТАРТ", 192) { Primary = true };
            _start.Height = Theme.Px(52);
            _stop = new FlatButton("Стоп", 90) { Enabled = false };
            _open = new FlatButton("Открыть результат", 160);
            _logButton = new FlatButton("Журнал", 90);
            _bar = new ProgressLine();
            _status = new Label { ForeColor = Theme.Muted, AutoEllipsis = true, AutoSize = false, Text = "Готов к работе" };
            _log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Visible = false,
                                 BackColor = Theme.Back, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            _start.Click += delegate { StartWork(); };
            _stop.Click += delegate { StopWork(); };
            _open.Click += delegate { OpenFolder(_s.OutputDir); };
            _logButton.Click += delegate { ShowLog(!_log.Visible); };
            panel.Controls.AddRange(new Control[] { _start, _stop, _open, _logButton, _bar, _status, _log });
            panel.Resize += delegate
            {
                int pad = Theme.Px(18), w = panel.Width;
                _start.SetBounds(pad, Theme.Px(20), _start.Width, _start.Height);
                _stop.SetBounds(_start.Right + Theme.Px(10), Theme.Px(29), _stop.Width, _stop.Height);
                _logButton.SetBounds(w - pad - _logButton.Width, Theme.Px(29), _logButton.Width, _logButton.Height);
                _open.SetBounds(_logButton.Left - Theme.Px(10) - _open.Width, Theme.Px(29), _open.Width, _open.Height);
                int x = _stop.Right + Theme.Px(18), bw = Math.Max(Theme.Px(60), _open.Left - Theme.Px(18) - x);
                _bar.SetBounds(x, Theme.Px(33), bw, _bar.Height);
                _status.SetBounds(x, Theme.Px(52), bw, Theme.Px(22));
                _log.SetBounds(pad, Theme.Px(92), w - pad * 2, Math.Max(0, panel.Height - Theme.Px(102)));
            };
            return panel;
        }

        void ShowLog(bool show)
        {
            _log.Visible = show;
            _bottom.Height = Theme.Px(show ? 260 : 92);
        }

        void ShowPage(int index)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].Visible = i == index;
                _nav[i].Active = i == index;
                _nav[i].Invalidate();
            }
            _pages[index].Relayout();
            if (index == 5) RefreshPosts();
        }

        // =====================================================================
        //  Конструктор строк настроек
        // =====================================================================

        /// <summary>Колесо мыши листает страницу под курсором, даже если выбран другой элемент.</summary>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            foreach (Page p in _pages)
                if (p.Visible && p.ClientRectangle.Contains(p.PointToClient(Cursor.Position))) p.Wheel(e.Delta);
            base.OnMouseWheel(e);
        }

        Page NewPage(string title, string about)
        {
            var p = new Page();
            _pages.Add(p);
            p.Add(Caption(title, Theme.Title, Theme.Text, 36));
            p.Add(Caption(about, Theme.Normal, Theme.Muted, 22));
            return p;
        }

        static Label Caption(string text, Font font, Color color, int height)
        {
            return new Label { Text = text, Font = font, ForeColor = color, AutoSize = false, Height = Theme.Px(height), AutoEllipsis = true };
        }

        void Section(Page p, string text)
        {
            p.AddHead(Caption(text, Theme.Section, Theme.Text, 26));
        }

        void Note(Page p, string text, int lines)
        {
            p.Add(Caption(text, Theme.Small, Theme.Muted, 4 + 17 * lines)).AutoEllipsis = false;
        }

        static FieldInfo Field(string name) { return typeof(Settings).GetField(name); }

        /// <summary>Настройка изменилась пользователем.</summary>
        void Changed(bool relayout)
        {
            if (_syncing) return;
            if (relayout) foreach (Page p in _pages) if (p.Visible) p.Relayout();
            UpdateHints();
            SchedulePreview();
        }

        void SyncAll()
        {
            _syncing = true;
            foreach (Action a in _sync) a();
            _syncing = false;
            foreach (Page p in _pages) p.Relayout();
        }

        Toggle Switch(Page p, string text, string field, string hint)
        {
            var c = p.Add(new Toggle(text, hint));
            FieldInfo f = Field(field);
            _sync.Add(delegate { c.Checked = (bool)f.GetValue(_s); });
            c.CheckedChanged += delegate { if (_syncing) return; f.SetValue(_s, c.Checked); Changed(true); };
            return c;
        }

        Slider Range(Page p, string text, string field, double min, double max, double step, Func<double, string> format, string hint)
        {
            var c = p.Add(new Slider(text, min, max, step, format, hint));
            FieldInfo f = Field(field);
            _sync.Add(delegate { c.Value = Convert.ToDouble(f.GetValue(_s)); });
            c.ValueChanged += delegate { if (_syncing) return; f.SetValue(_s, Convert.ChangeType(c.Value, f.FieldType)); Changed(false); };
            return c;
        }

        Segments Pick(Page p, string text, string field, string[] labels, string[] values)
        {
            var c = p.Add(new Segments(text, labels));
            FieldInfo f = Field(field);
            _sync.Add(delegate { c.Index = Math.Max(0, Array.IndexOf(values, Convert.ToString(f.GetValue(_s)))); });
            c.IndexChanged += delegate { if (_syncing) return; f.SetValue(_s, Convert.ChangeType(values[c.Index], f.FieldType)); Changed(true); };
            return c;
        }

        static Panel Line(string title, Control input, params Control[] buttons)
        {
            var panel = new Panel { Height = Theme.Px(title.Length > 0 ? 60 : 38) };
            var label = Caption(title, Theme.Normal, Theme.Text, 20);
            panel.Controls.Add(label);
            panel.Controls.Add(input);
            panel.Controls.AddRange(buttons);
            var edit = input as TextBox;
            Rectangle field = Rectangle.Empty;
            // Стандартная рамка поля грубая - рисуем свою, закруглённую.
            panel.Paint += delegate(object o, PaintEventArgs e)
            {
                if (edit == null) return;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var r = new RectangleF(field.X + 0.5f, field.Y + 0.5f, field.Width - 1.5f, field.Height - 1.5f);
                Theme.Fill(e.Graphics, Theme.Card, r, Theme.Px(9));
                Theme.Outline(e.Graphics, edit.Focused ? Theme.Accent : Theme.Border, r, Theme.Px(9), 1);
            };
            input.GotFocus += delegate { panel.Invalidate(); };
            input.LostFocus += delegate { panel.Invalidate(); };
            int top = Theme.Px(title.Length > 0 ? 22 : 0);
            panel.Resize += delegate
            {
                label.SetBounds(0, 0, panel.Width, Theme.Px(20));
                int right = panel.Width;
                for (int i = buttons.Length - 1; i >= 0; i--)
                {
                    buttons[i].SetBounds(right - buttons[i].Width, top, buttons[i].Width, Theme.Px(34));
                    right -= buttons[i].Width + Theme.Px(8);
                }
                bool tall = edit != null && edit.Multiline;
                int inside = Theme.Px(11);
                field = new Rectangle(0, top, right, tall ? panel.Height - top : Theme.Px(34));
                if (tall) input.SetBounds(inside, top + Theme.Px(7), right - inside * 2, field.Height - Theme.Px(14));
                else if (edit != null) input.SetBounds(inside, top + (field.Height - input.PreferredSize.Height) / 2, right - inside * 2, input.PreferredSize.Height);
                else input.SetBounds(0, top + Math.Max(0, (Theme.Px(32) - input.PreferredSize.Height) / 2), right, input.PreferredSize.Height);
                panel.Invalidate();
            };
            return panel;
        }

        static TextBox Box()
        {
            return new TextBox { BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = Theme.Normal };
        }

        TextBox Input(Page p, string title, string field, int lines)
        {
            TextBox box = Box();
            if (lines > 1) { box.Multiline = true; box.AcceptsReturn = true; }
            Panel line = Line(title, box);
            if (lines > 1) line.Height = Theme.Px(40 + 20 * lines);
            p.Add(line);
            FieldInfo f = Field(field);
            _sync.Add(delegate { box.Text = ((string)f.GetValue(_s)).Replace("\n", Environment.NewLine); });
            box.TextChanged += delegate { if (_syncing) return; f.SetValue(_s, box.Text.Replace("\r", "")); Changed(false); };
            return box;
        }

        TextBox PathInput(Page p, string title, string field, bool file, bool folder, Action after)
        {
            TextBox box = Box();
            var buttons = new List<Control>();
            if (file)
            {
                var b = new FlatButton("Файл...", 80);
                b.Click += delegate
                {
                    using (var d = new OpenFileDialog { Filter = "Видео и картинки|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.m4v;*.gif;*.png;*.jpg;*.jpeg;*.webp;*.bmp|Все файлы|*.*" })
                        if (d.ShowDialog(this) == DialogResult.OK) { box.Text = d.FileName; if (after != null) after(); }
                };
                buttons.Add(b);
            }
            if (folder)
            {
                var b = new FlatButton("Папка...", 90);
                b.Click += delegate
                {
                    using (var d = new FolderBrowserDialog())
                    {
                        if (Directory.Exists(box.Text)) d.SelectedPath = box.Text;
                        if (d.ShowDialog(this) == DialogResult.OK) { box.Text = d.SelectedPath; if (after != null) after(); }
                    }
                };
                buttons.Add(b);
            }
            p.Add(Line(title, box, buttons.ToArray()));
            FieldInfo f = Field(field);
            _sync.Add(delegate { box.Text = (string)f.GetValue(_s); });
            box.TextChanged += delegate { if (_syncing) return; f.SetValue(_s, box.Text.Trim().Trim('"')); Changed(false); };
            if (after != null) box.Leave += delegate { after(); };
            return box;
        }

        void ColorPick(Page p, string title, string field)
        {
            string[] presets = { "FFFFFF", "FFE600", "FF2D55", "00E5FF", "39FF14", "FF8A00" };
            var panel = new Panel { Height = Theme.Px(56) };
            panel.Controls.Add(Caption(title, Theme.Normal, Theme.Text, 20));
            panel.Controls[0].Width = Theme.Px(400);
            FieldInfo f = Field(field);
            var swatches = new List<Panel>();
            Action mark = delegate { foreach (Panel s in swatches) s.Invalidate(); };
            int x = 0;
            foreach (string hex in presets)
            {
                var s = new Panel { Bounds = new Rectangle(x, Theme.Px(24), Theme.Px(28), Theme.Px(28)), Cursor = Cursors.Hand };
                Color color = Color.FromArgb(unchecked((int)0xFF000000) | Convert.ToInt32(hex, 16));
                string value = hex;
                s.Paint += delegate(object o, PaintEventArgs e)
                {
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    var r = new RectangleF(3, 3, s.Width - 7, s.Height - 7);
                    using (var b = new SolidBrush(color)) e.Graphics.FillEllipse(b, r);
                    if (string.Equals((string)f.GetValue(_s), value, StringComparison.OrdinalIgnoreCase))
                        using (var pen = new Pen(Theme.Text, 2)) e.Graphics.DrawEllipse(pen, 1, 1, s.Width - 3, s.Height - 3);
                };
                s.Click += delegate { f.SetValue(_s, value); mark(); Changed(false); };
                swatches.Add(s);
                panel.Controls.Add(s);
                x += Theme.Px(36);
            }
            var other = new FlatButton("Другой...", 90);
            other.SetBounds(x + Theme.Px(6), Theme.Px(22), other.Width, Theme.Px(32));
            other.Click += delegate
            {
                using (var d = new ColorDialog { FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        f.SetValue(_s, d.Color.R.ToString("X2") + d.Color.G.ToString("X2") + d.Color.B.ToString("X2"));
                        mark(); Changed(false);
                    }
            };
            panel.Controls.Add(other);
            _sync.Add(mark);
            p.Add(panel);
        }

        static Panel Buttons(params FlatButton[] buttons)
        {
            var panel = new Panel { Height = Theme.Px(38) };
            int x = 0;
            foreach (FlatButton b in buttons)
            {
                b.Location = new Point(x, Theme.Px(2));
                x += b.Width + Theme.Px(10);
                panel.Controls.Add(b);
            }
            return panel;
        }

        static string Sec(double v) { return v + " с"; }
        static string Pct(double v) { return v + "%"; }

        // =====================================================================
        //  Действия
        // =====================================================================

        void EnableDrop(Control c)
        {
            if (c is TextBox) return;
            c.AllowDrop = true;
            c.DragEnter += delegate(object o, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            c.DragDrop += delegate(object o, DragEventArgs e)
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0 || _engine != null) return;
                string dir = Directory.Exists(files[0]) ? files[0] : Path.GetDirectoryName(files[0]);
                _s.InputDir = dir;
                if (_s.OutputDir.Length == 0) _s.OutputDir = Path.Combine(dir, "Готовые ролики");
                _selectedVideo = File.Exists(files[0]) ? files[0] : null;
                SyncAll();
                RefreshVideos();
                SchedulePreview();
            };
            foreach (Control child in c.Controls) EnableDrop(child);
        }

        void TrySave()
        {
            try { _s.Sanitize(); _s.Save(_settingsPath); }
            catch (Exception ex) { Append("Не удалось сохранить настройки: " + ex.Message); }
        }

        void SavePreset()
        {
            string dir = Path.Combine(_appDir, "presets");
            Directory.CreateDirectory(dir);
            using (var d = new SaveFileDialog { InitialDirectory = dir, Filter = "Пресет|*.ini", FileName = "мой пресет.ini" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { _s.Sanitize(); _s.Save(d.FileName); _status.Text = "Пресет сохранён"; }
                catch (Exception ex) { Fail(ex.Message); }
            }
        }

        void LoadPreset()
        {
            string dir = Path.Combine(_appDir, "presets");
            Directory.CreateDirectory(dir);
            using (var d = new OpenFileDialog { InitialDirectory = dir, Filter = "Пресет|*.ini" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    _s = Settings.Load(d.FileName);
                    _s.Sanitize();
                    SyncAll();
                    RefreshVideos();
                    RefreshPosts();
                    SchedulePreview();
                    _status.Text = "Пресет загружен";
                }
                catch (Exception ex) { Fail(ex.Message); }
            }
        }

        FFmpeg MakeFFmpeg()
        {
            string path = FFmpeg.Find(_appDir);
            if (path == null) throw new Exception("Не найден ffmpeg.exe. Положи его в одну папку с программой (или запусти get-ffmpeg.bat).");
            return new FFmpeg(path);
        }

        void Ui(Action a)
        {
            if (_closing || IsDisposed) return;
            try { BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        void Append(string line)
        {
            string text = DateTime.Now.ToString("HH:mm:ss") + "  " + line.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";
            if (_log.TextLength > 60000) _log.Text = _log.Text.Substring(_log.TextLength - 20000);
            _log.AppendText(text);
        }

        // ---------- предпросмотр ----------

        void SchedulePreview()
        {
            _previewTimer.Stop();
            _previewTimer.Start();
        }

        void RunPreview()
        {
            if (_closing || _engine != null) return;
            if (_previewEngine != null) _previewEngine.Cancel();
            _previewEngine = null;
            int version = ++_previewVersion;
            if (!Directory.Exists(_s.InputDir)) { _phone.Busy = false; _phone.SetImage(null); return; }
            Engine engine;
            try
            {
                FFmpeg ff = MakeFFmpeg();
                Settings copy = _s.Clone();
                copy.LowPriority = false;
                engine = new Engine(copy, ff);
            }
            catch (Exception ex) { _phone.Message = ex.Message; _phone.SetImage(null); return; }
            _previewEngine = engine;
            string video = _selectedVideo;
            double at = _previewAt.Value / 100.0;
            bool banner = _previewKind.Index == 1 && _s.BannerEnabled;
            _phone.Busy = true;
            _phone.Invalidate();
            var thread = new Thread(delegate()
            {
                Image image = null;
                string error = null;
                try
                {
                    string file = engine.Preview(Path.Combine(Path.GetTempPath(), "ContentMaker_preview"), video, at, banner);
                    using (var ms = new MemoryStream(File.ReadAllBytes(file)))
                    using (Image loaded = Image.FromStream(ms)) image = new Bitmap(loaded);
                    File.Delete(file);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { error = ex.Message; }
                Ui(delegate
                {
                    if (version != _previewVersion) { if (image != null) image.Dispose(); return; }
                    _phone.Busy = false;
                    if (error != null) { _phone.Message = error.Split('\n')[0]; Append(error); }
                    _phone.SetImage(image);
                });
            });
            thread.IsBackground = true;
            thread.Start();
        }

        // ---------- рендер ----------

        void StartNow()
        {
            if (_s.OutputDir.Length == 0 && Directory.Exists(_s.InputDir))
            {
                _s.OutputDir = Path.Combine(_s.InputDir, "Готовые ролики");
                SyncAll();
            }
            bool shutdown = _s.ShutdownWhenDone && !_s.WatchFolder;
            Job(delegate(Engine engine)
            {
                var watch = Stopwatch.StartNew();
                using (var post = new PostWorker(_s, MakeFFmpeg(), engine.Log))
                {
                    post.Changed = delegate { Ui(delegate { RefreshPosts(); if (!_title.Focused) RefreshVideos(); }); };
                    _post = post;
                    try
                    {
                        post.Start();
                        engine.Run();
                        engine.Progress(1, "Делаю обложки и план публикаций...");
                        post.Finish();
                    }
                    finally { _post = null; }
                }
                return "Завершено за " + watch.Elapsed.ToString(@"hh\:mm\:ss") + ". Готово: " + engine.Done + ", пропущено: " + engine.Skipped + ", ошибок: " + engine.Failed;
            }, delegate(Engine engine)
            {
                if (engine.Failed > 0) ShowLog(true);
                if (!shutdown || engine.Done == 0) return;
                try
                {
                    Process.Start(new ProcessStartInfo("shutdown", "/s /t 120") { CreateNoWindow = true, UseShellExecute = false });
                    Append("Компьютер выключится через 2 минуты. Отменить: Win+R, затем shutdown /a");
                    ShowLog(true);
                }
                catch (Exception ex) { Append("Не удалось выключить компьютер: " + ex.Message); }
            });
        }

        void GenerateClips()
        {
            var styles = new List<string>();
            if (_s.GeneratorStyle == "random") styles.AddRange(Generator.Styles);
            else styles.Add(_s.GeneratorStyle);
            Job(delegate(Engine engine)
            {
                engine.Generate(styles, 60);
                return "Создано роликов: " + styles.Count;
            }, delegate { SchedulePreview(); });
        }

        void Job(Func<Engine, string> work, Action<Engine> after)
        {
            if (_engine != null) return;
            _s.Sanitize();
            TrySave();
            Engine engine;
            try { engine = new Engine(_s, MakeFFmpeg()); }
            catch (Exception ex) { Fail(ex.Message); return; }
            _previewTimer.Stop();
            if (_previewEngine != null) _previewEngine.Cancel();
            _previewVersion++;
            _phone.Busy = false;
            _phone.Invalidate();
            _engine = engine;
            engine.Log = delegate(string m) { Program.FileLog(m); Ui(delegate { Append(m); }); };
            int lastTick = 0;
            engine.Progress = delegate(double p, string text)
            {
                int now = Environment.TickCount;
                if (p > 0 && p < 1 && Math.Abs(now - lastTick) < 200) return;
                lastTick = now;
                Ui(delegate
                {
                    _bar.Value = p;
                    _status.Text = (int)(p * 100) + "%  " + text;
                });
            };
            Busy(true);
            _bar.Value = 0;
            _status.Text = "Запускаю...";
            _worker = new Thread(delegate()
            {
                string end;
                bool finished = false;
                KeepAwake(true);
                try { end = work(engine); finished = true; }
                catch (OperationCanceledException) { end = "Остановлено."; }
                catch (Exception ex) { end = "Ошибка: " + ex.Message; }
                finally { KeepAwake(false); }
                engine.Log(end);
                Ui(delegate
                {
                    Busy(false);
                    _status.Text = end;
                    _engine = null;
                    if (end.StartsWith("Ошибка")) Fail(end);
                    RefreshVideos();
                    if (finished && after != null) after(engine);
                });
            });
            _worker.IsBackground = true;
            _worker.Start();
        }

        void Busy(bool busy)
        {
            _start.Enabled = !busy;
            _stop.Enabled = busy;
            foreach (Page p in _pages) Lock(p, !busy);
            if (!busy) ShowTitle();
        }

        /// <summary>Блокирует только кнопки и поля: выключенные надписи на тёмном фоне выглядят грязно.</summary>
        static void Lock(Control parent, bool enabled)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Label || c is RowList || c is ThinBar || c is StepTiles || c is CutBar) continue;
                if (c is Panel) Lock(c, enabled);
                else c.Enabled = enabled;
            }
        }

        void StopWork()
        {
            if (_delay.Enabled) { EndDelay(); _status.Text = "Отложенный старт отменён"; return; }
            _stop.Enabled = false;
            _status.Text = "Останавливаю...";
            if (_engine != null) _engine.Cancel();
            PostWorker post = _post;
            if (post != null) post.Cancel();
        }

        static void KeepAwake(bool on)
        {
            // ES_CONTINUOUS | ES_SYSTEM_REQUIRED - действует для текущего потока.
            try { SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); }
            catch (Exception) { }
        }

        /// <summary>Выделение мышкой: cam = вебка, иначе область видео.</summary>
        void PickRegion(bool cam)
        {
            if (_selectedVideo == null || !File.Exists(_selectedVideo)) { Fail("Сначала выбери папку с видео на главной."); return; }
            string png = Path.Combine(Path.GetTempPath(), "ContentMaker_frame_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
            try
            {
                Cursor = Cursors.WaitCursor;
                FFmpeg ff = MakeFFmpeg();
                MediaInfo info = ff.Probe(_selectedVideo);
                ff.Run(new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error", "-ss", FilterBuilder.F(info.Duration * _previewAt.Value / 100.0),
                    "-i", _selectedVideo, "-frames:v", "1", "-vf", "scale=" + (info.Width - info.Width % 2) + ":" + (info.Height - info.Height % 2) + ",setsar=1",
                    "-update", "1", png }, null);
                Image frame;
                using (var ms = new MemoryStream(File.ReadAllBytes(png)))
                using (Image loaded = Image.FromStream(ms)) frame = new Bitmap(loaded);
                Cursor = Cursors.Default;
                var camRect = new RectangleF((float)_s.CamX, (float)_s.CamY, (float)_s.CamW, (float)_s.CamH);
                var gameRect = new RectangleF((float)_s.GameX, (float)_s.GameY, (float)_s.GameW, (float)_s.GameH);
                using (frame)
                using (var dialog = new RegionPicker(frame, cam ? camRect : gameRect, cam ? "Обведи вебку мышкой" : "Обведи область видео мышкой"))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    RectangleF r = dialog.Region_;
                    double x = Math.Round(r.X, 2), y = Math.Round(r.Y, 2), w = Math.Round(r.Width, 2), h = Math.Round(r.Height, 2);
                    if (cam) { _s.CamX = x; _s.CamY = y; _s.CamW = w; _s.CamH = h; }
                    else { _s.GameX = x; _s.GameY = y; _s.GameW = w; _s.GameH = h; }
                    _s.Sanitize();
                    Changed(false);
                }
            }
            catch (Exception ex) { Fail("Не удалось взять кадр: " + ex.Message); }
            finally
            {
                Cursor = Cursors.Default;
                try { File.Delete(png); }
                catch (Exception) { }
            }
        }

        void OpenFolder(string dir)
        {
            if (!Directory.Exists(dir)) { Fail("Папка ещё не создана."); return; }
            try { Process.Start(dir); }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void Fail(string message)
        {
            _status.Text = "Ошибка";
            Append(message);
            Program.FileLog(message);
            MessageBox.Show(this, message, "ContentMaker", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
