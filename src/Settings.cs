using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace ContentMaker
{
    /// <summary>Все настройки программы. Сохраняются в простой файл "ключ=значение".</summary>
    public class Settings
    {
        // Режим: classic = название + видео + PART; split = видео сверху, "залипательный" ролик снизу; facecam = вебка + игра
        public string Mode = "classic";

        // Файлы и нарезка
        public string InputDir = "";
        public string OutputDir = "";
        public string CutMode = "all";       // all = всё подряд | best = только самые громкие моменты
        public int BestCount = 5;
        public double PartSeconds = 70;
        public bool EqualParts = false;
        public double MinTailSeconds = 20;
        public double SkipStartSeconds = 0;
        public double SkipEndSeconds = 0;
        public bool CutOnSilence = true;
        public double SilenceWindow = 6;
        public bool SkipExisting = true;
        public bool MoveDone = false;
        public bool WatchFolder = false;
        public bool WriteCaptions = true;
        public string Hashtags = "#рекомендации #fyp #нарезки";

        // Общее оформление
        public string FontName = "Arial";
        public bool StripVideoId = true;
        public bool ProgressBar = true;
        public string ProgressColor = "FF2D55";
        public bool TextPlate = false;
        public string Watermark = "";
        public double WatermarkY = 80;
        public double Speed = 1.0;
        public bool NormalizeAudio = true;
        public bool Sharpen = false;

        // Классический режим
        public double Zoom = 100;            // 100 = вписать по ширине, больше = обрезать бока
        public string Background = "blur";   // blur | black | image
        public string BackgroundImage = "";
        public int TitleSize = 72;
        public int PartSize = 90;
        public string TitleColor = "FFFFFF";
        public string PartColor = "FFE600";
        public string PartTemplate = "PART {n}";

        // Подпись поверх видео (режимы split и facecam)
        public string Caption = "{title}\nСмотреть полностью";
        public double CaptionY = 7;          // % высоты кадра (split)
        public int CaptionSize = 70;
        public string CaptionColor = "FFFFFF";

        // Режим split
        public double SplitTop = 52;         // % высоты под основное видео
        public string SplitView = "fit";     // fit = целиком на размытом фоне | black = целиком на чёрном | fill = заполнить с обрезкой
        public double SplitVideoY = 100;     // положение видео внутри верхнего блока, если оно показано целиком
        public double FocusX = 50;
        public string BottomSource = "generator";  // generator | file
        public string BottomPath = "";       // файл или папка
        public string GeneratorStyle = "random";
        public bool FreezeBottom = false;

        // Режим facecam: рамка вебки в % от исходного кадра
        public double CamX = 0;
        public double CamY = 0;
        public double CamW = 28;
        public double CamH = 32;
        public double CamTop = 36;           // % высоты под вебку
        public double GameFocusX = 50;
        // Область самого видео (игры) в % от исходного кадра
        public double GameX = 0;
        public double GameY = 0;
        public double GameW = 100;
        public double GameH = 100;
        public string GameFit = "fit";       // fit = выделенное целиком | fill = заполнить блок с обрезкой
        public string CamFit = "fill";

        // Баннер-вставка (видео замирает)
        public bool BannerEnabled = false;
        public string BannerPath = "";       // файл или папка (тогда случайный)
        public double BannerPosition = 50;   // % от длины части
        public double BannerJitter = 5;      // случайный разброс, +-%
        public double BannerImageSeconds = 4;
        public double BannerWidth = 90;      // % ширины кадра
        public double BannerY = 50;          // центр баннера по высоте, %
        public bool BannerSound = true;
        public double BannerVolume = 100;
        public double BannerDim = 35;        // затемнение замершего кадра, %
        public string BannerKey = "auto";    // auto | off | green | blue | custom
        public int BannerEveryNth = 1;

        // Зацикленный оверлей на весь ролик (без звука)
        public bool OverlayEnabled = false;
        public string OverlayPath = "";
        public double OverlayX = 50;         // 0 = слева, 100 = справа
        public double OverlayY = 92;         // 0 = сверху, 100 = снизу
        public double OverlayWidth = 25;
        public double OverlayOpacity = 100;
        public string OverlayKey = "auto";
        public string ChromaColor = "00FF00";  // для варианта custom
        public double ChromaStrength = 14;

        // Экспорт и производительность
        public int Width = 1080;
        public int Height = 1920;
        public int Fps = 0;                  // 0 = как в исходнике (до 60)
        public string Quality = "max";       // max | high | fast
        public string Encoder = "auto";      // auto | nvenc | qsv | amf | cpu
        public int Parallel = 0;             // 0 = авто
        public bool HwDecode = true;
        public bool LowPriority = true;
        public bool ShutdownWhenDone = false;

        // Автоматизация
        public bool AutoRun = false;         // начинать работу сразу при открытии программы
        public bool DelayStart = false;      // СТАРТ ждёт указанного времени
        public double StartHour = 2;         // 2 = 02:00, 2.5 = 02:30
        public bool MakeCovers = true;       // обложка .jpg рядом с каждой частью
        public bool SmartTags = true;        // хэштеги из слов названия

        // План публикаций
        public bool ScheduleEnabled = true;
        public int PostsPerDay = 3;
        public double PostFrom = 10;
        public double PostTo = 21;

        const char NewLineMark = '\u00B6';

        public Settings Clone()
        {
            return (Settings)MemberwiseClone();
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                string v = Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture);
                sb.AppendLine(f.Name + "=" + v.Replace("\r", "").Replace('\n', NewLineMark));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static Settings Load(string path)
        {
            var s = new Settings();
            if (!File.Exists(path)) return s;
            var fields = new Dictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                fields[f.Name] = f;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i <= 0 || line.StartsWith("#")) continue;
                FieldInfo f;
                if (!fields.TryGetValue(line.Substring(0, i).Trim(), out f)) continue;
                try
                {
                    f.SetValue(s, Convert.ChangeType(line.Substring(i + 1).Trim().Replace(NewLineMark, '\n'), f.FieldType, CultureInfo.InvariantCulture));
                }
                catch (Exception) { /* битая строка - оставляем значение по умолчанию */ }
            }
            return s;
        }

        /// <summary>Приводит значения к безопасным диапазонам (на случай ручной правки файла).</summary>
        public void Sanitize()
        {
            Width = Even(Clamp(Width, 360, 2160));
            Height = Even(Clamp(Height, 640, 3840));
            if (Fps != 0) Fps = Clamp(Fps, 15, 60);
            if (Mode != "split" && Mode != "facecam") Mode = "classic";
            PartSeconds = Clamp(PartSeconds, 5, 3600);
            BestCount = Clamp(BestCount, 1, 200);
            MinTailSeconds = Clamp(MinTailSeconds, 0, PartSeconds);
            SkipStartSeconds = Math.Max(0, SkipStartSeconds);
            SkipEndSeconds = Math.Max(0, SkipEndSeconds);
            SilenceWindow = Clamp(SilenceWindow, 1, 20);
            Zoom = Clamp(Zoom, 100, 250);
            Speed = Clamp(Speed, 0.5, 2.0);
            TitleSize = Clamp(TitleSize, 20, 200);
            PartSize = Clamp(PartSize, 20, 250);
            CaptionSize = Clamp(CaptionSize, 20, 200);
            CaptionY = Clamp(CaptionY, 0, 90);
            WatermarkY = Clamp(WatermarkY, 0, 96);
            SplitTop = Clamp(SplitTop, 30, 75);
            FocusX = Clamp(FocusX, 0, 100);
            CamW = Clamp(CamW, 5, 100);
            CamH = Clamp(CamH, 5, 100);
            CamX = Clamp(CamX, 0, 100 - CamW);
            CamY = Clamp(CamY, 0, 100 - CamH);
            CamTop = Clamp(CamTop, 20, 60);
            GameFocusX = Clamp(GameFocusX, 0, 100);
            GameW = Clamp(GameW, 5, 100);
            GameH = Clamp(GameH, 5, 100);
            GameX = Clamp(GameX, 0, 100 - GameW);
            GameY = Clamp(GameY, 0, 100 - GameH);
            SplitVideoY = Clamp(SplitVideoY, 0, 100);
            BannerPosition = Clamp(BannerPosition, 0, 100);
            BannerJitter = Clamp(BannerJitter, 0, 50);
            BannerImageSeconds = Clamp(BannerImageSeconds, 0.5, 60);
            BannerWidth = Clamp(BannerWidth, 10, 100);
            BannerY = Clamp(BannerY, 0, 100);
            BannerVolume = Clamp(BannerVolume, 0, 300);
            BannerDim = Clamp(BannerDim, 0, 90);
            BannerEveryNth = Clamp(BannerEveryNth, 1, 100);
            OverlayX = Clamp(OverlayX, 0, 100);
            OverlayY = Clamp(OverlayY, 0, 100);
            OverlayWidth = Clamp(OverlayWidth, 5, 100);
            OverlayOpacity = Clamp(OverlayOpacity, 5, 100);
            ChromaStrength = Clamp(ChromaStrength, 3, 45);
            Parallel = Clamp(Parallel, 0, 8);
            StartHour = Clamp(StartHour, 0, 23.5);
            PostsPerDay = Clamp(PostsPerDay, 1, 12);
            PostFrom = Clamp(PostFrom, 0, 23);
            PostTo = Clamp(PostTo, PostFrom, 23.5);
        }

        static int Even(int v) { return v - (v % 2); }
        static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
        static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v)) return lo;
            return Math.Max(lo, Math.Min(hi, v));
        }
    }
}
