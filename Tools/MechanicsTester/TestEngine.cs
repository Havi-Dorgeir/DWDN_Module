using System;
using System.IO;
using System.Text.Json;
using DWDN_MechanicsTester.Suites;

namespace DWDN_MechanicsTester
{
    public class TestEngine
    {
        public string ClientBinDir { get; set; } = @"E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client";
        public string ServerBinDir { get; set; } = @"E:\SteamLibrary\steamapps\common\Mount & Blade II Dedicated Server\bin\Win64_Shipping_Server";
        public string DwdnTryDir { get; set; } = @"E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\DWDN_TRY";

        public TestEngine()
        {
            ResolveUniversalPaths();
        }

        /// <summary>
        /// Module root = the nearest ancestor of startDir containing SubModule.xml.
        /// The folder name is not checked: the clone may live anywhere and be named anything.
        /// </summary>
        public static string? FindModRoot(string startDir)
        {
            for (var dir = new DirectoryInfo(startDir); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SubModule.xml")))
                    return dir.FullName;
            }
            return null;
        }

        /// <summary>
        /// Game folder: BANNERLORD_DIR first (env or explicit argument), then
        /// <game>\Modules\<module> derived from the mod root, then steamapps\common\Mount & Blade II Bannerlord.
        /// </summary>
        public static string? FindBannerlordDir(string? modRoot, string? bannerlordDirEnv = null)
        {
            if (!string.IsNullOrWhiteSpace(bannerlordDirEnv) &&
                Directory.Exists(Path.Combine(bannerlordDirEnv, "bin", "Win64_Shipping_Client")))
                return bannerlordDirEnv;

            if (string.IsNullOrEmpty(modRoot)) return null;

            var modulesDir = Directory.GetParent(modRoot);
            var gameDir = modulesDir?.Parent;
            if (modulesDir != null && gameDir != null &&
                modulesDir.Name.Equals("Modules", StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(Path.Combine(gameDir.FullName, "bin", "Win64_Shipping_Client")))
                return gameDir.FullName;

            for (var dir = new DirectoryInfo(modRoot); dir != null; dir = dir.Parent)
            {
                if (!dir.Name.Equals("common", StringComparison.OrdinalIgnoreCase)) continue;
                string candidate = Path.Combine(dir.FullName, "Mount & Blade II Bannerlord");
                if (Directory.Exists(Path.Combine(candidate, "bin", "Win64_Shipping_Client")))
                    return candidate;
            }
            return null;
        }

        /// <summary>
        /// Dedicated server bin: BANNERLORD_SERVER_DIR (env or explicit argument), otherwise
        /// <steamapps\common>\Mount & Blade II Dedicated Server next to the game folder.
        /// </summary>
        public static string? FindServerBinDir(string? bannerlordDir, string? serverDirEnv = null)
        {
            if (!string.IsNullOrWhiteSpace(serverDirEnv))
            {
                string inEnv = Path.Combine(serverDirEnv, "bin", "Win64_Shipping_Server");
                return Directory.Exists(inEnv) ? inEnv : serverDirEnv;
            }
            if (string.IsNullOrEmpty(bannerlordDir)) return null;

            string? commonDir = Directory.GetParent(bannerlordDir)?.FullName;
            if (string.IsNullOrEmpty(commonDir)) return null;
            string serverBin = Path.Combine(commonDir, "Mount & Blade II Dedicated Server", "bin", "Win64_Shipping_Server");
            return Directory.Exists(serverBin) ? serverBin : null;
        }

        public void ResolveUniversalPaths()
        {
            try
            {
                string? foundModDir = FindModRoot(AppDomain.CurrentDomain.BaseDirectory);
                if (!string.IsNullOrEmpty(foundModDir))
                {
                    DwdnTryDir = foundModDir;
                }

                string? gameDir = FindBannerlordDir(foundModDir ?? DwdnTryDir, Environment.GetEnvironmentVariable("BANNERLORD_DIR"));
                if (!string.IsNullOrEmpty(gameDir))
                {
                    string clientBin = Path.Combine(gameDir, "bin", "Win64_Shipping_Client");
                    if (Directory.Exists(clientBin)) ClientBinDir = clientBin;
                }

                string? serverBin = FindServerBinDir(gameDir, Environment.GetEnvironmentVariable("BANNERLORD_SERVER_DIR"));
                if (!string.IsNullOrEmpty(serverBin)) ServerBinDir = serverBin;
            }
            catch { }
        }

        public string DuchyManagerPath => Path.Combine(DwdnTryDir, @"ModuleData\scripts\DWDN_Script\Common\Duchies\DWDN_DuchyManager.cs");
        public string ModClientDll => Path.Combine(DwdnTryDir, @"bin\Win64_Shipping_Client\DWDN_Script.dll");
        public string ModServerDll => Path.Combine(DwdnTryDir, @"bin\Win64_Shipping_Server\DWDN_Script.Server.dll");

        public TestRunReport RunAllSuites(Action<string>? logger = null)
        {
            var report = new TestRunReport();
            var totalSw = System.Diagnostics.Stopwatch.StartNew();

            logger?.Invoke("================================================================================");
            logger?.Invoke("⚡ ЗАПУСК ПОЛИГОНА ТЕСТИРОВАНИЯ МЕХАНИК DWDN (BANNERLORD TEST HARNESS)");
            logger?.Invoke("================================================================================");

            // 1. Сюита Сетевых пакетов
            logger?.Invoke("\n[1/7] Running NetworkTestSuite...");
            var netSuite = NetworkTestSuite.Run();
            report.Suites.Add(netSuite);
            LogSuite(logger, netSuite);

            // 2. Сюита Лодаутов и Античита
            logger?.Invoke("\n[2/7] Running DuchyLoadoutTestSuite...");
            var loadoutSuite = DuchyLoadoutTestSuite.Run(DuchyManagerPath);
            report.Suites.Add(loadoutSuite);
            LogSuite(logger, loadoutSuite);

            // 3. Сюита Тактической Ауры и Второго дыхания
            logger?.Invoke("\n[3/7] Running BannerAuraTestSuite...");
            var auraSuite = BannerAuraTestSuite.Run();
            report.Suites.Add(auraSuite);
            LogSuite(logger, auraSuite);

            // 4. Сюита Походной Артиллерийской Упряжки
            logger?.Invoke("\n[4/7] Running ArtilleryTrainTestSuite...");
            var artySuite = ArtilleryTrainTestSuite.Run();
            report.Suites.Add(artySuite);
            LogSuite(logger, artySuite);

            // 5. Сюита ABI и Рефлексии движка
            logger?.Invoke("\n[5/7] Running ReflectionAbiTestSuite...");
            var abiSuite = ReflectionAbiTestSuite.Run(ClientBinDir, ServerBinDir, ModClientDll, ModServerDll);
            report.Suites.Add(abiSuite);
            LogSuite(logger, abiSuite);

            // 6. Admin Tools & moderation suite
            logger?.Invoke("\n[6/7] Running AdminToolsTestSuite...");
            var adminSuite = AdminToolsTestSuite.Run();
            report.Suites.Add(adminSuite);
            LogSuite(logger, adminSuite);

            // 7. Build-path discovery suite (clone in any folder, issue #3)
            logger?.Invoke("\n[7/7] Running PathDiscoveryTestSuite...");
            var pathSuite = PathDiscoveryTestSuite.Run();
            report.Suites.Add(pathSuite);
            LogSuite(logger, pathSuite);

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
