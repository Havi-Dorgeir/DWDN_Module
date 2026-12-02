using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Common.Minstrel;
using DWDN_Script.Common.Network;
#if !SERVER
using DWDN_Script.Client.Audio;
using DWDN_Script.Client.Behaviors;
#endif

namespace DWDN_Script.Common.Behaviors
{
    /// <summary>
    /// Shared client-server MissionBehavior for the Minstrel class:
    /// - Zero combat buffs (never modifies AgentDrivenProperties or conflicts with DWDN_BannerAuraBehavior).
    /// - Enforces lute-in-hand & alive validity; stops music and animation immediately on weapon switch or death.
    /// - Server-side 24 notes/sec rate-limiter and 35m proximity filtering (supports offline/local host missions too).
    /// - Client-side (#if !SERVER) direct upper-body lute animation via Agent.SetActionChannel(1, ...).
    /// </summary>
    public class DWDN_MinstrelBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static DWDN_MinstrelBehavior Instance { get; private set; }

        private sealed class ServerMinstrelState
        {
            public int AgentIndex;
            public DWDN_MinstrelPlayMode Mode;
            public int TrackIndex;
            public string TrackId = string.Empty;
            public int Program = DWDN_MinstrelConstants.DefaultLuteProgram;
            public float StartMissionTime;
            public readonly DWDN_MinstrelRateLimiter RateLimiter = new DWDN_MinstrelRateLimiter();
            public readonly HashSet<int> SyncedPeerIndices = new HashSet<int>();
        }

#if !SERVER
        private sealed class ClientMinstrelState
        {
            public int AgentIndex;
            public DWDN_MinstrelPlayMode Mode;
            public int TrackIndex;
            public string TrackId = string.Empty;
            public int Program = DWDN_MinstrelConstants.DefaultLuteProgram;
            public string CustomTitle = string.Empty;
            public float LastActivityTime;
        }
#endif

        private readonly Dictionary<int, ServerMinstrelState> _serverStates = new Dictionary<int, ServerMinstrelState>();
        private readonly List<int> _staleAgentIds = new List<int>(8);
        private readonly List<DWDN_MinstrelNoteEvent> _acceptedNotesScratch = new List<DWDN_MinstrelNoteEvent>(DWDN_MinstrelConstants.MaxNotesPerBatch);
        private float _proximitySyncTimer;
        private bool _handlersRegistered;

#if !SERVER
        private static readonly string[] LuteActionNames = new[]
        {
            "act_play_oud_stand",
            "act_play_guitar_play_loop",
            "act_play_guitar_play",
            "act_play_guitar_idle"
        };
        private static ActionIndexCache[] _cachedLuteActions;

        private readonly Dictionary<int, ClientMinstrelState> _clientStates = new Dictionary<int, ClientMinstrelState>();
        private readonly HashSet<int> _animatedAgentIndices = new HashSet<int>();
        private readonly DWDN_MinstrelNoteBatcher _outgoingBatcher = new DWDN_MinstrelNoteBatcher();
        private readonly List<DWDN_MinstrelNoteEvent> _outgoingBatchScratch = new List<DWDN_MinstrelNoteEvent>(DWDN_MinstrelConstants.MaxNotesPerBatch);

        private DWDN_MinstrelAudioBehavior _audioBehavior;
        private bool _audioEventsSubscribed;

        // Local player state exposed to UI/Input
        private int _selectedBuiltinTrackIndex;
        private int _octaveShift;
        private bool _keyboardModeActive;
        private string _lastStatusError = string.Empty;
        private string _localCustomTitle = string.Empty;

        public static bool IsLocalKeyboardPlayActive =>
            Instance != null && Instance._keyboardModeActive;

