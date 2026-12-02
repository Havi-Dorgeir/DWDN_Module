using System;
using System.IO;
using System.Windows.Forms;

namespace DWDN_MechanicsTester
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = System.Text.Encoding.UTF8;
            }
            catch { }

            // Проверяем CLI-режим для ИИ и автоматических пайплайнов
            bool isCli = false;
            bool isJson = false;
            bool playMinstrel = false;
            string? trackId = null;
            double playSeconds = 5.0;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.Equals("--cli", StringComparison.OrdinalIgnoreCase) || arg.Equals("-c", StringComparison.OrdinalIgnoreCase))
                    isCli = true;
                else if (arg.Equals("--json", StringComparison.OrdinalIgnoreCase) || arg.Equals("-j", StringComparison.OrdinalIgnoreCase))
                {
                    isCli = true;
                    isJson = true;
                }
                else if (arg.Equals("--play-minstrel", StringComparison.OrdinalIgnoreCase))
                {
                    playMinstrel = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                    {
                        trackId = args[++i];
                    }
                    if (i + 1 < args.Length && double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sec))
                    {
                        playSeconds = Math.Clamp(sec, 0.5, 60.0);
                        i++;
                    }
                }
            }

            if (playMinstrel)
            {
                var engine = new TestEngine();
                return Suites.MinstrelAudioTestSuite.PlayLiveAudition(engine.ModRootDir, trackId, playSeconds);
            }

            if (isCli)
            {
                var engine = new TestEngine();
                Action<string>? logger = isJson ? null : Console.WriteLine;
                var report = engine.RunAllSuites(logger);

                if (isJson)
                {
                    Console.WriteLine(engine.ToJson(report));
                }

                return report.TotalFailed == 0 ? 0 : 1;
            }

            // GUI-режим для Создателя
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
            return 0;
        }
    }
}
