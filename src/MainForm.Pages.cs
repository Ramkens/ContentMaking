using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ContentMaker.Ui;

namespace ContentMaker
{
    /// <summary>Содержимое страниц: что настраивается и в каком порядке показывается.</summary>
    public partial class MainForm
    {
        void BuildHomePage()
        {
            Page p = NewPage("Главная", "Перетащи в окно папку с видео и нажми СТАРТ. Остальное уже настроено.");
            _steps = p.Add(new StepTiles());

            Section(p, "Очередь видео");
            _videos = p.Add(new RowList(4) { EmptyTitle = "Перетащи сюда папку или видео", EmptySub = "или нажми, чтобы выбрать папку" });
            _videos.SelectedChanged += delegate
            {
                _selectedVideo = _videos.Selected != null ? (string)_videos.Selected.Tag : null;
                ShowTitle();
                UpdateHints();
                SchedulePreview();
            };
            _title = Box();
            _title.TextChanged += delegate { SaveTitle(); };
            p.Add(Line("Своя подпись для выбранного видео (пусто - возьму из имени файла)", _title));
            var tune = new FlatButton("Автонастройка под видео", 210);
            tune.Click += delegate { AutoSetup(); };
            var refresh = new FlatButton("Обновить", 100);
            refresh.Click += delegate { RefreshVideos(); SchedulePreview(); };
            p.Add(Buttons(tune, refresh));

            Section(p, "Папки");
            TextBox input = PathInput(p, "Откуда брать видео", "InputDir", false, true, delegate { RefreshVideos(); SchedulePreview(); });
            TextBox output = PathInput(p, "Куда сохранять ролики", "OutputDir", false, true, delegate { RefreshVideos(); RefreshPosts(); });
            Action<TextBox> browse = delegate(TextBox box)
            {
                if (_engine != null) return;
                using (var d = new FolderBrowserDialog())
                {
                    if (Directory.Exists(box.Text)) d.SelectedPath = box.Text;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    box.Text = d.SelectedPath;
                    RefreshVideos(); RefreshPosts(); SchedulePreview();
                }
            };
            _videos.EmptyClick += delegate { browse(input); };
            _steps.Picked += delegate(int i) { if (i == 2) ShowPage(1); else browse(i == 0 ? input : output); };
        }

        void BuildStylePage()
        {
            Page p = NewPage("Стиль", "Выбери режим - справа сразу видно, что получится.");
            Section(p, "Режим");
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
            Section(p, "Что получится");
            _cutBar = p.Add(new CutBar());
            Section(p, "Как делить");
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
            Section(p, "Начало, конец и звук");
            Range(p, "Пропустить в начале (интро)", "SkipStartSeconds", 0, 900, 1, Sec, null);
            Range(p, "Пропустить в конце", "SkipEndSeconds", 0, 900, 5, Sec, null);
            Range(p, "Скорость видео", "Speed", 0.75, 1.5, 0.05, delegate(double v) { return v.ToString("0.00") + "x"; }, null);
            Switch(p, "Выравнивать громкость", "NormalizeAudio", "Все ролики звучат одинаково громко");
        }

