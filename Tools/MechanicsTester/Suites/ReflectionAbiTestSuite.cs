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

            RunTest(suite, "Test_Reflection_Target_Minstrel_Native_APIs", () =>
            {
                using MetadataLoadContext ctx = CreateMetadataContext(clientBinDir, "");
                Assembly mbAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.dll")));
                Assembly engineAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(clientBinDir, "TaleWorlds.Engine.dll")));
                Assembly libraryAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(clientBinDir, "TaleWorlds.Library.dll")));

                Type intType = ctx.CoreAssembly.GetType("System.Int32", throwOnError: true)!;
                Type boolType = ctx.CoreAssembly.GetType("System.Boolean", throwOnError: true)!;
                Type stringType = ctx.CoreAssembly.GetType("System.String", throwOnError: true)!;
                Type vec3Type = libraryAsm.GetType("TaleWorlds.Library.Vec3", throwOnError: true)!;

                Type missionWeaponType = mbAsm.GetType("TaleWorlds.MountAndBlade.MissionWeapon", throwOnError: true)!;
                FieldInfo? usageIndex = missionWeaponType.GetField("CurrentUsageIndex", BindingFlags.Public | BindingFlags.Instance);
                Assert.IsTrue(usageIndex?.FieldType == intType, "MissionWeapon.CurrentUsageIndex must be a public Int32 field");

                Type soundEventType = engineAsm.GetType("TaleWorlds.Engine.SoundEvent", throwOnError: true)!;
                MethodInfo? getEventId = soundEventType.GetMethod("GetEventIdFromString", BindingFlags.Public | BindingFlags.Static,
                    binder: null, types: new[] { stringType }, modifiers: null);
                Assert.IsTrue(getEventId?.ReturnType == intType, "SoundEvent.GetEventIdFromString(String) must return Int32");

                Type missionType = mbAsm.GetType("TaleWorlds.MountAndBlade.Mission", throwOnError: true)!;
                Assert.IsNotNull(missionType.GetMethod("MakeSound", BindingFlags.Public | BindingFlags.Instance,
                    binder: null, types: new[] { intType, vec3Type, boolType, boolType, intType, intType }, modifiers: null),
                    "Mission.MakeSound must accept an event ID, position, two flags, and two agent indices");

                using MetadataLoadContext serverCtx = CreateMetadataContext("", serverBinDir);
                Assembly serverModAsm = serverCtx.LoadFromAssemblyPath(Path.GetFullPath(modServerDll));
                Assert.IsNotNull(serverModAsm.GetType("DWDN_Script.Common.Behaviors.DWDN_MinstrelBehavior"),
                    "DWDN_MinstrelBehavior must exist in DWDN_Script.Server.dll");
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

            RunTest(suite, "Test_Reflection_Target_LocalHostRedirector_Client_Targets", () =>
            {
                string mbPath = Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.dll");
                string corePath = Path.Combine(clientBinDir, "TaleWorlds.Core.dll");
                string libPath = Path.Combine(clientBinDir, "TaleWorlds.Library.dll");
                string diamondPath = Path.Combine(clientBinDir, "TaleWorlds.MountAndBlade.Diamond.dll");
                string mpClientDir = Path.GetFullPath(Path.Combine(clientBinDir, "..", "..", "Modules", "Multiplayer", "bin", "Win64_Shipping_Client"));
                string mpClientPath = Path.Combine(mpClientDir, "TaleWorlds.MountAndBlade.Multiplayer.dll");

                Assert.IsTrue(File.Exists(mpClientPath), $"Клиентская сборка Multiplayer должна существовать: {mpClientPath}");
                Assert.IsTrue(File.Exists(diamondPath), $"Сборка TaleWorlds.MountAndBlade.Diamond.dll должна существовать: {diamondPath}");

                using MetadataLoadContext ctx = CreateMetadataContext(clientBinDir, serverBinDir, mpClientDir);
                Assembly coreAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(corePath));
                Assembly libAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(libPath));
                Assembly mbAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(mbPath));
                Assembly dmAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(diamondPath));
                Assembly mpAsm = ctx.LoadFromAssemblyPath(mpClientPath);
                Assembly dwdnAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(modClientDll));

                Type? listenerType = coreAsm.GetType("TaleWorlds.Core.IGameStateManagerListener");
                Type? gsmType = coreAsm.GetType("TaleWorlds.Core.GameStateManager");
                Assert.IsNotNull(listenerType, "IGameStateManagerListener must exist");
                Assert.IsNotNull(listenerType!.GetMethod("OnPushState"), "IGameStateManagerListener.OnPushState must exist");
                Assert.IsNotNull(gsmType?.GetMethod("RegisterListener"), "GameStateManager.RegisterListener must exist");
                Assert.IsNotNull(gsmType?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static), "GameStateManager.Current must exist");

                Type? customClientType = mpAsm.GetType("TaleWorlds.MountAndBlade.LobbyGameStateCustomGameClient");
                Assert.IsNotNull(customClientType, "LobbyGameStateCustomGameClient must exist");
                FieldInfo? addrField = customClientType!.GetField("_address", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(addrField, "LobbyGameStateCustomGameClient._address field must exist");
                Assert.AreEqual("System.String", addrField!.FieldType.FullName, "_address must be String");

                Type? netMainType = mbAsm.GetType("TaleWorlds.MountAndBlade.NetworkMain");
                Assert.IsNotNull(netMainType?.GetProperty("GameClient", BindingFlags.Public | BindingFlags.Static), "NetworkMain.GameClient must exist");

                Type? lobbyClientType = dmAsm.GetType("TaleWorlds.MountAndBlade.Diamond.LobbyClient");
                Type? availType = dmAsm.GetType("TaleWorlds.MountAndBlade.Diamond.AvailableCustomGames");
                Type? entryType = dmAsm.GetType("TaleWorlds.MountAndBlade.Diamond.GameServerEntry");
                Assert.IsNotNull(lobbyClientType?.GetProperty("AvailableCustomGames"), "LobbyClient.AvailableCustomGames must exist");
                Assert.IsNotNull(availType?.GetProperty("CustomGameServerInfos"), "AvailableCustomGames.CustomGameServerInfos must exist");
                PropertyInfo? entryAddrProp = entryType?.GetProperty("Address");
                Assert.IsNotNull(entryAddrProp, "GameServerEntry.Address must exist");
                bool hasSetterOrBacking = entryAddrProp!.GetSetMethod(true) != null ||
                                          entryType!.GetField("<Address>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic) != null;
                Assert.IsTrue(hasSetterOrBacking, "GameServerEntry.Address must have a non-public setter or backing field");

                Type? clfType = libAsm.GetType("TaleWorlds.Library.CommandLineFunctionality");
                Assert.IsNotNull(clfType?.GetNestedType("CommandLineArgumentFunction"), "CommandLineArgumentFunction must exist");

                Type? redirectorType = dwdnAsm.GetType("DWDN_Script.Client.Network.DWDN_LocalHostRedirector");
                Assert.IsNotNull(redirectorType, "DWDN_LocalHostRedirector must be compiled into DWDN_Script.dll");
                MethodInfo? cmdMethod = redirectorType!.GetMethod("HandleLocalHostCommand", BindingFlags.Public | BindingFlags.Static);
                Assert.IsNotNull(cmdMethod, "DWDN_LocalHostRedirector.HandleLocalHostCommand must exist");
            });

            RunTest(suite, "Test_LocalHostConfig_Parse_And_RoundTrip", () =>
            {
                Assert.IsTrue(DWDN_Script.Client.Network.DWDN_LocalHostConfig.TryParseOverrideIp("\uFEFF  127.0.0.1 # local test\n", out string ip1, out bool off1), "IP with BOM and comment must parse");
                Assert.AreEqual("127.0.0.1", ip1, "Parsed IP must match 127.0.0.1");
                Assert.IsFalse(off1, "IP input must not set off flag");

                Assert.IsTrue(DWDN_Script.Client.Network.DWDN_LocalHostConfig.TryParseOverrideIp("on", out string ipOn, out bool offOn), "'on' keyword must parse");
                Assert.AreEqual("127.0.0.1", ipOn, "'on' keyword must default to 127.0.0.1");
                Assert.IsFalse(offOn, "'on' keyword must not set off flag");

                Assert.IsFalse(DWDN_Script.Client.Network.DWDN_LocalHostConfig.TryParseOverrideIp("off", out _, out bool off2), "'off' keyword must disable override");
                Assert.IsTrue(off2, "'off' keyword must set off flag");

                Assert.IsFalse(DWDN_Script.Client.Network.DWDN_LocalHostConfig.TryParseOverrideIp("not-an-ip", out _, out bool off3), "Invalid IP must fail parsing");
                Assert.IsFalse(off3, "Invalid IP must not set off flag");

                string tempFile = Path.Combine(Path.GetTempPath(), $"dwdn_localhost_test_{Guid.NewGuid():N}.txt");
                try
                {
                    DWDN_Script.Client.Network.DWDN_LocalHostConfig.SaveToFile(tempFile, "127.0.0.1");
                    Assert.AreEqual("127.0.0.1", DWDN_Script.Client.Network.DWDN_LocalHostConfig.LoadFromFile(tempFile), "Round-tripped override IP must match");

                    DWDN_Script.Client.Network.DWDN_LocalHostConfig.SaveToFile(tempFile, null);
                    Assert.IsFalse(File.Exists(tempFile), "SaveToFile(null) must remove override config file");
                }
                finally
                {
                    if (File.Exists(tempFile)) File.Delete(tempFile);
                }
            });

            RunTest(suite, "Test_Reflection_Target_PeerPerksCapacityGuard_ClientAndServer", () =>
            {
                foreach ((string label, string binDir, string modDll) in new[]
                {
                    ("Client", clientBinDir, modClientDll),
                    ("Server", serverBinDir, modServerDll)
                })
                {
                    string mbPath = Path.Combine(binDir, "TaleWorlds.MountAndBlade.dll");
                    Assert.IsTrue(File.Exists(mbPath), $"{label} TaleWorlds.MountAndBlade.dll must exist: {mbPath}");
                    Assert.IsTrue(File.Exists(modDll), $"{label} DWDN DLL must exist: {modDll}");

                    using MetadataLoadContext ctx = label == "Client"
                        ? CreateMetadataContext(clientBinDir, "")
                        : CreateMetadataContext("", serverBinDir);

                    Assembly mbAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(mbPath));
                    Assembly modAsm = ctx.LoadFromAssemblyPath(Path.GetFullPath(modDll));

                    Type? peerType = mbAsm.GetType("TaleWorlds.MountAndBlade.MissionPeer");
                    Assert.IsNotNull(peerType, $"{label} MissionPeer must exist");
                    FieldInfo? perksField = peerType!.GetField("_perks", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.IsNotNull(perksField, $"{label} MissionPeer._perks field must exist");
                    Assert.IsTrue(perksField!.FieldType.Name.StartsWith("MBList", StringComparison.Ordinal), $"{label} MissionPeer._perks must be MBList`1");

                    Type? ncType = mbAsm.GetType("TaleWorlds.MountAndBlade.NetworkCommunicator");
                    Assert.IsNotNull(ncType, $"{label} NetworkCommunicator must exist");
                    EventInfo? compAdded = ncType!.GetEvent("OnPeerComponentAdded", BindingFlags.Public | BindingFlags.Static);
                    Assert.IsNotNull(compAdded, $"{label} NetworkCommunicator.OnPeerComponentAdded static event must exist");

                    Type? guardType = modAsm.GetType("DWDN_Script.Common.Network.DWDN_PeerPerksCapacityGuard");
                    Assert.IsNotNull(guardType, $"{label} DWDN_PeerPerksCapacityGuard must be compiled into {Path.GetFileName(modDll)}");
                    Assert.IsNotNull(guardType!.GetMethod("Install", BindingFlags.Public | BindingFlags.Static), $"{label} DWDN_PeerPerksCapacityGuard.Install must exist");
                    Assert.IsNotNull(guardType.GetMethod("EnsureMissionPeerPerks", BindingFlags.Public | BindingFlags.Static), $"{label} DWDN_PeerPerksCapacityGuard.EnsureMissionPeerPerks must exist");
                }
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
        private static MetadataLoadContext CreateMetadataContext(string clientBinDir, string serverBinDir, string? extraDir = null)
        {
            var candidates = new List<string>();
            if (Directory.Exists(clientBinDir)) candidates.AddRange(Directory.GetFiles(clientBinDir, "*.dll"));
            if (!string.IsNullOrEmpty(extraDir) && Directory.Exists(extraDir)) candidates.AddRange(Directory.GetFiles(extraDir, "*.dll"));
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
