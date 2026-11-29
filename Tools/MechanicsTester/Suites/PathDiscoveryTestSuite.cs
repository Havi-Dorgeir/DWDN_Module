using System;
using System.IO;
using DwdnTools.Common;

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
                string root = Path.Combine(Path.GetTempPath(), "DWDN_paths_" + Guid.NewGuid().ToString("N"));
                string cloneDir = Path.Combine(root, "my-dwdn-clone");
                try
                {
                    // Clone with an arbitrary name (not DWDN_TRY), nested as deep as the real project
                    Directory.CreateDirectory(cloneDir);
                    File.WriteAllText(Path.Combine(cloneDir, "SubModule.xml"), "<Module />");
                    string deep = Path.Combine(cloneDir, "ModuleData", "scripts", "DWDN_Script");
                    Directory.CreateDirectory(deep);
                    string found = DwdnToolsPaths.FindModRoot(deep) ?? "";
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
                    Assert.IsNull(DwdnToolsPaths.FindModRoot(Path.Combine(root, "a", "b")),
                        "Without SubModule.xml in any ancestor no root is found");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindBannerlordDir_ModulesLayout_DetectsGame", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_paths_" + Guid.NewGuid().ToString("N"));
                try
                {
                    // Clone inside <game>\Modules\<anything>: the game folder is one level above Modules
                    string gameDir = Path.Combine(root, "game");
                    string modulesDir = Path.Combine(gameDir, "Modules");
                    string modDir = Path.Combine(modulesDir, "DWDN_TRY");
                    Directory.CreateDirectory(Path.Combine(gameDir, "bin", "Win64_Shipping_Client"));
                    Directory.CreateDirectory(modDir);
                    File.WriteAllText(Path.Combine(modDir, "SubModule.xml"), "<Module />");

                    string found = DwdnToolsPaths.FindBannerlordDir(modDir, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(gameDir), Path.GetFullPath(found),
                        "The game folder is detected from the Modules layout");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindBannerlordDir_EnvOverride_WinsOverWalkUp", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_paths_" + Guid.NewGuid().ToString("N"));
                try
                {
                    string cloneDir = Path.Combine(root, "my-dwdn-clone");
                    Directory.CreateDirectory(cloneDir);
                    File.WriteAllText(Path.Combine(cloneDir, "SubModule.xml"), "<Module />");
                    string envGame = Path.Combine(root, "other_game");
                    Directory.CreateDirectory(Path.Combine(envGame, "bin", "Win64_Shipping_Client"));

                    string found = DwdnToolsPaths.FindBannerlordDir(cloneDir, envGame) ?? "";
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
                    string viaEnv = DwdnToolsPaths.FindServerBinDir(null, envServer) ?? "";
                    Assert.AreEqual(Path.GetFullPath(envServerBin), Path.GetFullPath(viaEnv),
                        "BANNERLORD_SERVER_DIR yields the dedicated server bin directly");

                    // 2) Folder adjacent to the game inside steamapps\common
                    string common = Path.Combine(root, "common");
                    string game = Path.Combine(common, "Mount & Blade II Bannerlord");
                    string serverBin = Path.Combine(common, "Mount & Blade II Dedicated Server", "bin", "Win64_Shipping_Server");
                    Directory.CreateDirectory(Path.Combine(game, "bin", "Win64_Shipping_Client"));
                    Directory.CreateDirectory(serverBin);
                    string viaSibling = DwdnToolsPaths.FindServerBinDir(game, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(serverBin), Path.GetFullPath(viaSibling),
                        "Without the env var the server is found as a sibling of the game under common");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_FindNativeRoot_ModulesLayout_And_EnvOverride", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_native_" + Guid.NewGuid().ToString("N"));
                try
                {
                    // Modules layout of a real game installation
                    string game = Path.Combine(root, "game");
                    string modules = Path.Combine(game, "Modules");
                    string modDir = Path.Combine(modules, "DWDN_TRY");
                    Directory.CreateDirectory(modDir);
                    string native = Path.Combine(modules, "Native");
                    Directory.CreateDirectory(native);
                    string found = DwdnToolsPaths.FindNativeRoot(modDir, null) ?? "";
                    Assert.AreEqual(Path.GetFullPath(native), Path.GetFullPath(found),
                        "Native is found next to the module in its Modules folder");

                    // Clone outside the game: Native comes from BANNERLORD_DIR
                    string clone = Path.Combine(root, "clone");
                    Directory.CreateDirectory(clone);
                    string envGame = Path.Combine(root, "env_game");
                    string envNative = Path.Combine(envGame, "Modules", "Native");
                    Directory.CreateDirectory(envNative);
                    string viaEnv = DwdnToolsPaths.FindNativeRoot(clone, envGame) ?? "";
                    Assert.AreEqual(Path.GetFullPath(envNative), Path.GetFullPath(viaEnv),
                        "Outside a game installation Native is taken from BANNERLORD_DIR");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_ResolveToolOutputDir_NeverEscapesKnownRoots", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "DWDN_out_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                try
                {
                    string dir = DwdnToolsPaths.ResolveToolOutputDir(root, "SomeTool");
                    Assert.IsTrue(Path.IsPathRooted(dir), "Tool output must be an absolute path");
                    Assert.IsTrue(
                        dir.StartsWith(DwdnToolsPaths.BanAiRoot, StringComparison.OrdinalIgnoreCase)
                        || dir.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)
                        || dir.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase),
                        $"Tool output '{dir}' must live under banAImod, the module root or %TEMP%");
                    Assert.IsTrue(dir.EndsWith(Path.Combine("SomeTool", "output"), StringComparison.OrdinalIgnoreCase),
                        "Tool output must be <root>/Tools?/<tool>/output style layout");
                }
                finally { TryDelete(root); }
            });

            RunTest(suite, "Test_SyncAllScript_HasParams_AndNoWildcardKill", () =>
            {
                string? modRoot = DwdnToolsPaths.FindModRoot(AppDomain.CurrentDomain.BaseDirectory);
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

        private static void TryDelete(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
