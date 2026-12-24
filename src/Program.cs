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
[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyFileVersion("3.0.0.0")]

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

            if (args.Length >= 1 && (args[0] == "--run" || args[0] == "--preview" || args[0] == "--generate"))
                return Headless(args, appDir);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(Path.Combine(appDir, "settings.ini")));
            return 0;
        }

        /// <summary>Без окна:
        /// --run settings.ini
        /// --preview settings.ini папка
        /// --generate вид секунд папка   (rings, multiply, grow, lines, plinko)
        /// </summary>
        static int Headless(string[] args, string appDir)
        {
            try
            {
                string path = FFmpeg.Find(appDir);
                if (path == null) throw new Exception("Не найден ffmpeg.exe рядом с программой или в PATH.");
                bool generate = args[0] == "--generate";
                string ini = args.Length > 1 && !generate ? args[1] : Path.Combine(appDir, "settings.ini");
                if (!generate && !File.Exists(ini)) throw new Exception("Нет файла настроек: " + ini);
                var engine = new Engine(Settings.Load(ini), new FFmpeg(path));
                engine.Log = delegate(string m) { FileLog(m); Console.WriteLine(m); };
                if (generate)
                {
                    if (args.Length < 4) throw new Exception("Формат: --generate вид секунд папка");
                    engine.RetentionDir = args[3];
                    engine.Generate(new[] { args[1] }, double.Parse(args[2], CultureInfo.InvariantCulture));
                    return 0;
                }
                if (args[0] == "--preview")
                {
                    string dir = args.Length > 2 ? args[2] : Path.Combine(appDir, "preview");
                    Console.WriteLine(engine.Preview(dir, null, 0.3, false));
                    engine = new Engine(Settings.Load(ini), new FFmpeg(path));
                    Console.WriteLine(engine.Preview(dir, null, 0.3, true));
                    return 0;
                }
                using (var post = new PostWorker(Settings.Load(ini), new FFmpeg(path), engine.Log))
                {
                    post.Start();
                    engine.Run();
                    post.Finish();
                }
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
