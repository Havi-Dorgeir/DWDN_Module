using System;
using System.IO;
using System.Text.Json;
using DwdnTools.Common;
using DWDN_MechanicsTester.Suites;

namespace DWDN_MechanicsTester
{
    public class TestEngine
    {
        public string ClientBinDir { get; set; } = @"E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client";
        public string ServerBinDir { get; set; } = @"E:\SteamLibrary\steamapps\common\Mount & Blade II Dedicated Server\bin\Win64_Shipping_Server";
        public string ModRootDir { get; set; } = @"E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\DWDN_TRY";

        private readonly Func<string, string?> _envReader;

        public TestEngine() : this(Environment.GetEnvironmentVariable) { }

        /// <summary>Test seam: inject a custom env reader to test resolution without touching process state.</summary>
        public TestEngine(Func<string, string?> envReader)
        {
            _envReader = envReader ?? throw new ArgumentNullException(nameof(envReader));
            ResolveUniversalPaths();
        }

        public void ResolveUniversalPaths()
        {
            try
            {
                string? foundModDir = DwdnToolsPaths.FindModRoot(AppDomain.CurrentDomain.BaseDirectory);
                if (!string.IsNullOrEmpty(foundModDir))
                {
                    ModRootDir = foundModDir;
                }

                string? gameDir = DwdnToolsPaths.FindBannerlordDir(foundModDir ?? ModRootDir, _envReader("BANNERLORD_DIR"));
                if (!string.IsNullOrEmpty(gameDir))
                {
                    string clientBin = Path.Combine(gameDir!, "bin", "Win64_Shipping_Client");
                    if (Directory.Exists(clientBin)) ClientBinDir = clientBin;
                }

                string? serverBin = DwdnToolsPaths.FindServerBinDir(gameDir, _envReader("BANNERLORD_SERVER_DIR"));
                if (!string.IsNullOrEmpty(serverBin)) ServerBinDir = serverBin;
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"[path-discovery] {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.Error.WriteLine($"[path-discovery] {ex.Message}");
            }
        }

        public string DuchyManagerPath => Path.Combine(ModRootDir, @"ModuleData\scripts\DWDN_Script\Common\Duchies\DWDN_DuchyManager.cs");
        public string ModClientDll => Path.Combine(ModRootDir, @"bin\Win64_Shipping_Client\DWDN_Script.dll");
        public string ModServerDll => Path.Combine(ModRootDir, @"bin\Win64_Shipping_Server\DWDN_Script.Server.dll");

