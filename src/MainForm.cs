using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ContentMaker
{
    public class MainForm : Form
    {
        readonly string _settingsPath;
        readonly List<Action> _toUi = new List<Action>();
        readonly List<Action> _fromUi = new List<Action>();
        Settings _s;
        Engine _engine;
        Thread _worker;
        bool _closing;

        readonly TabControl _tabs = new TabControl();
        readonly Button _start = new Button();
        readonly Button _stop = new Button();
        readonly Button _preview = new Button();
        readonly Button _open = new Button();
        readonly ProgressBar _bar = new ProgressBar();
        readonly Label _status = new Label();
        readonly TextBox _log = new TextBox();

        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);

        public MainForm(string settingsPath)
        {
            _settingsPath = settingsPath;
            _s = Settings.Load(settingsPath);
            _s.Sanitize();

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "ContentMaker - нарезка видео в формат TikTok / Shorts / Reels";
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(760, 720);
            MinimumSize = new Size(660, 600);
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 30));

            _tabs.Dock = DockStyle.Fill;
            BuildTabs();
            root.Controls.Add(_tabs, 0, 0);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            Setup(_start, "▶ Старт", 130);
            Setup(_stop, "■ Стоп", 100);
            Setup(_preview, "Предпросмотр", 130);
            Setup(_open, "Открыть результат", 150);
            _start.Font = new Font(Font, FontStyle.Bold);
            _stop.Enabled = false;
            _start.Click += delegate { StartWork(); };
            _stop.Click += delegate { StopWork(); };
            _preview.Click += delegate { ShowPreview(); };
            _open.Click += delegate { OpenResult(); };
            buttons.Controls.AddRange(new Control[] { _start, _stop, _preview, _open });
            root.Controls.Add(buttons, 0, 1);

            _bar.Dock = DockStyle.Fill;
            _bar.Maximum = 1000;
            _bar.Height = 18;
            root.Controls.Add(_bar, 0, 2);
            _status.AutoSize = false;
            _status.Dock = DockStyle.Fill;
            _status.Height = 22;
            _status.AutoEllipsis = true;
            _status.Text = "Готов к работе";
            root.Controls.Add(_status, 0, 3);
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.Dock = DockStyle.Fill;
            root.Controls.Add(_log, 0, 4);

            Controls.Add(root);
            ResumeLayout(false);
            PerformLayout();

            foreach (Action a in _toUi) a();
            FormClosing += delegate
            {
                _closing = true;
                Collect();
                TrySave();
                if (_engine != null) _engine.Cancel();
                if (_worker != null) _worker.Join(5000);
            };
        }

        static void Setup(Button b, string text, int width)
        {
            b.Text = text;
            b.Width = width;
            b.Height = 34;
        }

        void BuildTabs()
        {
            TableLayoutPanel t = Page("Нарезка");
            PathRow(t, "Папка с видео", "InputDir", true, false);
            PathRow(t, "Папка для результата", "OutputDir", true, false);
            Number(t, "Длина части, сек (без баннера)", "PartSeconds", 5, 3600, 0);
            Check(t, "Делить на равные части (длина будет примерно такой)", "EqualParts");
            Number(t, "Хвост короче N сек приклеивать к прошлой части", "MinTailSeconds", 0, 600, 0);
            Number(t, "Пропустить в начале, сек", "SkipStartSeconds", 0, 36000, 0);
            Number(t, "Пропустить в конце, сек", "SkipEndSeconds", 0, 36000, 0);
            Check(t, "Резать в паузах речи (не обрывать фразы)", "CutOnSilence");
            Number(t, "Насколько можно сдвигать разрез, +- сек", "SilenceWindow", 1, 20, 0);
            Check(t, "Пропускать уже готовые части (продолжить после остановки)", "SkipExisting");
            Check(t, "Перемещать обработанные видео в подпапку \"_готово\"", "MoveDone");
            Check(t, "Автоконтент: следить за папкой и обрабатывать новые видео", "WatchFolder");
            Check(t, "Создавать .txt с описанием и хэштегами для каждой части", "WriteCaptions");
            TextRow(t, "Хэштеги", "Hashtags");

            t = Page("Оформление");
            Choice(t, "Разрешение", null, new[] { "1080 x 1920", "720 x 1280" }, new[] { "1080", "720" });
            Choice(t, "Кадров в секунду", "Fps", new[] { "30", "60" }, new[] { "30", "60" });
            Number(t, "Приближение видео, % (100 = без обрезки)", "Zoom", 100, 250, 0);
            Choice(t, "Фон", "Background", new[] { "Размытое видео", "Чёрный", "Своя картинка" }, new[] { "blur", "black", "image" });
            PathRow(t, "Картинка фона", "BackgroundImage", false, false);
            var fonts = new List<string>();
            foreach (FontFamily f in FontFamily.Families) fonts.Add(f.Name);
            if (!fonts.Contains(_s.FontName)) fonts.Insert(0, _s.FontName);
            Choice(t, "Шрифт", "FontName", fonts.ToArray(), fonts.ToArray());
            Number(t, "Размер названия", "TitleSize", 20, 200, 0);
            ColorRow(t, "Цвет названия", "TitleColor");
            TextRow(t, "Подпись части ({n} номер, {total} всего)", "PartTemplate");
            Number(t, "Размер подписи части", "PartSize", 20, 250, 0);
            ColorRow(t, "Цвет подписи части", "PartColor");
            Check(t, "Чёрная плашка под текстом (вместо обводки)", "TextPlate");
            Check(t, "Убирать ID в конце имени файла, например [dQw4w9WgXcQ]", "StripVideoId");
            Check(t, "Полоса прогресса под видео", "ProgressBar");
            ColorRow(t, "Цвет полосы", "ProgressColor");
            Number(t, "Скорость видео (1.00 = обычная)", "Speed", 0.5m, 2m, 2);
            Check(t, "Выравнивать громкость", "NormalizeAudio");

            t = Page("Баннер");
            Note(t, "Баннер появляется по центру, а видео в это время полностью замирает. После баннера видео продолжается с того же кадра.");
            Check(t, "Вставлять баннер", "BannerEnabled");
            PathRow(t, "Файл баннера (видео / GIF / картинка)", "BannerPath", false, true);
            Note(t, "Если выбрать папку, для каждой части берётся случайный баннер из неё.");
            Number(t, "Где вставлять, % длины части", "BannerPosition", 0, 100, 0);
            Number(t, "Случайный разброс позиции, +- %", "BannerJitter", 0, 50, 0);
            Number(t, "Длительность картинки/GIF, сек", "BannerImageSeconds", 0.5m, 60, 1);
            Number(t, "Ширина баннера, % кадра", "BannerWidth", 10, 100, 0);
            Number(t, "Затемнять замерший кадр, %", "BannerDim", 0, 90, 0);
            Check(t, "Звук баннера", "BannerSound");
            Number(t, "Громкость баннера, %", "BannerVolume", 0, 300, 0);
            Check(t, "Убрать хромакей (зелёный фон)", "BannerChroma");
            Number(t, "Вставлять в каждую N-ю часть (1 = во все)", "BannerEveryNth", 1, 100, 0);

            t = Page("Оверлей");
            Note(t, "Картинка, GIF или видео, которое крутится по кругу весь ролик без звука (и не замирает во время баннера).");
            Check(t, "Включить зацикленный оверлей", "OverlayEnabled");
            PathRow(t, "Файл оверлея", "OverlayPath", false, false);
            string[] names = { "↖", "↑", "↗", "←", "•", "→", "↙", "↓", "↘" };
            var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 3 };
            NumericUpDown x = null, y = null;
            Label presetLabel = new Label { Text = "Быстрая позиция", AutoSize = true, Anchor = AnchorStyles.Left };
            t.Controls.Add(presetLabel);
            t.Controls.Add(grid);
            x = Number(t, "Позиция по горизонтали, % (0 слева, 100 справа)", "OverlayX", 0, 100, 0);
            y = Number(t, "Позиция по вертикали, % (0 сверху, 100 снизу)", "OverlayY", 0, 100, 0);
            for (int i = 0; i < 9; i++)
            {
                var b = new Button { Text = names[i], Width = 40, Height = 28, Margin = new Padding(1) };
                int px = (i % 3) * 50, py = (i / 3) * 50;
                b.Click += delegate { x.Value = px; y.Value = py; };
                grid.Controls.Add(b, i % 3, i / 3);
            }
            Number(t, "Ширина, % кадра", "OverlayWidth", 5, 100, 0);
            Number(t, "Непрозрачность, %", "OverlayOpacity", 5, 100, 0);
            Check(t, "Убрать хромакей (зелёный фон)", "OverlayChroma");
            ColorRow(t, "Цвет хромакея (для баннера и оверлея)", "ChromaColor");

            t = Page("Производительность");
            Choice(t, "Кодировщик", "Encoder",
                   new[] { "Авто (рекомендуется)", "NVIDIA (NVENC)", "Intel (Quick Sync)", "AMD (AMF)", "Процессор (x264)" },
                   new[] { "auto", "nvenc", "qsv", "amf", "cpu" });
            Number(t, "Частей одновременно (0 = авто)", "Parallel", 0, 8, 0);
            Number(t, "Качество (меньше = лучше и больше файл)", "Quality", 14, 35, 0);
            Check(t, "Аппаратное декодирование", "HwDecode");
            Check(t, "Низкий приоритет (ноутбуком можно пользоваться)", "LowPriority");
            Check(t, "Выключить компьютер после завершения", "ShutdownWhenDone");
            Note(t, "На 16 ГБ памяти обычно хватает 2-3 частей одновременно. Если ноутбук тормозит или греется, поставь 1. Пока идёт рендер, компьютер не уходит в сон.");
        }

        // ---------- построение строк настроек ----------

        TableLayoutPanel Page(string name)
        {
            var page = new TabPage(name) { AutoScroll = true, UseVisualStyleBackColor = true };
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(8) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
            page.Controls.Add(t);
            _tabs.TabPages.Add(page);
            return t;
        }

        static FieldInfo Field(string name) { return typeof(Settings).GetField(name); }

        static void Caption(TableLayoutPanel t, string text)
        {
            t.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6) });
        }

        static void Note(TableLayoutPanel t, string text)
        {
            var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(680, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 4, 3, 8) };
            t.Controls.Add(l);
            t.SetColumnSpan(l, 2);
        }

        void Check(TableLayoutPanel t, string text, string field)
        {
            var c = new CheckBox { Text = text, AutoSize = true };
            t.Controls.Add(c);
            t.SetColumnSpan(c, 2);
            FieldInfo f = Field(field);
            _toUi.Add(delegate { c.Checked = (bool)f.GetValue(_s); });
            _fromUi.Add(delegate { f.SetValue(_s, c.Checked); });
        }

        NumericUpDown Number(TableLayoutPanel t, string text, string field, decimal min, decimal max, int decimals)
        {
            Caption(t, text);
            var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimals, Width = 110, Increment = decimals == 2 ? 0.05m : 1m };
            t.Controls.Add(n);
            FieldInfo f = Field(field);
            _toUi.Add(delegate { n.Value = Math.Max(min, Math.Min(max, Convert.ToDecimal(f.GetValue(_s)))); });
            _fromUi.Add(delegate { f.SetValue(_s, Convert.ChangeType(n.Value, f.FieldType)); });
            return n;
        }

        TextBox TextRow(TableLayoutPanel t, string text, string field)
        {
            Caption(t, text);
            var b = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            t.Controls.Add(b);
            FieldInfo f = Field(field);
            _toUi.Add(delegate { b.Text = (string)f.GetValue(_s); });
            _fromUi.Add(delegate { f.SetValue(_s, b.Text.Trim()); });
            return b;
        }

        void ColorRow(TableLayoutPanel t, string text, string field)
        {
            Caption(t, text);
            var panel = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), WrapContents = false };
            var box = new TextBox { Width = 90, MaxLength = 7 };
            var pick = new Button { Text = "Выбрать", AutoSize = true };
            pick.Click += delegate
            {
                using (var d = new ColorDialog { FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK)
                        box.Text = d.Color.R.ToString("X2") + d.Color.G.ToString("X2") + d.Color.B.ToString("X2");
            };
            panel.Controls.Add(box);
            panel.Controls.Add(pick);
            t.Controls.Add(panel);
            FieldInfo f = Field(field);
            _toUi.Add(delegate { box.Text = (string)f.GetValue(_s); });
            _fromUi.Add(delegate { f.SetValue(_s, box.Text.Trim()); });
        }

        void PathRow(TableLayoutPanel t, string text, string field, bool folder, bool fileOrFolder)
        {
            Caption(t, text);
            var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var box = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            panel.Controls.Add(box, 0, 0);
            if (!folder)
            {
                var b = new Button { Text = "Файл...", AutoSize = true };
                b.Click += delegate
                {
                    using (var d = new OpenFileDialog { Filter = "Видео и картинки|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.m4v;*.gif;*.png;*.jpg;*.jpeg;*.webp;*.bmp|Все файлы|*.*" })
                        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName;
                };
                panel.Controls.Add(b, 1, 0);
            }
            if (folder || fileOrFolder)
            {
                var b = new Button { Text = "Папка...", AutoSize = true };
                b.Click += delegate
                {
                    using (var d = new FolderBrowserDialog())
                    {
                        if (Directory.Exists(box.Text)) d.SelectedPath = box.Text;
                        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
                    }
                };
                panel.Controls.Add(b, 2, 0);
            }
            t.Controls.Add(panel);
            FieldInfo f = Field(field);
            _toUi.Add(delegate { box.Text = (string)f.GetValue(_s); });
            _fromUi.Add(delegate { f.SetValue(_s, box.Text.Trim().Trim('"')); });
        }

        void Choice(TableLayoutPanel t, string text, string field, string[] labels, string[] values)
        {
            Caption(t, text);
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            c.Items.AddRange(labels);
            t.Controls.Add(c);
            if (field == null)   // разрешение: два поля сразу
            {
                _toUi.Add(delegate { c.SelectedIndex = _s.Width <= 720 ? 1 : 0; });
                _fromUi.Add(delegate { _s.Width = c.SelectedIndex == 1 ? 720 : 1080; _s.Height = c.SelectedIndex == 1 ? 1280 : 1920; });
                return;
            }
            FieldInfo f = Field(field);
            _toUi.Add(delegate { c.SelectedIndex = Math.Max(0, Array.IndexOf(values, Convert.ToString(f.GetValue(_s)))); });
            _fromUi.Add(delegate { if (c.SelectedIndex >= 0) f.SetValue(_s, Convert.ChangeType(values[c.SelectedIndex], f.FieldType)); });
        }

        // ---------- работа ----------

        void Collect()
        {
            foreach (Action a in _fromUi) a();
            _s.Sanitize();
        }

        void TrySave()
        {
            try { _s.Save(_settingsPath); }
            catch (Exception ex) { Append("Не удалось сохранить настройки: " + ex.Message); }
        }

        FFmpeg MakeFFmpeg()
        {
            string path = FFmpeg.Find(AppDomain.CurrentDomain.BaseDirectory);
            if (path == null)
                throw new Exception("Не найден ffmpeg.exe. Положи его в одну папку с программой (или запусти get-ffmpeg.bat).");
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

        void Busy(bool busy)
        {
            _start.Enabled = !busy;
            _preview.Enabled = !busy;
            _tabs.Enabled = !busy;
            _stop.Enabled = busy;
        }

        void StartWork()
        {
            Collect();
            TrySave();
            Engine engine;
            try { engine = new Engine(_s, MakeFFmpeg()); }
            catch (Exception ex) { Fail(ex.Message); return; }
            bool shutdown = _s.ShutdownWhenDone && !_s.WatchFolder;
            _engine = engine;
            engine.Log = delegate(string m) { Program.FileLog(m); Ui(delegate { Append(m); }); };
            double lastTick = 0;
            engine.Progress = delegate(double p, string text)
            {
                double now = Environment.TickCount;
                if (p > 0 && p < 1 && Math.Abs(now - lastTick) < 200) return;
                lastTick = now;
                Ui(delegate
                {
                    _bar.Value = (int)Math.Max(0, Math.Min(1000, p * 1000));
                    _status.Text = text + "  (" + (int)(p * 100) + "%)";
                });
            };
            Busy(true);
            var watch = Stopwatch.StartNew();
            _worker = new Thread(delegate()
            {
                string end;
                bool finished = false;
                KeepAwake(true);
                try
                {
                    engine.Run();
                    finished = true;
                    end = "Завершено за " + watch.Elapsed.ToString(@"hh\:mm\:ss") + ". Готово: " + engine.Done + ", пропущено: " + engine.Skipped + ", ошибок: " + engine.Failed;
                }
                catch (OperationCanceledException) { end = "Остановлено."; }
                catch (Exception ex) { end = "Ошибка: " + ex.Message; }
                finally { KeepAwake(false); }
                engine.Log(end);
                Ui(delegate
                {
                    Busy(false);
                    _status.Text = end;
                    _engine = null;
                    if (finished && shutdown && engine.Done > 0)
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo("shutdown", "/s /t 120") { CreateNoWindow = true, UseShellExecute = false });
                            Append("Компьютер выключится через 2 минуты. Отменить: Win+R, затем shutdown /a");
                        }
                        catch (Exception ex) { Append("Не удалось выключить компьютер: " + ex.Message); }
                    }
                });
            });
            _worker.IsBackground = true;
            _worker.Start();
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

        void ShowPreview()
        {
            Collect();
            TrySave();
            Engine engine;
            try { engine = new Engine(_s, MakeFFmpeg()); }
            catch (Exception ex) { Fail(ex.Message); return; }
            _engine = engine;
            Busy(true);
            _status.Text = "Делаю предпросмотр...";
            _worker = new Thread(delegate()
            {
                try
                {
                    List<string> files = engine.Preview(Path.Combine(Path.GetTempPath(), "ContentMaker_preview"));
                    Ui(delegate { Busy(false); _status.Text = "Предпросмотр готов"; OpenPreviewWindow(files); });
                }
                catch (OperationCanceledException) { Ui(delegate { Busy(false); _status.Text = "Остановлено."; }); }
                catch (Exception ex) { Ui(delegate { Busy(false); Fail(ex.Message); }); }
            });
            _worker.IsBackground = true;
            _worker.Start();
        }

        void OpenPreviewWindow(List<string> files)
        {
            var f = new Form { Text = files.Count > 1 ? "Предпросмотр: обычный кадр и момент баннера" : "Предпросмотр", StartPosition = FormStartPosition.CenterParent };
            int h = Math.Min(760, Screen.FromControl(this).WorkingArea.Height - 80);
            f.ClientSize = new Size(h * 9 / 16 * files.Count, h);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = files.Count, RowCount = 1, BackColor = Color.FromArgb(30, 30, 30) };
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var images = new List<Image>();
            foreach (string file in files)
            {
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / files.Count));
                Image img;
                using (var ms = new MemoryStream(File.ReadAllBytes(file))) img = new Bitmap(Image.FromStream(ms));
                images.Add(img);
                t.Controls.Add(new PictureBox { Image = img, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill });
            }
            f.Controls.Add(t);
            f.FormClosed += delegate { foreach (Image i in images) i.Dispose(); f.Dispose(); };
            f.Show(this);
        }

        void OpenResult()
        {
            Collect();
            if (!Directory.Exists(_s.OutputDir)) { Fail("Папка результата ещё не создана."); return; }
            try { Process.Start(_s.OutputDir); }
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
