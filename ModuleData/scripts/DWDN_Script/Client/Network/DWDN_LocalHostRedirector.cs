#if !SERVER
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Diamond;

namespace DWDN_Script.Client.Network
{
    /// <summary>
    /// Opt-in client address redirect for joining a locally hosted DedicatedCustomServer
    /// when router port forwarding or NAT loopback is unavailable.
    /// Does nothing unless enabled via dwdn_local_host.txt or the "dwdn.localhost" console command.
    /// </summary>
    public static class DWDN_LocalHostRedirector
    {
        private static readonly FieldInfo CustomGameClientAddressField =
            typeof(LobbyGameStateCustomGameClient).GetField("_address", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo GameServerEntryAddressSetter =
            typeof(GameServerEntry).GetProperty("Address", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetSetMethod(true);

        private static readonly FieldInfo GameServerEntryAddressBackingField =
            typeof(GameServerEntry).GetField("<Address>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly ConditionalWeakTable<GameStateManager, object> RegisteredManagers =
            new ConditionalWeakTable<GameStateManager, object>();

        private static readonly ConditionalWeakTable<GameServerEntry, string> OriginalEntryAddresses =
            new ConditionalWeakTable<GameServerEntry, string>();

        private static readonly HashSet<string> LoggedListOverrides =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly StateListener ListenerInstance = new StateListener();

        private static bool _initialized;
        private static bool _startupNotified;
        private static bool _hasOverriddenServerEntries;
        private static string _overrideIp;

        public static string OverrideIp => _overrideIp;
        public static bool IsActive => !string.IsNullOrEmpty(_overrideIp);

        public static void Initialize()
        {
            if (!_initialized)
            {
                _initialized = true;
                ReloadFromConfigFile(logIfActive: true);
            }
            EnsureListenerAttached();
        }

        public static void NotifyStartupStatus()
        {
            if (_startupNotified || !IsActive)
                return;

            _startupNotified = true;
            try
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    $"[DWDN] LocalHost override active: -> {_overrideIp} (dwdn_local_host.txt). Disable: dwdn.localhost off",
                    Colors.Cyan));
            }
            catch
            {
            }
        }

        public static void ReloadFromConfigFile(bool logIfActive)
        {
            string loaded = DWDN_LocalHostConfig.LoadFromFile(DWDN_LocalHostConfig.DefaultConfigFilePath);
            _overrideIp = loaded;
            LoggedListOverrides.Clear();

            if (logIfActive && !string.IsNullOrEmpty(_overrideIp))
            {
                Debug.Print($"[DWDN] LocalHost override enabled from config ({DWDN_LocalHostConfig.DefaultConfigFilePath}): -> {_overrideIp}");
            }
        }

        public static void EnsureListenerAttached()
        {
            try
            {
                RegisterManagerIfNeeded(GameStateManager.Current);
                RegisterManagerIfNeeded(Game.Current?.GameStateManager);
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN] LocalHost EnsureListenerAttached error: " + ex.Message);
            }
        }

        public static void Tick()
        {
            if (GameNetwork.IsDedicatedServer)
                return;

            if (!IsActive && !_hasOverriddenServerEntries)
                return;

            EnsureListenerAttached();
            SyncCustomServerListEntries();
        }

        private static void RegisterManagerIfNeeded(GameStateManager manager)
        {
            if (manager == null)
                return;

            if (RegisteredManagers.TryGetValue(manager, out _))
                return;

            manager.RegisterListener(ListenerInstance);
            RegisteredManagers.Add(manager, new object());
        }

        private static void SyncCustomServerListEntries()
        {
            try
            {
                LobbyClient client = NetworkMain.GameClient;
                AvailableCustomGames available = client?.AvailableCustomGames;
                if (available?.CustomGameServerInfos == null)
                    return;

                foreach (GameServerEntry entry in available.CustomGameServerInfos)
                {
                    if (entry == null)
                        continue;

                    if (IsActive)
                    {
                        if (!string.IsNullOrEmpty(entry.Address) &&
                            !string.Equals(entry.Address, _overrideIp, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!OriginalEntryAddresses.TryGetValue(entry, out _))
                            {
                                OriginalEntryAddresses.Add(entry, entry.Address);
                            }

                            string orig = entry.Address;
                            if (TrySetServerEntryAddress(entry, _overrideIp))
                            {
                                _hasOverriddenServerEntries = true;
                                string logKey = $"{entry.Id}|{orig}|{_overrideIp}";
                                if (LoggedListOverrides.Add(logKey))
                                {
                                    Debug.Print($"[DWDN] LocalHost override active (server list '{entry.ServerName}'): {orig} -> {_overrideIp}");
                                }
                            }
                        }
                    }
                    else
                    {
                        if (OriginalEntryAddresses.TryGetValue(entry, out string originalAddress) &&
                            !string.IsNullOrEmpty(originalAddress) &&
                            !string.Equals(entry.Address, originalAddress, StringComparison.OrdinalIgnoreCase))
                        {
                            TrySetServerEntryAddress(entry, originalAddress);
                        }
                    }
                }

                if (!IsActive)
                {
                    _hasOverriddenServerEntries = false;
                }
            }
            catch
            {
                // Keep UI tick resilient if AvailableCustomGames is swapped concurrently.
            }
        }

