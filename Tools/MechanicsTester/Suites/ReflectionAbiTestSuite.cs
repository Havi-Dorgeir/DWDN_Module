using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace DWDN_MechanicsTester.Suites
{
    /// <summary>
    /// Engine ABI check: inspects TaleWorlds assemblies metadata-only (MetadataLoadContext),
    /// so the game DLLs are never executed, never loaded into the test process and the
    /// inspected folder set can change between runs without any global state.
    /// </summary>
    public static class ReflectionAbiTestSuite
    {
        public static TestSuiteResult Run(string clientBinDir, string serverBinDir, string modClientDll, string modServerDll)
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Engine ABI & Reflection Target Compatibility",
                Description = "Проверка существования вызываемых через рефлексию методов TaleWorlds на клиенте и сервере"
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();

            RunTest(suite, "Test_Client_Engine_Assemblies_Exist", () =>
            {
                Assert.IsTrue(Directory.Exists(clientBinDir), $"Клиентская директория bin не найдена: {clientBinDir}");
                string mbPath = Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.dll");
                string corePath = Path.Combine(clientBinDir, "TaleWorlds.Core.dll");
                string enginePath = Path.Combine(clientBinDir, "TaleWorlds.Engine.dll");

                Assert.IsTrue(File.Exists(mbPath), "TaleWorlds.MountAndBlade.dll должен существовать");
                Assert.IsTrue(File.Exists(corePath), "TaleWorlds.Core.dll должен существовать");
                Assert.IsTrue(File.Exists(enginePath), "TaleWorlds.Engine.dll должен существовать");
            });

            RunTest(suite, "Test_Server_Engine_Assemblies_Exist", () =>
            {
                // On a clean machine the dedicated server may be absent — that is not a mod breakage.
                if (!Directory.Exists(serverBinDir))
                    Assert.Skip($"Dedicated server is not installed (bin not found): {serverBinDir}");
                string mbServerPath = Path.Combine(serverBinDir, "TaleWorlds.MountAndBlade.dll");
                Assert.IsTrue(File.Exists(mbServerPath), "Серверный TaleWorlds.MountAndBlade.dll должен существовать");
            });

            RunTest(suite, "Test_DWDN_Compiled_DLLs_Presence", () =>
            {
                Assert.IsTrue(File.Exists(modClientDll), $"Клиентская сборка мода должна быть скомпилирована: {modClientDll}");
                Assert.IsTrue(File.Exists(modServerDll), $"Серверная сборка мода (.NET 8) должна присутствовать: {modServerDll}");
            });

            RunTest(suite, "Test_Reflection_Target_Agent_SetMaximumSpeedLimit", () =>
            {
                string mbPath = Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.dll");
                if (!File.Exists(mbPath)) return;

                using MetadataLoadContext ctx = CreateMetadataContext(clientBinDir, serverBinDir);
                Assembly asm = ctx.LoadFromAssemblyPath(Path.GetFullPath(mbPath));
                Type? agentType = asm.GetType("TaleWorlds.MountAndBlade.Agent");
                Assert.IsNotNull(agentType, "Тип TaleWorlds.MountAndBlade.Agent обязан существовать");

                MethodInfo? method = agentType!.GetMethod("SetMaximumSpeedLimit", BindingFlags.Public | BindingFlags.Instance);
                Assert.IsNotNull(method, "Метод Agent.SetMaximumSpeedLimit обязан присутствовать в сборке движка (для ограничения шага упряжного коня)");
            });

            RunTest(suite, "Test_Reflection_Target_Agent_SetActionChannel", () =>
            {
                string mbPath = Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.dll");
                if (!File.Exists(mbPath)) return;

                using MetadataLoadContext ctx = CreateMetadataContext(clientBinDir, serverBinDir);
                Assembly asm = ctx.LoadFromAssemblyPath(Path.GetFullPath(mbPath));
                Type? agentType = asm.GetType("TaleWorlds.MountAndBlade.Agent");
                Type? actionSetType = asm.GetType("TaleWorlds.MountAndBlade.MBActionSet");
                Assert.IsNotNull(agentType, "TaleWorlds.MountAndBlade.Agent must exist");
                Assert.IsNotNull(actionSetType, "TaleWorlds.MountAndBlade.MBActionSet must exist");

                Assert.IsNotNull(agentType!.GetMethod("SetActionChannel", BindingFlags.Public | BindingFlags.Instance),
                    "Agent.SetActionChannel must exist for direct minstrel lute animation");
                Assert.IsNotNull(agentType.GetMethod("GetCurrentAction", BindingFlags.Public | BindingFlags.Instance),
                    "Agent.GetCurrentAction must exist for lute animation state check");
                Assert.IsNotNull(actionSetType!.GetMethod("CheckActionAnimationClipExists", BindingFlags.Public | BindingFlags.Static),
                    "MBActionSet.CheckActionAnimationClipExists must exist");
            });

            RunTest(suite, "Test_Reflection_Target_GameNetwork_Methods", () =>
            {
                string mbPath = Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.dll");
                if (!File.Exists(mbPath)) return;

                using MetadataLoadContext ctx = CreateMetadataContext(clientBinDir, serverBinDir);
                Assembly asm = ctx.LoadFromAssemblyPath(Path.GetFullPath(mbPath));
                Type? gnType = asm.GetType("TaleWorlds.MountAndBlade.GameNetwork");
                Assert.IsNotNull(gnType, "Type TaleWorlds.MountAndBlade.GameNetwork must exist");

                // Проверяем ключевые свойства GameNetwork
                PropertyInfo? isClientProp = gnType!.GetProperty("IsClient", BindingFlags.Public | BindingFlags.Static);
                PropertyInfo? isServerProp = gnType.GetProperty("IsServer", BindingFlags.Public | BindingFlags.Static);
                Assert.IsNotNull(isClientProp, "Свойство GameNetwork.IsClient должно существовать");
                Assert.IsNotNull(isServerProp, "Свойство GameNetwork.IsServer должно существовать");
            });

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        /// <summary>
        /// Metadata-only reflection scope over the game folders plus the local .NET runtime
        /// assemblies. Game bin folders are listed first so their assemblies win simple-name
        /// collisions; nothing from these folders is ever executed.
        /// </summary>
        private static MetadataLoadContext CreateMetadataContext(string clientBinDir, string serverBinDir)
        {
            var candidates = new List<string>();
            if (Directory.Exists(clientBinDir)) candidates.AddRange(Directory.GetFiles(clientBinDir, "*.dll"));
            if (Directory.Exists(serverBinDir)) candidates.AddRange(Directory.GetFiles(serverBinDir, "*.dll"));
            candidates.AddRange(Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"));

            // PathAssemblyResolver must see each simple assembly name once; first occurrence wins.
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unique = new List<string>(candidates.Count);
            foreach (string dll in candidates)
            {
                if (seenNames.Add(Path.GetFileName(dll)))
                    unique.Add(dll);
            }
            return new MetadataLoadContext(new PathAssemblyResolver(unique));
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
