using System;
using System.IO;

namespace DWDN_MechanicsTester.Suites
{
    /// <summary>
    /// Сюита поиска путей сборки (issue #3): репозиторий/клон мода может лежать
    /// в любой папке и называться как угодно; папки игры и выделенного сервера
    /// переопределяются переменными окружения BANNERLORD_DIR / BANNERLORD_SERVER_DIR.
    /// </summary>
    public static class PathDiscoveryTestSuite
    {
        public static TestSuiteResult Run()
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Path Discovery & Build Independence",
                Description = "Поиск корня мода, папки игры и выделенного сервера из произвольного расположения клона"
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();

            RunTest(suite, "Test_FindModRoot_AnyFolderName_WithSubModuleXml", () =>
            {
                string root = MakeTempTree(out string cloneDir);
                try
                {
                    // Клон с произвольным именем (не DWDN_TRY), глубина — как у реального проекта
                    string deep = Path.Combine(cloneDir, "ModuleData", "scripts", "DWDN_Script");
                    Directory.CreateDirectory(deep);
                    string found = TestEngine.FindModRoot(deep) ?? "";
                    Assert.AreEqual(Path.GetFullPath(cloneDir), Path.GetFullPath(found),
                        "Корень модуля — предок с SubModule.xml, имя папки не важно");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindModRoot_NoSubModuleXml_ReturnsNull", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_no_mod_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                try
                {
                    Assert.IsTrue(TestEngine.FindModRoot(Path.Combine(root, "a", "b")) == null,
                        "Без SubModule.xml в предках корень не находится");

                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindBannerlordDir_ModulesLayout_DetectsGame", () =>
            {
                string root = MakeTempTree(out string cloneDir);
                try
                {
                    // Клон внутри <игра>\Modules\<любое>: игра — на уровень выше Modules
                    string gameDir = Path.Combine(root, "game");
                    string modulesDir = Path.Combine(gameDir, "Modules");
                    string modDir = Path.Combine(modulesDir, "DWDN_TRY");
                    Directory.CreateDirectory(Path.Combine(gameDir, "bin", "Win64_Shipping_Client"));
                    Directory.CreateDirectory(modDir);
                    File.WriteAllText(Path.Combine(modDir, "SubModule.xml"), "<Module />");

                    string found = TestEngine.FindBannerlordDir(modDir, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(gameDir), Path.GetFullPath(found),
                        "Папка игры определяется по расположению в Modules");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindBannerlordDir_EnvOverride_WinsOverWalkUp", () =>
            {
                string root = MakeTempTree(out string cloneDir);
                try
                {
                    string envGame = Path.Combine(root, "other_game");
                    Directory.CreateDirectory(Path.Combine(envGame, "bin", "Win64_Shipping_Client"));

                    string found = TestEngine.FindBannerlordDir(cloneDir, envGame) ?? "";
                    Assert.AreEqual(Path.GetFullPath(envGame), Path.GetFullPath(found),
                        "BANNERLORD_DIR приоритетнее обхода вверх от клона");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindServerBinDir_PrefersEnv_Then_SiblingOfGame", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_srv_" + Guid.NewGuid().ToString("N"));
                try
                {
                    // 1) Явный BANNERLORD_SERVER_DIR
                    string envServer = Path.Combine(root, "custom_server");
                    string envServerBin = Path.Combine(envServer, "bin", "Win64_Shipping_Server");
                    Directory.CreateDirectory(envServerBin);
                    string viaEnv = TestEngine.FindServerBinDir(null, envServer) ?? "";
                    Assert.AreEqual(Path.GetFullPath(envServerBin), Path.GetFullPath(viaEnv),
                        "BANNERLORD_SERVER_DIR даёт bin выделенного сервера напрямую");

                    // 2) Соседняя с игрой папка в steamapps\common
                    string common = Path.Combine(root, "common");
                    string game = Path.Combine(common, "Mount & Blade II Bannerlord");
                    string serverBin = Path.Combine(common, "Mount & Blade II Dedicated Server", "bin", "Win64_Shipping_Server");
                    Directory.CreateDirectory(Path.Combine(game, "bin", "Win64_Shipping_Client"));
                    Directory.CreateDirectory(serverBin);
                    string viaSibling = TestEngine.FindServerBinDir(game, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(serverBin), Path.GetFullPath(viaSibling),
                        "Без env сервер ищется соседней папкой common");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_SyncAllScript_HasParams_AndNoWildcardKill", () =>
            {
                string? modRoot = TestEngine.FindModRoot(AppDomain.CurrentDomain.BaseDirectory);
                if (modRoot == null)
                    Assert.Skip("sync_all.ps1 недоступен (корень модуля не найден)");

                string scriptPath = Path.Combine(modRoot!, "sync_all.ps1");
                if (!File.Exists(scriptPath))
                    Assert.Skip($"sync_all.ps1 не найден по пути: {scriptPath}");

                string text = File.ReadAllText(scriptPath);
                Assert.IsTrue(text.Contains("param(", StringComparison.OrdinalIgnoreCase),
                    "sync_all.ps1 обязан принимать пути параметрами (param-блок)");
                Assert.IsFalse(text.Contains("\"*Bannerlord*\""),
                    "Запрещено гасить процессы wildcard-маской \"*Bannerlord*\" — только точные имена");
                Assert.IsFalse(text.Contains("\"*DedicatedCustomServer*\""),
                    "Запрещено гасить процессы wildcard-маской \"*DedicatedCustomServer*\" — только точные имена");
                Assert.IsTrue(text.Contains("DedicatedCustomServer.Starter") && text.Contains("Bannerlord.Native"),
                    "Список завершения должен содержать точные имена процессов игры/сервера");
                Assert.IsTrue(text.Contains("Read-Host") && text.Contains("Force"),
                    "Завершение процессов требует подтверждения (Read-Host) либо явного -Force");
            });

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        /// <summary>Темповый корень с клоном модуля произвольного имени (с SubModule.xml) внутри.</summary>
        private static string MakeTempTree(out string cloneDir)
        {
            string root = Path.Combine(Path.GetTempPath(), "DWDN_paths_" + Guid.NewGuid().ToString("N"));
            cloneDir = Path.Combine(root, "my-dwdn-clone");
            Directory.CreateDirectory(cloneDir);
            File.WriteAllText(Path.Combine(cloneDir, "SubModule.xml"), "<Module />");
            return root;
        }

        private static void TryDelete(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
        {
            var tc = new TestCaseResult { Name = testName, SuiteName = suite.SuiteName };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                testAction();
                tc.Status = TestStatus.Passed;
                tc.Message = "PASSED";
            }
            catch (TestSkipException skip)
            {
                tc.Status = TestStatus.Skipped;
                tc.Message = skip.Message;
            }
            catch (Exception ex)
            {
                tc.Status = TestStatus.Failed;
                tc.Message = ex.Message;
                tc.StackTrace = ex.StackTrace;
            }
            finally
            {
                sw.Stop();
                tc.DurationMs = sw.Elapsed.TotalMilliseconds;
                suite.Results.Add(tc);
            }
        }
    }
}
