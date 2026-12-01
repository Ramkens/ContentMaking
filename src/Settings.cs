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
        // Файлы и нарезка
        public string InputDir = "";
        public string OutputDir = "";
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
        public string Hashtags = "#рекомендации #fyp #стрим";

        // Оформление
        public int Width = 1080;
        public int Height = 1920;
        public int Fps = 30;
        public double Zoom = 100;            // 100 = вписать по ширине, больше = обрезать бока
        public string Background = "blur";   // blur | black | image
        public string BackgroundImage = "";
        public string FontName = "Arial";
        public int TitleSize = 72;
        public int PartSize = 90;
        public string TitleColor = "FFFFFF";
        public string PartColor = "FFE600";
        public bool TextPlate = false;
        public bool StripVideoId = true;
        public string PartTemplate = "PART {n}";
        public bool ProgressBar = true;
        public string ProgressColor = "FF2D55";
        public double Speed = 1.0;
        public bool NormalizeAudio = true;

        // Баннер-вставка (видео замирает)
        public bool BannerEnabled = false;
        public string BannerPath = "";       // файл или папка (тогда случайный)
        public double BannerPosition = 50;   // % от длины части
        public double BannerJitter = 5;      // случайный разброс, +-%
        public double BannerImageSeconds = 4;
        public double BannerWidth = 90;      // % ширины кадра
        public bool BannerSound = true;
        public double BannerVolume = 100;
        public double BannerDim = 35;        // затемнение замершего кадра, %
        public bool BannerChroma = false;
        public int BannerEveryNth = 1;

        // Зацикленный оверлей на весь ролик (без звука)
        public bool OverlayEnabled = false;
        public string OverlayPath = "";
        public double OverlayX = 50;         // 0 = слева, 100 = справа
        public double OverlayY = 92;         // 0 = сверху, 100 = снизу
        public double OverlayWidth = 25;
        public double OverlayOpacity = 100;
        public bool OverlayChroma = false;
        public string ChromaColor = "00FF00";

        // Производительность
        public string Encoder = "auto";      // auto | nvenc | qsv | amf | cpu
        public int Parallel = 0;             // 0 = авто
        public int Quality = 21;             // меньше = лучше и тяжелее
        public bool HwDecode = true;
        public bool LowPriority = true;
        public bool ShutdownWhenDone = false;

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
                sb.AppendLine(f.Name + "=" + v.Replace("\r", " ").Replace("\n", " "));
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
                    f.SetValue(s, Convert.ChangeType(line.Substring(i + 1).Trim(), f.FieldType, CultureInfo.InvariantCulture));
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
            Fps = Clamp(Fps, 15, 60);
            PartSeconds = Clamp(PartSeconds, 5, 3600);
            MinTailSeconds = Clamp(MinTailSeconds, 0, PartSeconds);
            SkipStartSeconds = Math.Max(0, SkipStartSeconds);
            SkipEndSeconds = Math.Max(0, SkipEndSeconds);
            SilenceWindow = Clamp(SilenceWindow, 1, 20);
            Zoom = Clamp(Zoom, 100, 250);
            Speed = Clamp(Speed, 0.5, 2.0);
            TitleSize = Clamp(TitleSize, 20, 200);
            PartSize = Clamp(PartSize, 20, 250);
            BannerPosition = Clamp(BannerPosition, 0, 100);
            BannerJitter = Clamp(BannerJitter, 0, 50);
            BannerImageSeconds = Clamp(BannerImageSeconds, 0.5, 60);
            BannerWidth = Clamp(BannerWidth, 10, 100);
            BannerVolume = Clamp(BannerVolume, 0, 300);
            BannerDim = Clamp(BannerDim, 0, 90);
            BannerEveryNth = Clamp(BannerEveryNth, 1, 100);
            OverlayX = Clamp(OverlayX, 0, 100);
            OverlayY = Clamp(OverlayY, 0, 100);
            OverlayWidth = Clamp(OverlayWidth, 5, 100);
            OverlayOpacity = Clamp(OverlayOpacity, 5, 100);
            Parallel = Clamp(Parallel, 0, 8);
            Quality = Clamp(Quality, 14, 35);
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
