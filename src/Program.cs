using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ContentMaker")]
[assembly: AssemblyProduct("ContentMaker")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ContentMaker
{
    static class Program
    {
        static readonly object LogLock = new object();

        [STAThread]
        static int Main(string[] args)
        {
            // Числа всегда с точкой - иначе на русской Windows сломаются аргументы ffmpeg.
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            string appDir = AppDomain.CurrentDomain.BaseDirectory;

            if (args.Length >= 1 && (args[0] == "--run" || args[0] == "--preview"))
                return Headless(args, appDir);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(Path.Combine(appDir, "settings.ini")));
            return 0;
        }

        /// <summary>Без окна: ContentMaker.exe --run settings.ini (удобно для .bat и планировщика).</summary>
        static int Headless(string[] args, string appDir)
        {
            try
            {
                string ini = args.Length > 1 ? args[1] : Path.Combine(appDir, "settings.ini");
                if (!File.Exists(ini)) throw new Exception("Нет файла настроек: " + ini);
                string path = FFmpeg.Find(appDir);
                if (path == null) throw new Exception("Не найден ffmpeg.exe рядом с программой или в PATH.");
                var engine = new Engine(Settings.Load(ini), new FFmpeg(path));
                engine.Log = delegate(string m) { FileLog(m); Console.WriteLine(m); };
                if (args[0] == "--preview")
                {
                    foreach (string f in engine.Preview(args.Length > 2 ? args[2] : Path.Combine(appDir, "preview")))
                        Console.WriteLine(f);
                    return 0;
                }
                engine.Run();
                engine.Log("Готово: " + engine.Done + ", пропущено: " + engine.Skipped + ", ошибок: " + engine.Failed);
                return engine.Failed == 0 ? 0 : 2;
            }
            catch (Exception ex)
            {
                FileLog(ex.ToString());
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        public static void FileLog(string message)
        {
            try
            {
                lock (LogLock)
                {
                    string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "contentmaker.log");
                    if (File.Exists(f) && new FileInfo(f).Length > 2000000) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (Exception) { }
        }
    }
}