        void BuildBannerPage()
        {
            string[] keyNames = { "Авто", "Не вырезать", "Зелёный", "Синий", "Свой цвет" };
            string[] keys = { "auto", "off", "green", "blue", "custom" };
            Page p = NewPage("Баннер", "Баннер по центру: видео замирает, баннер идёт, потом видео продолжается.");
            Section(p, "Баннер-вставка");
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

        void BuildAutoPage()
        {
            Page p = NewPage("Автоматизация", "Один раз включи - дальше программа делает всё сама.");
            Section(p, "Автонастройка");
            Note(p, "Смотрит на длину, разрешение и звук выбранного видео и сама подбирает нарезку, чёткость и пропуск тишины в начале.", 2);
            var tune = new FlatButton("Настроить под выбранное видео", 250);
            tune.Click += delegate { AutoSetup(); };
            p.Add(Buttons(tune));
            _tuneNote = p.Add(Caption("Настройки действуют на всю очередь.", Theme.Small, Theme.Muted, 20));

            Section(p, "Автоконтент");
            Switch(p, "Следить за папкой", "WatchFolder", "Скачал новое видео - оно само нарежется");
            Switch(p, "Начинать сразу при запуске программы", "AutoRun", "Вместе со слежением за папкой не нужно даже нажимать СТАРТ");
            Switch(p, "Пропускать готовые части", "SkipExisting", "Продолжает с места остановки. Выключи, чтобы переделать");
            Switch(p, "Убирать обработанные видео в подпапку \"_готово\"", "MoveDone", null);

            Section(p, "Ночной рендер");
            Switch(p, "Отложенный старт", "DelayStart", "Нажми СТАРТ - работа начнётся в указанное время");
            p.Condition = delegate { return _s.DelayStart; };
            Range(p, "Во сколько начать", "StartHour", 0, 23.5, 0.5, Hour, null);
            p.Condition = null;
            Switch(p, "Выключить компьютер после завершения", "ShutdownWhenDone", "Не действует, пока включено слежение за папкой");

            Section(p, "К каждому ролику");
            Switch(p, "Делать обложку", "MakeCovers", "Удачный кадр в .jpg рядом с роликом");
            Switch(p, "Создавать описание", "WriteCaptions", "Название, номер части и хэштеги в .txt");
            p.Condition = delegate { return _s.WriteCaptions; };
            Switch(p, "Хэштеги из названия", "SmartTags", "Стрим по Minecraft  ->  #стрим #minecraft");
            Input(p, "Постоянные хэштеги", "Hashtags", 1);
        }

        void BuildPlanPage()
        {
            Page p = NewPage("Публикации", "Программа раскладывает готовые ролики по дням. Выкладываешь ты сам, по плану.");
            Section(p, "Что выложить");
            _planNote = p.Add(Caption("", Theme.Small, Theme.Muted, 20));
            _posts = p.Add(new RowList(5) { EmptyTitle = "Готовых роликов пока нет", EmptySub = "Нажми СТАРТ - после рендера здесь появится план" });
            var copy = new FlatButton("Скопировать описание", 180);
            copy.Click += delegate { CopyPost(); };
            var show = new FlatButton("Показать файл", 130);
            show.Click += delegate { ShowPost(); };
            var mark = new FlatButton("Выложено / вернуть", 160);
            mark.Click += delegate { MarkPost(); };
            p.Add(Buttons(copy, show, mark));

            Section(p, "Расписание");
            Switch(p, "Составлять план автоматически", "ScheduleEnabled", "Новые ролики встают на ближайшие свободные места");
            p.Condition = delegate { return _s.ScheduleEnabled; };
            Range(p, "Роликов в день", "PostsPerDay", 1, 12, 1, null, null);
            Range(p, "Первая публикация", "PostFrom", 0, 23, 0.5, Hour, null);
            Range(p, "Последняя публикация", "PostTo", 0, 23.5, 0.5, Hour, null);
            p.Condition = null;
            var rebuild = new FlatButton("Расставить заново с завтра", 220);
            rebuild.Click += delegate { RebuildPlan(); };
            var table = new FlatButton("Открыть таблицу", 150);
            table.Click += delegate
            {
                string f = Schedule.TablePath(_s.OutputDir);
                if (!File.Exists(f)) { _planNote.Text = "Таблица появится вместе с первыми роликами."; return; }
                try { Process.Start(f); }
                catch (Exception ex) { Fail(ex.Message); }
            };
            p.Add(Buttons(rebuild, table));
        }

        void BuildExportPage()
        {
            Page p = NewPage("Экспорт", "Качество, скорость и сохранённые настройки.");
            Section(p, "Качество");
            Pick(p, "Качество", "Quality", new[] { "Максимальное", "Высокое", "Быстрое" }, new[] { "max", "high", "fast" });
            var size = p.Add(new Segments("Разрешение", new[] { "1080 x 1920", "1440 x 2560", "720 x 1280" }));
            int[] widths = { 1080, 1440, 720 };
            _sync.Add(delegate { size.Index = Math.Max(0, Array.IndexOf(widths, _s.Width)); });
            size.IndexChanged += delegate { if (_syncing) return; _s.Width = widths[size.Index]; _s.Height = _s.Width * 16 / 9; Changed(false); };
            Pick(p, "Кадров в секунду", "Fps", new[] { "Как в видео", "30", "60" }, new[] { "0", "30", "60" });
            Section(p, "Скорость");
            Pick(p, "Кто кодирует", "Encoder", new[] { "Авто", "NVIDIA", "Intel", "AMD", "Процессор" }, new[] { "auto", "nvenc", "qsv", "amf", "cpu" });
            Range(p, "Роликов одновременно", "Parallel", 0, 6, 1, delegate(double v) { return v < 1 ? "авто" : v.ToString(); }, "Если ноутбук греется или тормозит - поставь 1");
            Switch(p, "Аппаратное декодирование", "HwDecode", null);
            Switch(p, "Низкий приоритет", "LowPriority", "Ноутбуком можно пользоваться во время рендера");

            Section(p, "Пресеты");
            Note(p, "Сохрани настройки под каждый канал и переключайся в один клик. Папки с видео тоже запоминаются.", 1);
            var save = new FlatButton("Сохранить пресет...", 180);
            save.Click += delegate { SavePreset(); };
            var load = new FlatButton("Загрузить пресет...", 180);
            load.Click += delegate { LoadPreset(); };
            p.Add(Buttons(save, load));
        }
    }
}
