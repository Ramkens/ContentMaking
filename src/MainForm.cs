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
    public class MainForm : Form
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

        // список видео
        DataGridView _grid;
        Label _gridNote;

        Engine _engine;
        Thread _worker;

        public MainForm(string settingsPath)
        {
            _settingsPath = settingsPath;
            _s = Settings.Load(settingsPath);
            _s.Sanitize();
            using (Graphics g = CreateGraphics()) Theme.Scale = Math.Max(1f, g.DpiX / 96f);

            Text = "ContentMaker 2 - автонарезчик в TikTok / Shorts / Reels";
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Normal;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min(Theme.Px(1000), area.Width), Math.Min(Theme.Px(640), area.Height));
            ClientSize = new Size(Math.Min(Theme.Px(1220), area.Width - 20), Math.Min(Theme.Px(820), area.Height - 60));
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

            BuildVideoPage();
            BuildStylePage();
            BuildCutPage();
            BuildBannerPage();
            BuildExportPage();
            foreach (Page p in _pages) { p.Visible = false; center.Controls.Add(p); }

            _previewTimer.Interval = 650;
            _previewTimer.Tick += delegate { _previewTimer.Stop(); RunPreview(); };

            EnableDrop(this);
            SyncAll();
            ShowPage(0);

            Shown += delegate { ActiveControl = _start; RefreshVideos(); SchedulePreview(); };
            FormClosing += delegate
            {
                _closing = true;
                if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
                TrySave();
                _previewTimer.Stop();
                if (_previewEngine != null) _previewEngine.Cancel();
                if (_engine != null) _engine.Cancel();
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
            var nav = new Panel { Dock = DockStyle.Left, Width = Theme.Px(210), BackColor = Theme.Panel };
            var logo = new Label { Text = "ContentMaker", Font = Theme.Title, ForeColor = Theme.Text, AutoSize = false,
                                   Bounds = new Rectangle(Theme.Px(14), Theme.Px(12), Theme.Px(190), Theme.Px(32)) };
            nav.Controls.Add(logo);
            string[] names = { "Видео", "Стиль", "Нарезка", "Баннер", "Экспорт" };
            string[] subs = { "откуда и куда", "как выглядит ролик", "как резать", "вставки и оверлей", "качество и пресеты" };
            for (int i = 0; i < names.Length; i++)
            {
                var b = new NavButton { Number = i + 1, Text = names[i], Sub = subs[i] };
                b.SetBounds(0, Theme.Px(56) + i * Theme.Px(58), Theme.Px(210), Theme.Px(54));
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
            panel.Controls.AddRange(new Control[] { title, _phone, _previewKind, _previewAt });
            panel.Resize += delegate
            {
                int pad = Theme.Px(14), w = panel.Width - pad * 2;
                title.SetBounds(pad, Theme.Px(12), w, Theme.Px(26));
                int controls = _previewKind.Height + _previewAt.Height + Theme.Px(22);
                _phone.SetBounds(pad, Theme.Px(44), w, Math.Max(Theme.Px(100), panel.Height - Theme.Px(44) - controls));
                _previewKind.SetBounds(pad, _phone.Bottom + Theme.Px(8), w, _previewKind.Height);
                _previewAt.SetBounds(pad, _previewKind.Bottom + Theme.Px(6), w, _previewAt.Height);
            };
            return panel;
        }

        Panel BuildBottom()
        {
            var panel = new Panel { Dock = DockStyle.Bottom, Height = Theme.Px(92), BackColor = Theme.Panel };
            _start = new FlatButton("СТАРТ", 190) { Primary = true };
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
                int pad = Theme.Px(14), w = panel.Width;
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
        }

        // =====================================================================
        //  Конструктор строк настроек
        // =====================================================================

        Page NewPage(string title, string about)
        {
            var p = new Page();
            _pages.Add(p);
            p.Add(Caption(title, Theme.Title, Theme.Text, 32));
            p.Add(Caption(about, Theme.Normal, Theme.Muted, 22));
            return p;
        }

        static Label Caption(string text, Font font, Color color, int height)
        {
            return new Label { Text = text, Font = font, ForeColor = color, AutoSize = false, Height = Theme.Px(height), AutoEllipsis = true };
        }

        void Section(Page p, string text)
        {
            Label l = Caption(text, Theme.Section, Theme.Text, 34);
            l.TextAlign = ContentAlignment.BottomLeft;
            p.Add(l);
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
            var panel = new Panel { Height = Theme.Px(title.Length > 0 ? 58 : 36) };
            var label = Caption(title, Theme.Normal, Theme.Text, 20);
            panel.Controls.Add(label);
            panel.Controls.Add(input);
            panel.Controls.AddRange(buttons);
            int top = Theme.Px(title.Length > 0 ? 22 : 0);
            panel.Resize += delegate
            {
                label.SetBounds(0, 0, panel.Width, Theme.Px(20));
                int right = panel.Width;
                for (int i = buttons.Length - 1; i >= 0; i--)
                {
                    buttons[i].SetBounds(right - buttons[i].Width, top, buttons[i].Width, Theme.Px(32));
                    right -= buttons[i].Width + Theme.Px(8);
                }
                if (input is TextBox && ((TextBox)input).Multiline) input.SetBounds(0, top, right, panel.Height - top);
                else input.SetBounds(0, top + Math.Max(0, (Theme.Px(32) - input.PreferredSize.Height) / 2), right, input.PreferredSize.Height);
            };
            return panel;
        }

        static TextBox Box()
        {
            return new TextBox { BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Normal };
        }

        TextBox Input(Page p, string title, string field, int lines)
        {
            TextBox box = Box();
            if (lines > 1) { box.Multiline = true; box.AcceptsReturn = true; }
            Panel line = Line(title, box);
            if (lines > 1) line.Height = Theme.Px(24 + 22 * lines);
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
        //  Страницы
        // =====================================================================

        void BuildVideoPage()
        {
            Page p = NewPage("Видео", "Выбери папки и жми СТАРТ. Папку можно просто перетащить в окно.");
            PathInput(p, "Папка со скачанными видео", "InputDir", false, true, delegate { RefreshVideos(); SchedulePreview(); });
            PathInput(p, "Куда сохранять готовые ролики", "OutputDir", false, true, null);

            Section(p, "Очередь");
            _gridNote = p.Add(Caption("", Theme.Small, Theme.Muted, 20));
            _grid = new DataGridView
            {
                Height = Theme.Px(210), AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                BackgroundColor = Theme.Panel, BorderStyle = BorderStyle.None, GridColor = Theme.Border, EnableHeadersVisualStyles = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = Theme.Px(30)
            };
            _grid.RowTemplate.Height = Theme.Px(28);
            _grid.DefaultCellStyle.BackColor = Theme.Card;
            _grid.DefaultCellStyle.ForeColor = Theme.Text;
            _grid.DefaultCellStyle.SelectionBackColor = Theme.AccentSoft;
            _grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Panel;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Файл", ReadOnly = true, FillWeight = 50, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Своя подпись вместо названия (по желанию)", FillWeight = 50, SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.CellEndEdit += delegate(object o, DataGridViewCellEventArgs e)
            {
                if (e.ColumnIndex != 1 || e.RowIndex < 0) return;
                var file = (string)_grid.Rows[e.RowIndex].Tag;
                try { Titles.Set(file, Convert.ToString(_grid.Rows[e.RowIndex].Cells[1].Value)); SchedulePreview(); }
                catch (Exception ex) { Append("Не удалось сохранить подпись: " + ex.Message); }
            };
            _grid.SelectionChanged += delegate
            {
                if (_syncing || _grid.CurrentRow == null) return;
                var file = (string)_grid.CurrentRow.Tag;
                if (file == _selectedVideo) return;
                _selectedVideo = file;
                SchedulePreview();
            };
            p.Add(_grid);
            var refresh = new FlatButton("Обновить список", 150);
            refresh.Click += delegate { RefreshVideos(); SchedulePreview(); };
            var openIn = new FlatButton("Открыть папку", 140);
            openIn.Click += delegate { OpenFolder(_s.InputDir); };
            p.Add(Buttons(refresh, openIn));

            Section(p, "Автоконтент");
            Switch(p, "Следить за папкой", "WatchFolder", "Скачал новое видео - оно само нарежется");
            Switch(p, "Пропускать готовые части", "SkipExisting", "Продолжает с места остановки. Выключи, чтобы переделать");
            Switch(p, "Убирать обработанные видео в подпапку \"_готово\"", "MoveDone", null);
        }

        void BuildStylePage()
        {
            Page p = NewPage("Стиль", "Выбери режим - справа сразу видно, что получится.");
            var cards = p.Add(new ModeCards());
            _sync.Add(delegate { cards.Value = _s.Mode; });
            cards.ValueChanged += delegate { if (_syncing) return; _s.Mode = cards.Value; Changed(true); };

            // --- классика ---
            p.Condition = delegate { return _s.Mode == "classic"; };
            Section(p, "Название и номер части");
            Input(p, "Подпись части:  {n} - номер, {total} - всего", "PartTemplate", 1);
            Range(p, "Размер названия", "TitleSize", 30, 160, 2, null, null);
            ColorPick(p, "Цвет названия", "TitleColor");
            Range(p, "Размер подписи части", "PartSize", 30, 200, 2, null, null);
            ColorPick(p, "Цвет подписи части", "PartColor");
            Section(p, "Видео и фон");
            Range(p, "Приближение видео", "Zoom", 100, 250, 5, Pct, "100% - целиком по ширине, больше - крупнее с обрезкой боков");
            Pick(p, "Фон", "Background", new[] { "Размытое видео", "Чёрный", "Своя картинка" }, new[] { "blur", "black", "image" });
            p.Condition = delegate { return _s.Mode == "classic" && _s.Background == "image"; };
            PathInput(p, "Картинка фона", "BackgroundImage", true, false, null);

            // --- подпись для split и facecam ---
            p.Condition = delegate { return _s.Mode != "classic"; };
            Section(p, "Подпись на видео");
            Input(p, "Текст:  {title} - название,  {n} - номер части,  {total} - всего", "Caption", 3);
            Range(p, "Размер текста", "CaptionSize", 30, 150, 2, null, null);
            ColorPick(p, "Цвет текста", "CaptionColor");
            p.Condition = delegate { return _s.Mode == "split"; };
            Range(p, "Высота подписи на экране", "CaptionY", 0, 45, 1, Pct, null);

            // --- split ---
            Section(p, "Верх: твоё видео");
            Range(p, "Сколько экрана занимает", "SplitTop", 35, 70, 1, Pct, null);
            Pick(p, "Как вписать", "SplitView", new[] { "Целиком, фон размыт", "Целиком, фон чёрный", "Заполнить с обрезкой" }, new[] { "fit", "black", "fill" });
            p.Condition = delegate { return _s.Mode == "split" && _s.SplitView != "fill"; };
            Range(p, "Положение видео в верхнем блоке", "SplitVideoY", 0, 100, 1, Pct, "0% - у самого верха, 100% - вплотную к нижнему ролику");
            p.Condition = delegate { return _s.Mode == "split" && _s.SplitView == "fill"; };
            Range(p, "Какую часть кадра оставить", "FocusX", 0, 100, 1, delegate(double v) { return v < 35 ? "левее " + v : v > 65 ? "правее " + v : "центр " + v; }, null);
            p.Condition = delegate { return _s.Mode == "split"; };
            Section(p, "Низ: ролик для удержания внимания");
            Pick(p, "Откуда брать", "BottomSource", new[] { "Генератор (встроенный)", "Свои видео" }, new[] { "generator", "file" });
            p.Condition = delegate { return _s.Mode == "split" && _s.BottomSource == "generator"; };
            var styleValues = new List<string> { "random" };
            styleValues.AddRange(Generator.Styles);
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text };
            combo.Items.Add("Случайный каждый раз");
            combo.Items.AddRange(Generator.StyleNames);
            _sync.Add(delegate { combo.SelectedIndex = Math.Max(0, styleValues.IndexOf(_s.GeneratorStyle)); });
            combo.SelectedIndexChanged += delegate { if (_syncing) return; _s.GeneratorStyle = styleValues[combo.SelectedIndex]; Changed(false); };
            var make = new FlatButton("Создать новые", 140);
            make.Click += delegate { GenerateClips(); };
            var folder = new FlatButton("Папка", 80);
            folder.Click += delegate { string d = Path.Combine(_appDir, "retention"); Directory.CreateDirectory(d); OpenFolder(d); };
            p.Add(Line("Вид ролика", combo, make, folder));
            Note(p, "Ролики рисует сама программа - они уникальные и без чужих авторских прав. Если готовых нет, создадутся при старте.", 2);
            p.Condition = delegate { return _s.Mode == "split" && _s.BottomSource == "file"; };
            PathInput(p, "Файл или папка с роликами (берётся случайный, с случайного места)", "BottomPath", true, true, null);
            p.Condition = delegate { return _s.Mode == "split"; };
            Switch(p, "Замораживать низ во время баннера", "FreezeBottom", null);

            // --- facecam ---
            p.Condition = delegate { return _s.Mode == "facecam"; };
            Section(p, "Вебка (верх)");
            var camPick = new FlatButton("Выделить вебку на кадре...", 230);
            camPick.Click += delegate { PickRegion(true); };
            p.Add(Buttons(camPick));
            Note(p, "Обведи мышкой лицо стримера - оно встанет крупно сверху.", 1);
            Pick(p, "Как вписать вебку", "CamFit", new[] { "Заполнить блок", "Выделенное целиком" }, new[] { "fill", "fit" });
            Range(p, "Высота блока с вебкой", "CamTop", 25, 55, 1, Pct, null);
            Section(p, "Видео / игра (низ)");
            var gamePick = new FlatButton("Выделить область видео...", 230);
            gamePick.Click += delegate { PickRegion(false); };
            var whole = new FlatButton("Весь кадр", 110);
            whole.Click += delegate { _s.GameX = 0; _s.GameY = 0; _s.GameW = 100; _s.GameH = 100; Changed(false); };
            p.Add(Buttons(gamePick, whole));
            Note(p, "Обведи ту часть кадра, которая должна быть в нижнем блоке.", 1);
            Pick(p, "Как вписать видео", "GameFit", new[] { "Выделенное целиком", "Заполнить блок" }, new[] { "fit", "fill" });
            p.Condition = delegate { return _s.Mode == "facecam" && _s.GameFit == "fill"; };
            Range(p, "Какую часть оставить при обрезке", "GameFocusX", 0, 100, 1, null, "0 - левый край, 50 - центр, 100 - правый");

            // --- общее ---
            p.Condition = null;
            Section(p, "Общее");
            var fonts = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text };
            foreach (FontFamily f in FontFamily.Families) fonts.Items.Add(f.Name);
            _sync.Add(delegate { if (!fonts.Items.Contains(_s.FontName)) fonts.Items.Insert(0, _s.FontName); fonts.SelectedItem = _s.FontName; });
            fonts.SelectedIndexChanged += delegate { if (_syncing) return; _s.FontName = (string)fonts.SelectedItem; Changed(false); };
            p.Add(Line("Шрифт", fonts));
            Switch(p, "Чёрная плашка под текстом", "TextPlate", "Вместо обводки");
            Switch(p, "Полоса прогресса", "ProgressBar", "Помогает досматривать до конца");
            p.Condition = delegate { return _s.ProgressBar; };
            ColorPick(p, "Цвет полосы", "ProgressColor");
            p.Condition = null;
            Input(p, "Водяной знак, например @твой_ник (можно пусто)", "Watermark", 1);
            p.Condition = delegate { return _s.Watermark.Trim().Length > 0; };
            Range(p, "Высота водяного знака", "WatermarkY", 0, 94, 1, Pct, null);
            p.Condition = null;
            Switch(p, "Повышать чёткость", "Sharpen", "Полезно для видео 720p и мутных стримов");
            Switch(p, "Убирать ID из названия", "StripVideoId", "Например [dQw4w9WgXcQ] в конце имени файла");
        }

        void BuildCutPage()
        {
            Page p = NewPage("Нарезка", "Как делить длинное видео на ролики.");
            Pick(p, "Что брать", "CutMode", new[] { "Всё видео по частям", "Только лучшие моменты" }, new[] { "all", "best" });
            p.Condition = delegate { return _s.CutMode == "best"; };
            Note(p, "Программа находит самые громкие отрезки (крики, смех, замесы) - удобно для многочасовых стримов.", 2);
            Range(p, "Сколько моментов из одного видео", "BestCount", 1, 40, 1, null, null);
            p.Condition = null;
            Range(p, "Длина ролика (без баннера)", "PartSeconds", 15, 600, 5, delegate(double v) { return v < 60 ? v + " с" : (int)v / 60 + " мин " + (int)v % 60 + " с"; },
                  "TikTok платит за ролики длиннее минуты");
            p.Condition = delegate { return _s.CutMode == "all"; };
            Switch(p, "Равные части", "EqualParts", "Длина подстроится так, чтобы все части были одинаковыми");
            Range(p, "Короткий хвост приклеивать к прошлой части", "MinTailSeconds", 0, 120, 5, Sec, null);
            p.Condition = null;
            Switch(p, "Резать в паузах речи", "CutOnSilence", "Фразы не обрываются на полуслове");
            p.Condition = delegate { return _s.CutOnSilence; };
            Range(p, "Насколько можно сдвигать разрез", "SilenceWindow", 1, 20, 1, delegate(double v) { return "±" + v + " с"; }, null);
            p.Condition = null;
            Range(p, "Пропустить в начале (интро)", "SkipStartSeconds", 0, 900, 5, Sec, null);
            Range(p, "Пропустить в конце", "SkipEndSeconds", 0, 900, 5, Sec, null);
            Range(p, "Скорость видео", "Speed", 0.75, 1.5, 0.05, delegate(double v) { return v.ToString("0.00") + "x"; }, null);
            Switch(p, "Выравнивать громкость", "NormalizeAudio", "Все ролики звучат одинаково громко");
        }

        void BuildBannerPage()
        {
            string[] keyNames = { "Авто", "Не вырезать", "Зелёный", "Синий", "Свой цвет" };
            string[] keys = { "auto", "off", "green", "blue", "custom" };
            Page p = NewPage("Баннер", "Баннер по центру: видео замирает, баннер идёт, потом видео продолжается.");
            Switch(p, "Вставлять баннер", "BannerEnabled", null);
            p.Condition = delegate { return _s.BannerEnabled; };
            PathInput(p, "Видео / GIF / картинка. Папка - каждый раз случайный", "BannerPath", true, true, delegate { _previewKind.Index = 1; });
            Pick(p, "Зелёный / синий фон", "BannerKey", keyNames, keys);
            Note(p, "\"Авто\" само понимает, что баннер на грин- или блю-скрине, и вырезает фон.", 1);
            Range(p, "Когда появляется", "BannerPosition", 0, 100, 1, delegate(double v) { return v + "% ролика"; }, null);
            Range(p, "Случайный разброс", "BannerJitter", 0, 30, 1, delegate(double v) { return "±" + v + "%"; }, null);
            Range(p, "Ширина баннера", "BannerWidth", 20, 100, 1, Pct, null);
            Range(p, "Положение по высоте", "BannerY", 0, 100, 1, Pct, "50% - ровно по центру");
            Range(p, "Затемнить замерший кадр", "BannerDim", 0, 90, 5, Pct, null);
            Range(p, "Длительность картинки или GIF", "BannerImageSeconds", 1, 20, 0.5, Sec, null);
            Switch(p, "Звук баннера", "BannerSound", null);
            p.Condition = delegate { return _s.BannerEnabled && _s.BannerSound; };
            Range(p, "Громкость баннера", "BannerVolume", 0, 200, 5, Pct, null);
            p.Condition = delegate { return _s.BannerEnabled; };
            Range(p, "В какие части вставлять", "BannerEveryNth", 1, 10, 1, delegate(double v) { return v <= 1 ? "во все" : "каждую " + v + "-ю"; }, null);

            p.Condition = null;
            Section(p, "Зацикленный оверлей");
            Switch(p, "Крутить картинку / видео весь ролик", "OverlayEnabled", "Без звука, не замирает во время баннера");
            p.Condition = delegate { return _s.OverlayEnabled; };
            PathInput(p, "Файл оверлея", "OverlayPath", true, false, null);
            Pick(p, "Зелёный / синий фон", "OverlayKey", keyNames, keys);
            Range(p, "По горизонтали", "OverlayX", 0, 100, 1, Pct, "0 - слева, 100 - справа");
            Range(p, "По вертикали", "OverlayY", 0, 100, 1, Pct, "0 - сверху, 100 - снизу");
            Range(p, "Ширина", "OverlayWidth", 5, 100, 1, Pct, null);
            Range(p, "Непрозрачность", "OverlayOpacity", 10, 100, 5, Pct, null);

            p.Condition = delegate { return (_s.BannerEnabled && _s.BannerKey != "off") || (_s.OverlayEnabled && _s.OverlayKey != "off"); };
            Section(p, "Тонкая настройка вырезания");
            Range(p, "Сила вырезания", "ChromaStrength", 5, 40, 1, null, "Остался фон - прибавь. Пропадают куски баннера - убавь");
            p.Condition = delegate { return (_s.BannerEnabled && _s.BannerKey == "custom") || (_s.OverlayEnabled && _s.OverlayKey == "custom"); };
            ColorPick(p, "Свой цвет фона", "ChromaColor");
        }

        void BuildExportPage()
        {
            Page p = NewPage("Экспорт", "Качество, скорость и сохранённые настройки.");
            Pick(p, "Качество", "Quality", new[] { "Максимальное", "Высокое", "Быстрое" }, new[] { "max", "high", "fast" });
            var size = p.Add(new Segments("Разрешение", new[] { "1080 x 1920", "1440 x 2560", "720 x 1280" }));
            int[] widths = { 1080, 1440, 720 };
            _sync.Add(delegate { size.Index = Math.Max(0, Array.IndexOf(widths, _s.Width)); });
            size.IndexChanged += delegate { if (_syncing) return; _s.Width = widths[size.Index]; _s.Height = _s.Width * 16 / 9; Changed(false); };
            Pick(p, "Кадров в секунду", "Fps", new[] { "Как в видео", "30", "60" }, new[] { "0", "30", "60" });
            Pick(p, "Кто кодирует", "Encoder", new[] { "Авто", "NVIDIA", "Intel", "AMD", "Процессор" }, new[] { "auto", "nvenc", "qsv", "amf", "cpu" });
            Range(p, "Роликов одновременно", "Parallel", 0, 6, 1, delegate(double v) { return v < 1 ? "авто" : v.ToString(); }, "Если ноутбук греется или тормозит - поставь 1");
            Switch(p, "Аппаратное декодирование", "HwDecode", null);
            Switch(p, "Низкий приоритет", "LowPriority", "Ноутбуком можно пользоваться во время рендера");
            Switch(p, "Выключить компьютер после завершения", "ShutdownWhenDone", null);
            Section(p, "Описание к роликам");
            Switch(p, "Создавать .txt с описанием для каждой части", "WriteCaptions", null);
            Input(p, "Хэштеги", "Hashtags", 1);

            Section(p, "Пресеты");
            Note(p, "Сохрани настройки под каждый канал и переключайся в один клик. Папки с видео тоже запоминаются.", 1);
            var save = new FlatButton("Сохранить пресет...", 180);
            save.Click += delegate { SavePreset(); };
            var load = new FlatButton("Загрузить пресет...", 180);
            load.Click += delegate { LoadPreset(); };
            p.Add(Buttons(save, load));
        }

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

        void RefreshVideos()
        {
            if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
            bool was = _syncing;
            _syncing = true;
            _grid.Rows.Clear();
            List<string> list = new List<string>();
            try { if (Directory.Exists(_s.InputDir)) list = Engine.ListVideos(_s.InputDir); }
            catch (Exception ex) { Append(ex.Message); }
            foreach (string f in list)
            {
                int i = _grid.Rows.Add(Path.GetFileName(f), Titles.Get(f) ?? "");
                _grid.Rows[i].Tag = f;
                if (f == _selectedVideo) _grid.CurrentCell = _grid.Rows[i].Cells[0];
            }
            if (!list.Contains(_selectedVideo)) _selectedVideo = list.Count > 0 ? list[0] : null;
            _gridNote.Text = list.Count > 0 ? "Видео в папке: " + list.Count + ". Выбранное показывается в предпросмотре."
                                            : "Пока пусто: выбери папку, где лежат видео.";
            _syncing = was;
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

        void StartWork()
        {
            if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
            if (_s.OutputDir.Length == 0 && Directory.Exists(_s.InputDir))
            {
                _s.OutputDir = Path.Combine(_s.InputDir, "Готовые ролики");
                SyncAll();
            }
            bool shutdown = _s.ShutdownWhenDone && !_s.WatchFolder;
            Job(delegate(Engine engine)
            {
                var watch = Stopwatch.StartNew();
                engine.Run();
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
            _grid.ReadOnly = busy;
            if (!busy) _grid.Columns[0].ReadOnly = true;
        }

        /// <summary>Блокирует только кнопки и поля: выключенные надписи на тёмном фоне выглядят грязно.</summary>
        static void Lock(Control parent, bool enabled)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Label || c is DataGridView) continue;
                if (c is Panel) Lock(c, enabled);
                else c.Enabled = enabled;
            }
        }

        void StopWork()
        {
            _stop.Enabled = false;
            _status.Text = "Останавливаю...";
            if (_engine != null) _engine.Cancel();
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
            if (_selectedVideo == null || !File.Exists(_selectedVideo)) { Fail("Сначала выбери папку с видео на странице \"Видео\"."); return; }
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