        public TestRunReport RunAllSuites(Action<string>? logger = null)
        {
            var report = new TestRunReport();
            var totalSw = System.Diagnostics.Stopwatch.StartNew();

            logger?.Invoke("================================================================================");
            logger?.Invoke("⚡ ЗАПУСК ПОЛИГОНА ТЕСТИРОВАНИЯ МЕХАНИК DWDN (BANNERLORD TEST HARNESS)");
            logger?.Invoke("================================================================================");

            // 1. Сюита Сетевых пакетов
            logger?.Invoke("\n[1/8] Running NetworkTestSuite...");
            var netSuite = NetworkTestSuite.Run();
            report.Suites.Add(netSuite);
            LogSuite(logger, netSuite);

            // 2. Сюита Лодаутов и Античита
            logger?.Invoke("\n[2/8] Running DuchyLoadoutTestSuite...");
            var loadoutSuite = DuchyLoadoutTestSuite.Run(DuchyManagerPath);
            report.Suites.Add(loadoutSuite);
            LogSuite(logger, loadoutSuite);

            // 3. Сюита Тактической Ауры и Второго дыхания
            logger?.Invoke("\n[3/8] Running BannerAuraTestSuite...");
            var auraSuite = BannerAuraTestSuite.Run();
            report.Suites.Add(auraSuite);
            LogSuite(logger, auraSuite);

            // 4. Сюита Походной Артиллерийской Упряжки
            logger?.Invoke("\n[4/8] Running ArtilleryTrainTestSuite...");
            var artySuite = ArtilleryTrainTestSuite.Run();
            report.Suites.Add(artySuite);
            LogSuite(logger, artySuite);

            // 5. Сюита ABI и Рефлексии движка
            logger?.Invoke("\n[5/8] Running ReflectionAbiTestSuite...");
            var abiSuite = ReflectionAbiTestSuite.Run(ClientBinDir, ServerBinDir, ModClientDll, ModServerDll);
            report.Suites.Add(abiSuite);
            LogSuite(logger, abiSuite);

            // 6. Admin Tools & moderation suite
            logger?.Invoke("\n[6/8] Running AdminToolsTestSuite...");
            var adminSuite = AdminToolsTestSuite.Run();
            report.Suites.Add(adminSuite);
            LogSuite(logger, adminSuite);

            // 7. Build-path discovery suite (clone in any folder, issue #3)
            logger?.Invoke("\n[7/8] Running PathDiscoveryTestSuite...");
            var pathSuite = PathDiscoveryTestSuite.Run();
            report.Suites.Add(pathSuite);
            LogSuite(logger, pathSuite);

            // 8. Minstrel FluidSynth, MIDI & 3D Audio Mixer suite
            logger?.Invoke("\n[8/9] Running MinstrelAudioTestSuite...");
            var minstrelSuite = MinstrelAudioTestSuite.Run(ModRootDir);
            report.Suites.Add(minstrelSuite);
            LogSuite(logger, minstrelSuite);

            // 9. Minstrel Gameplay, Rate-Limiter, Keyboard & Custom MIDI suite
            logger?.Invoke("\n[9/9] Running MinstrelGameplayTestSuite...");
            var minstrelGameplaySuite = MinstrelGameplayTestSuite.Run(ModRootDir);
            report.Suites.Add(minstrelGameplaySuite);
            LogSuite(logger, minstrelGameplaySuite);

            totalSw.Stop();
            report.TotalDurationMs = totalSw.Elapsed.TotalMilliseconds;

            foreach (var s in report.Suites)
            {
                report.TotalTests += s.Total;
                report.TotalPassed += s.Passed;
                report.TotalFailed += s.Failed;
            }

            logger?.Invoke("\n================================================================================");
            logger?.Invoke($"ИТОГОВЫЙ ВЕРДИКТ: {(report.TotalFailed == 0 ? "УСПЕХ (ВСЕ МЕХАНИКИ ИСПРАВНЫ)" : $"ОБНАРУЖЕНО {report.TotalFailed} ОШИБОК")}");
            logger?.Invoke($"Всего тестов: {report.TotalTests} | Успешно: {report.TotalPassed} | Сбоев: {report.TotalFailed} | Время: {report.TotalDurationMs:F2} мс");
            logger?.Invoke("================================================================================");

            return report;
        }

        private void LogSuite(Action<string>? logger, TestSuiteResult suite)
        {
            if (logger == null) return;
            string icon = suite.Failed == 0 ? "✅" : "❌";
            logger($"{icon} {suite.SuiteName}: {suite.Passed}/{suite.Total} пройдено ({suite.DurationMs:F2} мс)");
            foreach (var tc in suite.Results)
            {
                string tcIcon = tc.Status == TestStatus.Passed ? "  + "
                              : tc.Status == TestStatus.Skipped ? "  - [SKIP] "
                              : "  ! [FAIL] ";
                logger($"{tcIcon}{tc.Name} ({tc.DurationMs:F2} мс) — {tc.Message}");
                if (tc.Status == TestStatus.Failed && !string.IsNullOrEmpty(tc.StackTrace))
                {
                    logger($"      Стек: {tc.StackTrace.Trim()}");
                }
            }
        }

        public string ToJson(TestRunReport report)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true
            };
            return JsonSerializer.Serialize(report, options);
        }
    }
}
