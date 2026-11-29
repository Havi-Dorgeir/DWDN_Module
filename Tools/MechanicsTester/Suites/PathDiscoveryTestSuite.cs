using System;
using System.IO;

namespace DWDN_MechanicsTester.Suites
{
    /// <summary>
    /// Build-path discovery suite (issue #3): the module clone may live in any folder
    /// and be named anything; the game and dedicated-server folders are overridden via
    /// the BANNERLORD_DIR / BANNERLORD_SERVER_DIR environment variables.
    /// </summary>
    public static class PathDiscoveryTestSuite
    {
        public static TestSuiteResult Run()
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Path Discovery & Build Independence",
                Description = "Resolution of the mod root, game folder and dedicated server from an arbitrary clone location"
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();

            RunTest(suite, "Test_FindModRoot_AnyFolderName_WithSubModuleXml", () =>
            {
                string root = MakeTempTree(out string cloneDir);
                try
                {
                    // Clone with an arbitrary name (not DWDN_TRY), nested as deep as the real project
                    string deep = Path.Combine(cloneDir, "ModuleData", "scripts", "DWDN_Script");
                    Directory.CreateDirectory(deep);
                    string found = TestEngine.FindModRoot(deep) ?? "";
                    Assert.AreEqual(Path.GetFullPath(cloneDir), Path.GetFullPath(found),
                        "Module root is the ancestor containing SubModule.xml; the folder name does not matter");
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
                        "Without SubModule.xml in any ancestor no root is found");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindBannerlordDir_ModulesLayout_DetectsGame", () =>
            {
                string root = MakeTempTree(out string cloneDir);
                try
                {
                    // Clone inside <game>\Modules\<anything>: the game folder is one level above Modules
                    string gameDir = Path.Combine(root, "game");
                    string modulesDir = Path.Combine(gameDir, "Modules");
                    string modDir = Path.Combine(modulesDir, "DWDN_TRY");
                    Directory.CreateDirectory(Path.Combine(gameDir, "bin", "Win64_Shipping_Client"));
                    Directory.CreateDirectory(modDir);
                    File.WriteAllText(Path.Combine(modDir, "SubModule.xml"), "<Module />");

                    string found = TestEngine.FindBannerlordDir(modDir, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(gameDir), Path.GetFullPath(found),
                        "The game folder is detected from the Modules layout");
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
                        "BANNERLORD_DIR takes priority over walking up from the clone");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindServerBinDir_PrefersEnv_Then_SiblingOfGame", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_srv_" + Guid.NewGuid().ToString("N"));
                try
                {
                    // 1) Explicit BANNERLORD_SERVER_DIR
                    string envServer = Path.Combine(root, "custom_server");
                    string envServerBin = Path.Combine(envServer, "bin", "Win64_Shipping_Server");
                    Directory.CreateDirectory(envServerBin);
                    string viaEnv = TestEngine.FindServerBinDir(null, envServer) ?? "";
                    Assert.AreEqual(Path.GetFullPath(envServerBin), Path.GetFullPath(viaEnv),
                        "BANNERLORD_SERVER_DIR yields the dedicated server bin directly");

                    // 2) Folder adjacent to the game inside steamapps\common
                    string common = Path.Combine(root, "common");
                    string game = Path.Combine(common, "Mount & Blade II Bannerlord");
                    string serverBin = Path.Combine(common, "Mount & Blade II Dedicated Server", "bin", "Win64_Shipping_Server");
                    Directory.CreateDirectory(Path.Combine(game, "bin", "Win64_Shipping_Client"));
                    Directory.CreateDirectory(serverBin);
                    string viaSibling = TestEngine.FindServerBinDir(game, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(serverBin), Path.GetFullPath(viaSibling),
                        "Without the env var the server is found as a sibling of the game under common");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_SyncAllScript_HasParams_AndNoWildcardKill", () =>
            {
                string? modRoot = TestEngine.FindModRoot(AppDomain.CurrentDomain.BaseDirectory);
                if (modRoot == null)
                    Assert.Skip("sync_all.ps1 is unavailable (module root not found)");

                string scriptPath = Path.Combine(modRoot!, "sync_all.ps1");
                if (!File.Exists(scriptPath))
                    Assert.Skip($"sync_all.ps1 was not found at: {scriptPath}");

                string text = File.ReadAllText(scriptPath);
                Assert.IsTrue(text.Contains("param(", StringComparison.OrdinalIgnoreCase),
                    "sync_all.ps1 must accept its paths as parameters (param block)");
                Assert.IsFalse(text.Contains("\"*Bannerlord*\""),
                    "Killing processes with the wildcard \"*Bannerlord*\" is forbidden — exact names only");
                Assert.IsFalse(text.Contains("\"*DedicatedCustomServer*\""),
                    "Killing processes with the wildcard \"*DedicatedCustomServer*\" is forbidden — exact names only");
                Assert.IsTrue(text.Contains("DedicatedCustomServer.Starter") && text.Contains("Bannerlord.Native"),
                    "The kill list must contain the exact game/server process names");
                Assert.IsTrue(text.Contains("Read-Host") && text.Contains("Force"),
                    "Stopping processes requires confirmation (Read-Host) or an explicit -Force");
            });

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        /// <summary>Temp root containing a module clone of an arbitrary name (with SubModule.xml) inside.</summary>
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