        private static bool TrySetServerEntryAddress(GameServerEntry entry, string address)
        {
            if (entry == null || string.IsNullOrEmpty(address))
                return false;

            if (GameServerEntryAddressSetter != null)
            {
                GameServerEntryAddressSetter.Invoke(entry, new object[] { address });
                return true;
            }

            if (GameServerEntryAddressBackingField != null)
            {
                GameServerEntryAddressBackingField.SetValue(entry, address);
                return true;
            }

            return false;
        }

        private static void ApplyOverrideToCustomGameState(LobbyGameStateCustomGameClient customClient)
        {
            if (!IsActive || customClient == null)
                return;

            if (CustomGameClientAddressField == null)
            {
                Debug.Print("[DWDN] LocalHost override failed: LobbyGameStateCustomGameClient._address field not found.");
                return;
            }

            string orig = CustomGameClientAddressField.GetValue(customClient) as string;
            if (!string.Equals(orig, _overrideIp, StringComparison.OrdinalIgnoreCase))
            {
                CustomGameClientAddressField.SetValue(customClient, _overrideIp);
                Debug.Print($"[DWDN] LocalHost override active: {orig ?? "<null>"} -> {_overrideIp}");
                try
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        $"[DWDN] LocalHost override: {orig ?? "<null>"} -> {_overrideIp}",
                        Colors.Cyan));
                }
                catch
                {
                }
            }
            else
            {
                Debug.Print($"[DWDN] LocalHost override active: address already {_overrideIp}");
            }
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("localhost", "dwdn")]
        public static string HandleLocalHostCommand(List<string> args)
        {
            if (args == null || args.Count == 0)
            {
                return IsActive
                    ? $"DWDN LocalHost override is ACTIVE (-> {_overrideIp}). Config: {DWDN_LocalHostConfig.DefaultConfigFilePath}. Usage: dwdn.localhost [ip|off]"
                    : $"DWDN LocalHost override is OFF. Config: {DWDN_LocalHostConfig.DefaultConfigFilePath}. Usage: dwdn.localhost [ip|off]";
            }

            string arg = string.Join(" ", args).Trim();
            if (DWDN_LocalHostConfig.TryParseOverrideIp(arg, out string normalizedIp, out bool isExplicitDisable))
            {
                _overrideIp = normalizedIp;
                LoggedListOverrides.Clear();
                try
                {
                    DWDN_LocalHostConfig.SaveToFile(DWDN_LocalHostConfig.DefaultConfigFilePath, _overrideIp);
                }
                catch (Exception ex)
                {
                    Debug.Print("[DWDN] Failed to save dwdn_local_host.txt: " + ex.Message);
                }

                SyncCustomServerListEntries();
                Debug.Print($"[DWDN] LocalHost override set via console: -> {_overrideIp}");
                return $"DWDN LocalHost override enabled: -> {_overrideIp} (saved to {DWDN_LocalHostConfig.DefaultConfigFilePath}).";
            }

            if (isExplicitDisable)
            {
                _overrideIp = null;
                LoggedListOverrides.Clear();
                try
                {
                    DWDN_LocalHostConfig.SaveToFile(DWDN_LocalHostConfig.DefaultConfigFilePath, null);
                }
                catch (Exception ex)
                {
                    Debug.Print("[DWDN] Failed to remove dwdn_local_host.txt: " + ex.Message);
                }

                SyncCustomServerListEntries();
                Debug.Print("[DWDN] LocalHost override disabled via console.");
                return "DWDN LocalHost override disabled (normal server addresses restored).";
            }

            return $"Invalid IP '{arg}'. Usage: dwdn.localhost <ip> | dwdn.localhost off (example: dwdn.localhost 127.0.0.1)";
        }

        private sealed class StateListener : IGameStateManagerListener
        {
            public void OnCreateState(GameState gameState)
            {
            }

            public void OnPushState(GameState gameState, bool isTopGameState)
            {
                if (gameState is LobbyGameStateCustomGameClient customClient)
                {
                    ApplyOverrideToCustomGameState(customClient);
                }
            }

            public void OnPopState(GameState gameState)
            {
            }

            public void OnCleanStates()
            {
            }

            public void OnSavedGameLoadFinished()
            {
            }
        }
    }
}
#endif