        public int SelectedBuiltinTrackIndex => _selectedBuiltinTrackIndex;
        public int OctaveShift => _octaveShift;
        public bool IsKeyboardModeActive => _keyboardModeActive;
        public string LastStatusError => _lastStatusError;
        public string LocalCustomTitle => _localCustomTitle;
#endif

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Instance = this;
            RegisterNetworkHandlers();
        }

        public override void EarlyStart()
        {
            base.EarlyStart();
            Instance = this;
            RegisterNetworkHandlers();
        }

        public override void AfterStart()
        {
            base.AfterStart();
            Instance = this;
            RegisterNetworkHandlers();
#if !SERVER
            EnsureAudioBehaviorHooked();
#endif
        }

        public override void OnClearScene()
        {
            base.OnClearScene();
            ResetState();
        }

        protected override void OnEndMission()
        {
            UnregisterNetworkHandlers();
            ResetState();
            if (Instance == this) Instance = null;
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            UnregisterNetworkHandlers();
            ResetState();
            if (Instance == this) Instance = null;
            base.OnRemoveBehavior();
        }

        public override void OnEarlyAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            base.OnEarlyAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
            if (affectedAgent != null)
            {
                HandleAgentStoppedOrRemoved(affectedAgent);
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
            if (affectedAgent != null)
            {
                HandleAgentStoppedOrRemoved(affectedAgent);
            }
        }

        public override void OnAgentDeleted(Agent affectedAgent)
        {
            base.OnAgentDeleted(affectedAgent);
            if (affectedAgent != null)
            {
                HandleAgentStoppedOrRemoved(affectedAgent);
            }
        }

        private void ResetState()
        {
            _serverStates.Clear();
            _staleAgentIds.Clear();
            _proximitySyncTimer = 0f;

#if !SERVER
            UnhookAudioBehavior();
            _clientStates.Clear();
            _animatedAgentIndices.Clear();
            _outgoingBatcher.Clear();
            _keyboardModeActive = false;
            _lastStatusError = string.Empty;
            _localCustomTitle = string.Empty;
#endif
        }

        private void HandleAgentStoppedOrRemoved(Agent agent)
        {
            if (agent == null) return;
            int idx = agent.Index;

            if (GameNetwork.IsServer || !GameNetwork.IsMultiplayer)
            {
                if (_serverStates.ContainsKey(idx))
                {
                    StopServerAgent(idx, broadcastToSyncedPeers: GameNetwork.IsServer);
                }
            }

#if !SERVER
            if (!GameNetwork.IsDedicatedServer)
            {
                if (agent == Agent.Main)
                {
                    _keyboardModeActive = false;
                    _outgoingBatcher.Clear();
                }
                StopClientAgentVisualAndAudio(agent, idx);
            }
#endif
        }

        public static bool IsAgentValidToPlay(Agent agent)
        {
            if (agent == null || !agent.IsActive() || !agent.IsHuman)
            {
                return false;
            }
            if (agent.Health <= 0f || agent.State != AgentState.Active)
            {
                return false;
            }

            string primaryId = GetWieldedItemId(agent, agent.GetPrimaryWieldedItemIndex());
            string offhandId = GetWieldedItemId(agent, agent.GetOffhandWieldedItemIndex());
            bool usingOtherObj = agent.CurrentlyUsedGameObject != null;

            return DWDN_MinstrelStateValidator.CanPlayLute(
                isAlive: true,
                isHuman: true,
                primaryItemId: primaryId,
                offhandItemId: offhandId,
                isUsingOtherObject: usingOtherObj);
        }

        private static string GetWieldedItemId(Agent agent, EquipmentIndex slot)
        {
            if (agent == null || agent.Equipment == null || slot == EquipmentIndex.None)
            {
                return string.Empty;
            }

            try
            {
                MissionWeapon weapon = agent.Equipment[slot];
                if (!weapon.IsEmpty && weapon.Item != null)
                {
                    return weapon.Item.StringId ?? string.Empty;
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (Mission == null || Mission.CurrentState != Mission.State.Continuing)
            {
                return;
            }

            RegisterNetworkHandlers();

            if (GameNetwork.IsServer || !GameNetwork.IsMultiplayer)
            {
                TickServerValidationAndProximity(dt);
            }

#if !SERVER
            if (!GameNetwork.IsDedicatedServer)
            {
                EnsureAudioBehaviorHooked();
                TickClientLocalAndAnimations();
            }
#endif
        }

        // =========================================================================
        // NETWORK REGISTRATION
        // =========================================================================

        private void RegisterNetworkHandlers()
        {
            if (_handlersRegistered) return;

            if (GameNetwork.IsServer)
            {
                DWDN_NetworkHelper.RegisterClientMessageHandler<RequestMinstrelTrackMessage>(HandleClientTrackRequest);
                DWDN_NetworkHelper.RegisterClientMessageHandler<RequestMinstrelNoteBatchMessage>(HandleClientNoteBatch);
                _handlersRegistered = true;
                Debug.Print("[DWDN Minstrel] Server message handlers registered.");
            }
            else if (GameNetwork.IsClient)
            {
#if !SERVER
                DWDN_NetworkHelper.RegisterServerMessageHandler<SyncMinstrelTrackMessage>(HandleServerSyncTrack);
                DWDN_NetworkHelper.RegisterServerMessageHandler<SyncMinstrelNoteBatchMessage>(HandleServerSyncNoteBatch);
                _handlersRegistered = true;
                Debug.Print("[DWDN Minstrel] Client message handlers registered.");
#endif
            }
        }

        private void UnregisterNetworkHandlers()
        {
            if (!_handlersRegistered) return;

            if (GameNetwork.IsServer)
            {
                DWDN_NetworkHelper.UnregisterClientMessageHandler<RequestMinstrelTrackMessage>(HandleClientTrackRequest);
                DWDN_NetworkHelper.UnregisterClientMessageHandler<RequestMinstrelNoteBatchMessage>(HandleClientNoteBatch);
            }
            else if (GameNetwork.IsClient)
            {
#if !SERVER
                DWDN_NetworkHelper.UnregisterServerMessageHandler<SyncMinstrelTrackMessage>(HandleServerSyncTrack);
                DWDN_NetworkHelper.UnregisterServerMessageHandler<SyncMinstrelNoteBatchMessage>(HandleServerSyncNoteBatch);
#endif
            }
            _handlersRegistered = false;
        }

        // =========================================================================
        // SERVER LOGIC (RATE-LIMITER + 35M RADIUS SYNC)
        // =========================================================================

        private bool HandleClientTrackRequest(NetworkCommunicator peer, RequestMinstrelTrackMessage msg)
        {
            if (peer == null || msg == null) return true;
            if (Mission == null || Mission.CurrentState != Mission.State.Continuing) return true;

            Agent agent = peer.ControlledAgent;
            DWDN_MinstrelPlayMode mode = msg.PlayMode <= (byte)DWDN_MinstrelPlayMode.Keyboard
                ? (DWDN_MinstrelPlayMode)msg.PlayMode
                : DWDN_MinstrelPlayMode.Stopped;

            if (mode == DWDN_MinstrelPlayMode.Stopped)
            {
                if (agent != null)
                {
                    StopServerAgent(agent.Index, broadcastToSyncedPeers: true);
                }
                return true;
            }

            if (!IsAgentValidToPlay(agent))
            {
                if (agent != null)
                {
                    StopServerAgent(agent.Index, broadcastToSyncedPeers: true);
                }
                SendSyncTrackToPeer(peer, agent?.Index ?? -1, DWDN_MinstrelPlayMode.Stopped, -1, "", DWDN_MinstrelConstants.DefaultLuteProgram, 0);
                return true;
            }

            SetServerAgentState(
                agent,
                mode,
                msg.TrackIndex,
                msg.TrackId ?? string.Empty,
                DWDN_MinstrelRateLimiter.Clamp7Bit(msg.Program),
                senderPeerToSkip: peer);

            return true;
        }

        private bool HandleClientNoteBatch(NetworkCommunicator peer, RequestMinstrelNoteBatchMessage msg)
        {
            if (peer == null || msg == null || msg.Notes == null || msg.Notes.Count == 0) return true;
            if (Mission == null || Mission.CurrentState != Mission.State.Continuing) return true;

            Agent agent = peer.ControlledAgent;
            if (!IsAgentValidToPlay(agent))
            {
                if (agent != null)
                {
                    StopServerAgent(agent.Index, broadcastToSyncedPeers: true);
                }
                SendSyncTrackToPeer(peer, agent?.Index ?? -1, DWDN_MinstrelPlayMode.Stopped, -1, "", DWDN_MinstrelConstants.DefaultLuteProgram, 0);
                return true;
            }

            ServerMinstrelState state;
            if (!_serverStates.TryGetValue(agent.Index, out state))
            {
                state = SetServerAgentState(
                    agent,
                    DWDN_MinstrelPlayMode.Keyboard,
                    -1,
                    string.Empty,
                    DWDN_MinstrelRateLimiter.Clamp7Bit(msg.Program),
                    senderPeerToSkip: peer);
            }
            else if (state.Mode == DWDN_MinstrelPlayMode.Stopped || state.Mode == DWDN_MinstrelPlayMode.BuiltinTrack)
            {
                state.Mode = DWDN_MinstrelPlayMode.Keyboard;
                state.TrackIndex = -1;
                state.TrackId = string.Empty;
                state.StartMissionTime = Mission.CurrentTime;
            }

            int clampedProg = DWDN_MinstrelRateLimiter.Clamp7Bit(msg.Program);
            state.Program = clampedProg;

            int dropped;
            if (state.RateLimiter.TryFilterBatch(Mission.CurrentTime, msg.Notes, _acceptedNotesScratch, out dropped))
            {
                BroadcastNoteBatchInRadius(agent, clampedProg, _acceptedNotesScratch, senderPeerToSkip: peer);
            }

            return true;
        }

        private ServerMinstrelState SetServerAgentState(
            Agent agent,
            DWDN_MinstrelPlayMode mode,
            int trackIndex,
            string trackId,
            int program,
            NetworkCommunicator senderPeerToSkip)
        {
            ServerMinstrelState state;
            if (!_serverStates.TryGetValue(agent.Index, out state))
            {
                state = new ServerMinstrelState { AgentIndex = agent.Index };
                _serverStates[agent.Index] = state;
            }

            state.Mode = mode;
            state.TrackIndex = Math.Max(-1, Math.Min(DWDN_MinstrelConstants.MaxTrackIndex, trackIndex));
            state.TrackId = trackId ?? string.Empty;
            state.Program = DWDN_MinstrelRateLimiter.Clamp7Bit(program);
            state.StartMissionTime = Mission.CurrentTime;
            state.RateLimiter.Reset();

            if (GameNetwork.IsServer && GameNetwork.NetworkPeers != null)
            {
                Vec3 origin = agent.Position;
                for (int i = 0; i < GameNetwork.NetworkPeers.Count; i++)
                {
                    NetworkCommunicator peer = GameNetwork.NetworkPeers[i];
                    if (peer == null || !peer.IsConnectionActive || peer.IsServerPeer || peer == senderPeerToSkip)
                    {
                        continue;
                    }

                    if (IsPeerWithinHearableRadius(peer, origin, DWDN_MinstrelConstants.HearableRadiusSq))
                    {
                        state.SyncedPeerIndices.Add(peer.Index);
                        SendSyncTrackToPeer(peer, agent.Index, state.Mode, state.TrackIndex, state.TrackId, state.Program, 0);
                    }
                    else if (state.SyncedPeerIndices.Remove(peer.Index))
                    {
                        SendSyncTrackToPeer(peer, agent.Index, DWDN_MinstrelPlayMode.Stopped, -1, "", state.Program, 0);
                    }
                }
            }

            return state;
        }

        private void StopServerAgent(int agentIndex, bool broadcastToSyncedPeers)
        {
            ServerMinstrelState state;
            if (!_serverStates.TryGetValue(agentIndex, out state))
            {
                return;
            }

            if (broadcastToSyncedPeers && GameNetwork.IsServer && GameNetwork.NetworkPeers != null)
            {
                for (int i = 0; i < GameNetwork.NetworkPeers.Count; i++)
                {
                    NetworkCommunicator peer = GameNetwork.NetworkPeers[i];
                    if (peer == null || !peer.IsConnectionActive || peer.IsServerPeer) continue;
                    if (state.SyncedPeerIndices.Contains(peer.Index))
                    {
                        SendSyncTrackToPeer(peer, agentIndex, DWDN_MinstrelPlayMode.Stopped, -1, "", DWDN_MinstrelConstants.DefaultLuteProgram, 0);
                    }
                }
            }

            state.SyncedPeerIndices.Clear();
            _serverStates.Remove(agentIndex);
        }

        private void TickServerValidationAndProximity(float dt)
        {
            if (_serverStates.Count == 0) return;

            _staleAgentIds.Clear();
            foreach (var kv in _serverStates)
            {
                Agent agent = FindAgentByIndex(kv.Key);
                if (!IsAgentValidToPlay(agent))
                {
                    _staleAgentIds.Add(kv.Key);
                }
            }

            for (int i = 0; i < _staleAgentIds.Count; i++)
            {
                StopServerAgent(_staleAgentIds[i], broadcastToSyncedPeers: GameNetwork.IsServer);
            }

            if (!GameNetwork.IsServer || GameNetwork.NetworkPeers == null || _serverStates.Count == 0)
            {
                return;
            }

            _proximitySyncTimer += dt;
            if (_proximitySyncTimer < 0.5f)
            {
                return;
            }
            _proximitySyncTimer = 0f;

            float now = Mission.CurrentTime;
            foreach (var kv in _serverStates)
            {
                ServerMinstrelState state = kv.Value;
                Agent bard = FindAgentByIndex(state.AgentIndex);
                if (bard == null) continue;

                Vec3 bardPos = bard.Position;
                int elapsedMs = Math.Max(0, Math.Min(DWDN_MinstrelConstants.MaxElapsedMs, (int)((now - state.StartMissionTime) * 1000f)));

                for (int i = 0; i < GameNetwork.NetworkPeers.Count; i++)
                {
                    NetworkCommunicator peer = GameNetwork.NetworkPeers[i];
                    if (peer == null || !peer.IsConnectionActive || peer.IsServerPeer) continue;
                    if (peer.ControlledAgent == bard) continue;

                    bool currentlySynced = state.SyncedPeerIndices.Contains(peer.Index);
                    if (!currentlySynced)
                    {
                        if (IsPeerWithinHearableRadius(peer, bardPos, DWDN_MinstrelConstants.HearableRadiusSq))
                        {
                            state.SyncedPeerIndices.Add(peer.Index);
                            SendSyncTrackToPeer(peer, state.AgentIndex, state.Mode, state.TrackIndex, state.TrackId, state.Program, elapsedMs);
                        }
                    }
                    else
                    {
                        if (!IsPeerWithinHearableRadius(peer, bardPos, DWDN_MinstrelConstants.HysteresisExitRadiusSq))
                        {
                            state.SyncedPeerIndices.Remove(peer.Index);
                            SendSyncTrackToPeer(peer, state.AgentIndex, DWDN_MinstrelPlayMode.Stopped, -1, "", state.Program, 0);
                        }
                    }
                }
            }
        }

        private static bool IsPeerWithinHearableRadius(NetworkCommunicator peer, Vec3 origin, float radiusSq)
        {
            if (peer == null || !peer.IsConnectionActive) return false;
            Agent listener = peer.ControlledAgent;
            if (listener == null || !listener.IsActive()) return false;
            return listener.Position.DistanceSquared(origin) <= radiusSq;
        }

        private void BroadcastNoteBatchInRadius(
            Agent bard,
            int program,
            IReadOnlyList<DWDN_MinstrelNoteEvent> notes,
            NetworkCommunicator senderPeerToSkip)
        {
            if (!GameNetwork.IsServer || GameNetwork.NetworkPeers == null || bard == null || notes == null || notes.Count == 0)
            {
                return;
            }

            Vec3 origin = bard.Position;
            for (int i = 0; i < GameNetwork.NetworkPeers.Count; i++)
            {
                NetworkCommunicator peer = GameNetwork.NetworkPeers[i];
                if (peer == null || !peer.IsConnectionActive || peer.IsServerPeer || peer == senderPeerToSkip)
                {
                    continue;
                }

                if (IsPeerWithinHearableRadius(peer, origin, DWDN_MinstrelConstants.HearableRadiusSq))
                {
                    GameNetwork.BeginModuleEventAsServer(peer);
                    GameNetwork.WriteMessage(new SyncMinstrelNoteBatchMessage(bard.Index, program, notes));
                    GameNetwork.EndModuleEventAsServer();
                }
            }
        }

        private static void SendSyncTrackToPeer(
            NetworkCommunicator peer,
            int agentIndex,
            DWDN_MinstrelPlayMode mode,
            int trackIndex,
            string trackId,
            int program,
            int elapsedMs)
        {
            if (peer == null || !peer.IsConnectionActive || !GameNetwork.IsServer) return;
            GameNetwork.BeginModuleEventAsServer(peer);
            GameNetwork.WriteMessage(new SyncMinstrelTrackMessage(agentIndex, mode, trackIndex, trackId, program, elapsedMs));
            GameNetwork.EndModuleEventAsServer();
        }

        private Agent FindAgentByIndex(int agentIndex)
        {
            if (agentIndex < 0 || Mission == null || Mission.Agents == null) return null;
            for (int i = 0; i < Mission.Agents.Count; i++)
            {
                Agent a = Mission.Agents[i];
                if (a != null && a.Index == agentIndex)
                {
                    return a;
                }
            }
            return null;
        }

#if !SERVER
        // =========================================================================
        // CLIENT LOGIC, LOCAL CONTROLS, BATCH STREAMING & DIRECT AGENT ANIMATION
        // =========================================================================

        public bool IsLocalPlayerHoldingLute => IsAgentValidToPlay(Agent.Main);

        public DWDN_MinstrelPlayMode GetLocalPlayMode()
        {
            Agent main = Agent.Main;
            if (main == null) return DWDN_MinstrelPlayMode.Stopped;
            ClientMinstrelState state;
            return _clientStates.TryGetValue(main.Index, out state) ? state.Mode : DWDN_MinstrelPlayMode.Stopped;
        }

        public string GetLocalStatusLabel()
        {
            Agent main = Agent.Main;
            if (main == null || !IsAgentValidToPlay(main))
            {
                return string.Empty;
            }

            if (_keyboardModeActive)
            {
                return string.Format("Клавиатура (Окт. {0:+#;-#;0}, {1})",
                    _octaveShift, DWDN_MinstrelKeyboardMap.FormatOctaveRange(_octaveShift));
            }

            ClientMinstrelState state;
            if (_clientStates.TryGetValue(main.Index, out state) && state.Mode != DWDN_MinstrelPlayMode.Stopped)
            {
                if (state.Mode == DWDN_MinstrelPlayMode.BuiltinTrack)
                {
                    var playlist = _audioBehavior?.Playlist;
                    var track = playlist?.GetTrackOrDefault(state.TrackId);
                    return "Играет: " + (track?.Title ?? state.TrackId);
                }
                if (state.Mode == DWDN_MinstrelPlayMode.CustomMidi)
                {
                    return "Свой MIDI: " + (string.IsNullOrEmpty(state.CustomTitle) ? "Custom" : state.CustomTitle);
                }
            }

            return "Лютня готова";
        }

        public IReadOnlyList<DWDN_MinstrelTrackInfo> GetBuiltinTracks()
        {
            EnsureAudioBehaviorHooked();
            return _audioBehavior?.Playlist?.Tracks ?? (IReadOnlyList<DWDN_MinstrelTrackInfo>)Array.Empty<DWDN_MinstrelTrackInfo>();
        }

        public string GetAudioModuleRoot()
        {
            EnsureAudioBehaviorHooked();
            return _audioBehavior?.ModuleRoot ?? string.Empty;
        }

        public void ClearStatusError()
        {
            _lastStatusError = string.Empty;
        }

        public void TogglePlayOrStopBuiltin()
        {
            if (!IsLocalPlayerHoldingLute) return;
            DWDN_MinstrelPlayMode mode = GetLocalPlayMode();
            if (mode == DWDN_MinstrelPlayMode.BuiltinTrack || mode == DWDN_MinstrelPlayMode.CustomMidi)
            {
                StopLocalPlayback();
            }
            else
            {
                PlayBuiltinTrackByIndex(_selectedBuiltinTrackIndex);
            }
        }

        public void PlayNextBuiltinTrack()
        {
            if (!IsLocalPlayerHoldingLute) return;
            var tracks = GetBuiltinTracks();
            if (tracks.Count == 0)
            {
                _lastStatusError = "Встроенный плейлист не найден.";
                return;
            }

            int next = (_selectedBuiltinTrackIndex + 1) % tracks.Count;
            PlayBuiltinTrackByIndex(next);
        }

        public void PlayBuiltinTrackByIndex(int index)
        {
            Agent main = Agent.Main;
            if (!IsAgentValidToPlay(main)) return;
            EnsureAudioBehaviorHooked();

            var tracks = GetBuiltinTracks();
            if (tracks.Count == 0)
            {
                _lastStatusError = "Встроенные треки недоступны.";
                return;
            }

            if (index < 0 || index >= tracks.Count) index = 0;
            _selectedBuiltinTrackIndex = index;
            DWDN_MinstrelTrackInfo track = tracks[index];

            _keyboardModeActive = false;
            _outgoingBatcher.Clear();
            _lastStatusError = string.Empty;
            _localCustomTitle = string.Empty;

            SetClientState(main.Index, DWDN_MinstrelPlayMode.BuiltinTrack, index, track.Id, track.Program, string.Empty);

            if (_audioBehavior != null)
            {
                if (!_audioBehavior.StartBuiltinTrack(main.Index, main.Position, index, track.Id, 0.0))
                {
                    _lastStatusError = "Аудиодвижок FluidSynth недоступен.";
                }
            }

            SendTrackControlToAuthority(main, DWDN_MinstrelPlayMode.BuiltinTrack, index, track.Id, track.Program);
        }

        public bool PlayCustomMidiFile(string filePath)
        {
            Agent main = Agent.Main;
            if (!IsAgentValidToPlay(main)) return false;
            EnsureAudioBehaviorHooked();

            DWDN_CustomMidiLoadResult loaded = DWDN_MinstrelCustomMidiCatalog.TryLoadTrack(
                filePath,
                DWDN_MinstrelConstants.DefaultLuteProgram,
                loop: false);

            if (!loaded.Success || loaded.Track == null)
            {
                _lastStatusError = loaded.ErrorMessage;
                DisplayLocalMessage("[Менестрель] " + _lastStatusError, Colors.Red);
                return false;
            }

            _keyboardModeActive = false;
            _outgoingBatcher.Clear();
            _lastStatusError = string.Empty;
            _localCustomTitle = loaded.Track.Title;

            SetClientState(main.Index, DWDN_MinstrelPlayMode.CustomMidi, -1, string.Empty, loaded.Track.Program, loaded.Track.Title);

            if (_audioBehavior != null)
            {
                if (!_audioBehavior.StartCustomTrack(main.Index, main.Position, loaded.Track, tapEventsForNetwork: true))
                {
                    _lastStatusError = "Не удалось запустить воспроизведение MIDI через FluidSynth.";
                }
            }

            SendTrackControlToAuthority(main, DWDN_MinstrelPlayMode.CustomMidi, -1, string.Empty, loaded.Track.Program);
            return true;
        }

        public void SetKeyboardMode(bool enabled)
        {
            Agent main = Agent.Main;
            if (enabled && !IsAgentValidToPlay(main))
            {
                enabled = false;
            }

            if (_keyboardModeActive == enabled) return;

            if (!enabled)
            {
                _keyboardModeActive = false;
                if (main != null)
                {
                    StopLocalPlayback();
                }
                else
                {
                    _outgoingBatcher.Clear();
                }
                return;
            }

            _keyboardModeActive = true;
            _lastStatusError = string.Empty;
            _localCustomTitle = string.Empty;
            _outgoingBatcher.Clear();

            SetClientState(main.Index, DWDN_MinstrelPlayMode.Keyboard, -1, string.Empty, DWDN_MinstrelConstants.DefaultLuteProgram, string.Empty);
            _audioBehavior?.StartStreamSource(main.Index, main.Position, DWDN_MinstrelConstants.DefaultLuteProgram);
            SendTrackControlToAuthority(main, DWDN_MinstrelPlayMode.Keyboard, -1, string.Empty, DWDN_MinstrelConstants.DefaultLuteProgram);
        }

        public void ToggleKeyboardMode()
        {
            SetKeyboardMode(!_keyboardModeActive);
        }

        public void ShiftOctave(int delta)
        {
            _octaveShift = DWDN_MinstrelKeyboardMap.ClampOctaveShift(_octaveShift + delta);
        }

        public void PlayKeyboardNote(byte midiNote, byte velocity)
        {
            Agent main = Agent.Main;
            if (!_keyboardModeActive || !IsAgentValidToPlay(main)) return;
            EnsureAudioBehaviorHooked();

            int prog = DWDN_MinstrelConstants.DefaultLuteProgram;
            _audioBehavior?.PlayLocalStreamNote(main.Index, main.Position, prog, midiNote, velocity);
            _outgoingBatcher.EnqueueNote(Mission.CurrentTime, prog, midiNote, velocity);
        }

        public void StopLocalPlayback()
        {
            Agent main = Agent.Main;
            _keyboardModeActive = false;
            _localCustomTitle = string.Empty;

            if (main != null)
            {
                FlushOutgoingBatch(main, force: true);
                StopClientAgentVisualAndAudio(main, main.Index);
                SendTrackControlToAuthority(main, DWDN_MinstrelPlayMode.Stopped, -1, string.Empty, DWDN_MinstrelConstants.DefaultLuteProgram);
            }
            else
            {
                _outgoingBatcher.Clear();
            }
        }

        private void SendTrackControlToAuthority(
            Agent main,
            DWDN_MinstrelPlayMode mode,
            int trackIndex,
            string trackId,
            int program)
        {
            if (GameNetwork.IsClient)
            {
                GameNetwork.BeginModuleEventAsClient();
                GameNetwork.WriteMessage(new RequestMinstrelTrackMessage(mode, trackIndex, trackId, program));
                GameNetwork.EndModuleEventAsClient();
            }
            else if (GameNetwork.IsServer && main != null)
            {
                if (mode == DWDN_MinstrelPlayMode.Stopped)
                {
                    StopServerAgent(main.Index, broadcastToSyncedPeers: true);
                }
                else
                {
                    SetServerAgentState(main, mode, trackIndex, trackId, program, senderPeerToSkip: GameNetwork.MyPeer);
                }
            }
        }

        private void FlushOutgoingBatch(Agent main, bool force)
        {
            if (main == null || Mission == null) return;

            int prog;
            while (_outgoingBatcher.FlushIfReady(Mission.CurrentTime, force, _outgoingBatchScratch, out prog))
            {
                if (_outgoingBatchScratch.Count == 0) break;

                if (GameNetwork.IsClient)
                {
                    GameNetwork.BeginModuleEventAsClient();
                    GameNetwork.WriteMessage(new RequestMinstrelNoteBatchMessage(prog, _outgoingBatchScratch));
                    GameNetwork.EndModuleEventAsClient();
                }
                else if (GameNetwork.IsServer)
                {
                    ServerMinstrelState state;
                    if (_serverStates.TryGetValue(main.Index, out state))
                    {
                        int dropped;
                        if (state.RateLimiter.TryFilterBatch(Mission.CurrentTime, _outgoingBatchScratch, _acceptedNotesScratch, out dropped))
                        {
                            BroadcastNoteBatchInRadius(main, prog, _acceptedNotesScratch, senderPeerToSkip: GameNetwork.MyPeer);
                        }
                    }
                }

                if (!force) break;
            }
        }

        private void HandleServerSyncTrack(SyncMinstrelTrackMessage msg)
        {
            if (msg == null || Mission == null) return;

            DWDN_MinstrelPlayMode mode = msg.PlayMode <= (byte)DWDN_MinstrelPlayMode.Keyboard
                ? (DWDN_MinstrelPlayMode)msg.PlayMode
                : DWDN_MinstrelPlayMode.Stopped;

            Agent agent = FindAgentByIndex(msg.AgentIndex);
            if (mode == DWDN_MinstrelPlayMode.Stopped)
            {
                if (agent == Agent.Main)
                {
                    _keyboardModeActive = false;
                    _outgoingBatcher.Clear();
                }
                StopClientAgentVisualAndAudio(agent, msg.AgentIndex);
                return;
            }

            if (agent == null || !IsAgentValidToPlay(agent))
            {
                return;
            }

            SetClientState(msg.AgentIndex, mode, msg.TrackIndex, msg.TrackId, msg.Program, string.Empty);

            EnsureAudioBehaviorHooked();
            if (_audioBehavior != null)
            {
                if (mode == DWDN_MinstrelPlayMode.BuiltinTrack)
                {
                    _audioBehavior.StartBuiltinTrack(msg.AgentIndex, agent.Position, msg.TrackIndex, msg.TrackId, msg.ElapsedMs / 1000.0);
                }
                else
                {
                    _audioBehavior.StartStreamSource(msg.AgentIndex, agent.Position, msg.Program);
                }
            }
        }

        private void HandleServerSyncNoteBatch(SyncMinstrelNoteBatchMessage msg)
        {
            if (msg == null || msg.Notes == null || msg.Notes.Count == 0 || Mission == null) return;

            Agent main = Agent.Main;
            if (main != null && msg.AgentIndex == main.Index)
            {
                return;
            }

            Agent bard = FindAgentByIndex(msg.AgentIndex);
            if (bard == null || !IsAgentValidToPlay(bard))
            {
                return;
            }

            ClientMinstrelState state;
            if (!_clientStates.TryGetValue(msg.AgentIndex, out state))
            {
                state = SetClientState(msg.AgentIndex, DWDN_MinstrelPlayMode.Keyboard, -1, string.Empty, msg.Program, string.Empty);
            }
            else
            {
                state.Program = msg.Program;
                state.LastActivityTime = Mission.CurrentTime;
            }

            EnsureAudioBehaviorHooked();
            _audioBehavior?.EnqueueRemoteNoteBatch(msg.AgentIndex, bard.Position, msg.Program, msg.Notes);
        }

        private ClientMinstrelState SetClientState(
            int agentIndex,
            DWDN_MinstrelPlayMode mode,
            int trackIndex,
            string trackId,
            int program,
            string customTitle)
        {
            ClientMinstrelState state;
            if (!_clientStates.TryGetValue(agentIndex, out state))
            {
                state = new ClientMinstrelState { AgentIndex = agentIndex };
                _clientStates[agentIndex] = state;
            }

            state.Mode = mode;
            state.TrackIndex = trackIndex;
            state.TrackId = trackId ?? string.Empty;
            state.Program = program;
            state.CustomTitle = customTitle ?? string.Empty;
            state.LastActivityTime = Mission != null ? Mission.CurrentTime : 0f;
            return state;
        }

        private void TickClientLocalAndAnimations()
        {
            Agent main = Agent.Main;
            if (_keyboardModeActive && !IsAgentValidToPlay(main))
            {
                _keyboardModeActive = false;
                _outgoingBatcher.Clear();
            }

            if (main != null && _outgoingBatcher.PendingCount > 0)
            {
                FlushOutgoingBatch(main, force: false);
            }

            if (_clientStates.Count == 0 && _animatedAgentIndices.Count == 0)
            {
                return;
            }

            _staleAgentIds.Clear();
            foreach (var kv in _clientStates)
            {
                Agent agent = FindAgentByIndex(kv.Key);
                if (kv.Value.Mode == DWDN_MinstrelPlayMode.Stopped || !IsAgentValidToPlay(agent))
                {
                    _staleAgentIds.Add(kv.Key);
                }
                else
                {
                    ApplyLutePlayingAnimation(agent);
                }
            }

            for (int i = 0; i < _staleAgentIds.Count; i++)
            {
                int id = _staleAgentIds[i];
                Agent agent = FindAgentByIndex(id);
                if (agent != null && agent == main)
                {
                    _keyboardModeActive = false;
                    _outgoingBatcher.Clear();
                    SendTrackControlToAuthority(main, DWDN_MinstrelPlayMode.Stopped, -1, string.Empty, DWDN_MinstrelConstants.DefaultLuteProgram);
                }
                StopClientAgentVisualAndAudio(agent, id);
            }
        }

        private void ApplyLutePlayingAnimation(Agent agent)
        {
            if (agent == null || !agent.IsActive() || agent.Health <= 0f) return;

            ActionIndexCache playAction = ResolveLuteActionForAgent(agent);
            if (playAction.Index < 0) return;

            ActionIndexCache current = agent.GetCurrentAction(1);
            if (current != playAction)
            {
                agent.SetActionChannel(
                    1,
                    in playAction,
                    false,
                    (AnimFlags)0,
                    0f,
                    1f,
                    -0.2f,
                    0.4f,
                    0f,
                    false,
                    -0.2f,
                    0,
                    true);
            }

            _animatedAgentIndices.Add(agent.Index);
        }

        private void StopClientAgentVisualAndAudio(Agent agent, int agentIndex)
        {
            _clientStates.Remove(agentIndex);
            _audioBehavior?.StopMinstrelSource(agentIndex);

            if (_animatedAgentIndices.Remove(agentIndex))
            {
                if (agent != null && agent.IsActive() && agent.Health > 0f)
                {
                    ActionIndexCache none = ActionIndexCache.act_none;
                    agent.SetActionChannel(1, in none, true, (AnimFlags)0);
                }
            }
        }

        private static ActionIndexCache ResolveLuteActionForAgent(Agent agent)
        {
            if (_cachedLuteActions == null)
            {
                _cachedLuteActions = new ActionIndexCache[LuteActionNames.Length];
                for (int i = 0; i < LuteActionNames.Length; i++)
                {
                    _cachedLuteActions[i] = ActionIndexCache.Create(LuteActionNames[i]);
                }
            }

            MBActionSet actionSet = agent.ActionSet;
            if (!actionSet.IsValid) return ActionIndexCache.act_none;

            for (int i = 0; i < _cachedLuteActions.Length; i++)
            {
                ActionIndexCache candidate = _cachedLuteActions[i];
                if (candidate.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(actionSet, in candidate))
                {
                    return candidate;
                }
            }

            return ActionIndexCache.act_none;
        }

        private void EnsureAudioBehaviorHooked()
        {
            if (_audioBehavior == null && Mission != null)
            {
                _audioBehavior = Mission.GetMissionBehavior<DWDN_MinstrelAudioBehavior>();
            }

            if (_audioBehavior != null && !_audioEventsSubscribed)
            {
                _audioBehavior.OnTappedLocalMidiNote += HandleTappedLocalMidiNote;
                _audioBehavior.OnTrackCompleted += HandleAudioTrackCompleted;
                _audioEventsSubscribed = true;
            }
        }

        private void UnhookAudioBehavior()
        {
            if (_audioBehavior != null && _audioEventsSubscribed)
            {
                _audioBehavior.OnTappedLocalMidiNote -= HandleTappedLocalMidiNote;
                _audioBehavior.OnTrackCompleted -= HandleAudioTrackCompleted;
            }
            _audioEventsSubscribed = false;
            _audioBehavior = null;
        }

        private void HandleTappedLocalMidiNote(int sourceId, int program, byte note, byte velocity)
        {
            Agent main = Agent.Main;
            if (main == null || sourceId != main.Index || Mission == null) return;
            _outgoingBatcher.EnqueueNote(Mission.CurrentTime, program, note, velocity);
        }

        private void HandleAudioTrackCompleted(int sourceId)
        {
            Agent main = Agent.Main;
            if (main != null && sourceId == main.Index)
            {
                ClientMinstrelState state;
                if (_clientStates.TryGetValue(main.Index, out state) && state.Mode == DWDN_MinstrelPlayMode.CustomMidi)
                {
                    StopLocalPlayback();
                }
            }
        }

        private static void DisplayLocalMessage(string text, Color color)
        {
            try
            {
                InformationManager.DisplayMessage(new InformationMessage(text, color));
            }
            catch
            {
            }
        }
#endif
    }
}
