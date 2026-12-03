using System;
using System.Collections.Generic;
using System.IO;
using BuiltinPlaylist = DWDN_Script.Common.Minstrel.DWDN_MinstrelPlaylist;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Common.Minstrel;
using DWDN_Script.Common.Network;
#if !SERVER
using DWDN_Script.Client.Audio;
using DWDN_Script.Client.Behaviors;
using BuiltinTrackInfo = DWDN_Script.Common.Minstrel.DWDN_MinstrelTrackInfo;
#endif

namespace DWDN_Script.Common.Behaviors
{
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
            public DWDN_InstrumentProfile Profile;
            public double TrackDurationSeconds;
            public double AccumulatedPlaySeconds;
            public double LastResumeMissionTime;
            public bool IsPaused;

            public double ElapsedAt(double now) => DWDN_MinstrelLogic.ComputeElapsedSeconds(
                AccumulatedPlaySeconds, LastResumeMissionTime, now, IsPaused);
            public readonly DWDN_MinstrelRateLimiter RateLimiter = new DWDN_MinstrelRateLimiter();
#if !SERVER
            public bool HostSynced;
#endif
            public readonly HashSet<NetworkCommunicator> SyncedPeers = new HashSet<NetworkCommunicator>();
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
            public DWDN_InstrumentProfile Profile;
            public double DurationSeconds;
            public double AccumulatedSeconds;
            public double LastResumeTime;
            public bool IsPaused;
            public double LastNoteDue;
            public Agent PosedAgent;
            public readonly Queue<(double Due, DWDN_MinstrelNoteEvent Note)> PendingNotes =
                new Queue<(double, DWDN_MinstrelNoteEvent)>();

            public double ElapsedAt(double now) => DWDN_MinstrelLogic.ComputeElapsedSeconds(
                AccumulatedSeconds, LastResumeTime, now, IsPaused);
        }
#endif

        private const string DamageStopTrackId = "damage";
        private readonly HashSet<Agent> _healthTrackedAgents = new HashSet<Agent>();
        private readonly Dictionary<int, ServerMinstrelState> _serverStates = new Dictionary<int, ServerMinstrelState>();
        private readonly List<int> _staleAgentIds = new List<int>(8);
        private readonly List<DWDN_MinstrelNoteEvent> _acceptedNotesScratch = new List<DWDN_MinstrelNoteEvent>(DWDN_MinstrelConstants.MaxNotesPerBatch);
        private readonly List<int> _completedAgentIds = new List<int>();
        private string _moduleRoot;
        private BuiltinPlaylist _playlist;
        private BuiltinPlaylist Playlist =>
            _playlist ?? (_playlist = BuiltinPlaylist.LoadFromModuleRoot(
                _moduleRoot ?? (_moduleRoot = ResolveModuleRoot())));
        private float _proximitySyncTimer;
        private bool _handlersRegistered;

#if !SERVER
        private readonly Dictionary<int, ClientMinstrelState> _clientStates = new Dictionary<int, ClientMinstrelState>();
        private readonly Dictionary<Agent, DWDN_LuteVisualController> _clientLutes = new Dictionary<Agent, DWDN_LuteVisualController>();
        private readonly Dictionary<Agent, DWDN_HornVisualController> _clientHorns = new Dictionary<Agent, DWDN_HornVisualController>();
        private readonly HashSet<Agent> _clientVisualAgents = new HashSet<Agent>();
        private readonly List<Agent> _missingClientVisualAgents = new List<Agent>();
        private readonly DWDN_MinstrelNoteBatcher _outgoingBatcher = new DWDN_MinstrelNoteBatcher();
        private readonly List<DWDN_MinstrelNoteEvent> _outgoingBatchScratch = new List<DWDN_MinstrelNoteEvent>(DWDN_MinstrelConstants.MaxNotesPerBatch);

        private const double StreamNoteBufferSeconds = 0.5;
        private DWDN_Instrument3DSoundPlayer _soundPlayer;
        private DWDN_Instrument3DSoundPlayer SoundPlayer =>
            _soundPlayer ?? (_soundPlayer = new DWDN_Instrument3DSoundPlayer());
        private readonly List<DWDN_MinstrelNoteEvent> _dueNotes = new List<DWDN_MinstrelNoteEvent>();
        private readonly List<DWDN_SelectedNote> _selectedNotes = new List<DWDN_SelectedNote>();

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

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            base.OnAgentBuild(agent, banner);
            if (agent != null && agent.IsHuman && _healthTrackedAgents.Add(agent))
                agent.OnAgentHealthChanged += OnMinstrelHealthChanged;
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

        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon,
            bool isBlocked, bool isSiegeEngineHit, in Blow blow, in AttackCollisionData collisionData,
            float damagedHp, float hitDistance, float shotDifficulty)
        {
            base.OnScoreHit(affectedAgent, affectorAgent, attackerWeapon, isBlocked, isSiegeEngineHit,
                in blow, in collisionData, damagedHp, hitDistance, shotDifficulty);
            if (damagedHp > 0f)
                InterruptPlaybackForDamage(affectedAgent);
        }

        private void OnMinstrelHealthChanged(Agent agent, float oldHealth, float newHealth)
        {
            if (newHealth < oldHealth)
                InterruptPlaybackForDamage(agent);
        }

        private void InterruptPlaybackForDamage(Agent agent)
        {
            if (agent == null)
                return;

            if (GameNetwork.IsServer || !GameNetwork.IsMultiplayer)
                StopServerAgent(agent.Index, broadcastToSyncedPeers: GameNetwork.IsServer, damagedAgent: agent);

#if !SERVER
            if (!GameNetwork.IsDedicatedServer)
                InterruptClientPlayback(agent.Index, agent);
#endif
        }

#if !SERVER
        private void InterruptClientPlayback(int agentIndex, Agent agent)
        {
            if (Agent.Main?.Index == agentIndex)
                ClearLocalPlaybackState();
            StopClientAgentAudio(agentIndex);
            InterruptClientLute(agent);
            UpdateClientHorn(agent, interrupted: true);
        }

        private void InterruptClientLute(Agent agent)
        {
            if (agent == null || !_clientLutes.TryGetValue(agent, out var lute))
                return;

            if (!agent.IsActive() || agent.Health <= 0f ||
                agent.GetPrimaryWieldedItemIndex() != lute.Slot)
            {
                RemoveClientLute(agent);
                return;
            }

            var weapon = agent.WieldedWeapon;
            if (weapon.IsEmpty || weapon.Item?.StringId != DWDN_MinstrelConstants.LuteItemId)
                RemoveClientLute(agent);
            else
                lute.Interrupt(weapon.CurrentUsageIndex);
        }
#endif

        private void ResetState()
        {
            foreach (var agent in _healthTrackedAgents)
                agent.OnAgentHealthChanged -= OnMinstrelHealthChanged;
            _healthTrackedAgents.Clear();
            _serverStates.Clear();
            _staleAgentIds.Clear();
            _proximitySyncTimer = 0f;

#if !SERVER
            _soundPlayer?.StopAll();
            _soundPlayer = null;
            foreach (var state in _clientStates.Values)
                ClearClientPose(state);
            _clientStates.Clear();
            foreach (var lute in _clientLutes.Values)
                lute.Reset();
            _clientLutes.Clear();
            foreach (var horn in _clientHorns.Values)
                horn.Reset();
            _clientHorns.Clear();
            _clientVisualAgents.Clear();
            _missingClientVisualAgents.Clear();
            _outgoingBatcher.Clear();
            _keyboardModeActive = false;
            _lastStatusError = string.Empty;
            _localCustomTitle = string.Empty;
#endif
        }

        private void HandleAgentStoppedOrRemoved(Agent agent)
        {
            if (agent == null) return;
            if (_healthTrackedAgents.Remove(agent))
                agent.OnAgentHealthChanged -= OnMinstrelHealthChanged;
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
                RemoveClientLute(agent);
                RemoveClientHorn(agent);
                if (agent == Agent.Main)
                {
                    _keyboardModeActive = false;
                    _outgoingBatcher.Clear();
                }
                StopClientAgentAudio(idx);
            }
#endif
        }

        public static bool IsAgentValidToPlay(Agent agent)
        {
            return TryGetInstrumentProfile(agent, false, out _);
        }

        public static bool TryGetActiveInstrumentInPlayMode(Agent agent, out DWDN_InstrumentProfile profile)
        {
            return TryGetInstrumentProfile(agent, true, out profile);
        }

        private static bool TryGetInstrumentProfile(Agent agent, bool requirePlayMode, out DWDN_InstrumentProfile profile)
        {
            profile = null;
            return CanUseInstrument(agent) &&
                (TryGetWieldedProfile(agent, agent.GetPrimaryWieldedItemIndex(), requirePlayMode, out profile) ||
                 TryGetWieldedProfile(agent, agent.GetOffhandWieldedItemIndex(), requirePlayMode, out profile));
        }

        public static bool IsLuteInInstrumentMode(Agent agent) => TryGetActiveInstrumentInPlayMode(agent, out _);

        private static bool CanUseInstrument(Agent agent)
        {
            return agent != null && agent.IsActive() && agent.IsHuman && agent.Health > 0f &&
                agent.State == AgentState.Active && agent.CurrentlyUsedGameObject == null;
        }

        private static bool TryGetWieldedProfile(Agent agent, EquipmentIndex slot, bool requirePlayMode,
            out DWDN_InstrumentProfile profile)
        {
            profile = null;
            if (slot == EquipmentIndex.None || agent.Equipment == null)
                return false;

            MissionWeapon weapon = agent.Equipment[slot];
            return !weapon.IsEmpty && (!requirePlayMode || weapon.CurrentUsageIndex == 1) &&
                DWDN_InstrumentProfiles.TryGetByItemId(weapon.Item?.StringId, out profile);
        }

        private static string ResolveModuleRoot()
        {
            var directory = new DirectoryInfo(Path.GetDirectoryName(typeof(DWDN_MinstrelBehavior).Assembly.Location));
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "SubModule.xml")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            return Path.Combine(SubModule.GetGameBasePath(), "Modules", "DWDN_TRY");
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
                TickClientPlayback(dt);
                TickClientInstrumentVisuals();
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
        // SERVER LOGIC
        // =========================================================================

        private bool HandleClientTrackRequest(NetworkCommunicator peer, RequestMinstrelTrackMessage msg)
        {
            if (peer != null && msg != null && Mission?.CurrentState == Mission.State.Continuing)
            {
                Agent agent = peer.ControlledAgent;
                if (agent != null && !ApplyTrackRequest(agent, msg, peer))
                    SendTrackToPeer(peer, CreateStopMessage(agent.Index));
            }
            return true;
        }

        private bool ApplyTrackRequest(Agent agent, RequestMinstrelTrackMessage msg, NetworkCommunicator sender)
        {
            var mode = (DWDN_MinstrelPlayMode)msg.PlayMode;
            if (mode == DWDN_MinstrelPlayMode.Stopped)
            {
                StopServerAgent(agent.Index, broadcastToSyncedPeers: true);
                return true;
            }

            if (mode > DWDN_MinstrelPlayMode.Keyboard ||
                !TryGetActiveInstrumentInPlayMode(agent, out var profile) || profile.ItemId != msg.InstrumentItemId)
            {
                StopServerAgent(agent.Index, broadcastToSyncedPeers: true);
                return false;
            }

            _serverStates.TryGetValue(agent.Index, out var state);
            if (msg.IsPauseUpdate)
            {
                if (state == null || state.Mode != mode || state.Profile != profile || state.TrackId != msg.TrackId ||
                    (mode != DWDN_MinstrelPlayMode.BuiltinTrack && mode != DWDN_MinstrelPlayMode.CustomMidi))
                    return false;

                if (state.IsPaused == msg.IsPaused)
                    return true;

                state.AccumulatedPlaySeconds = state.ElapsedAt(Mission.CurrentTime);
                state.LastResumeMissionTime = Mission.CurrentTime;
                state.IsPaused = msg.IsPaused;
                SyncNearbyPeers(agent, state, sender, updateExisting: true, pauseUpdate: true);
                return true;
            }

            var track = mode == DWDN_MinstrelPlayMode.BuiltinTrack
                ? Playlist.FindTrack(profile, msg.TrackIndex, msg.TrackId)
                : null;
            if (mode == DWDN_MinstrelPlayMode.BuiltinTrack && track == null)
                return false;

            if (state == null)
            {
                state = new ServerMinstrelState { AgentIndex = agent.Index };
                _serverStates.Add(agent.Index, state);
            }

            state.Mode = mode;
            state.TrackIndex = msg.TrackIndex;
            state.TrackId = track?.Id ?? string.Empty;
            state.Program = DWDN_MinstrelRateLimiter.Clamp7Bit(msg.Program);
            state.Profile = profile;
            state.TrackDurationSeconds = track?.DurationSeconds ?? 0;
            state.AccumulatedPlaySeconds = 0;
            state.LastResumeMissionTime = Mission.CurrentTime;
            state.IsPaused = false;
            SyncNearbyPeers(agent, state, sender, updateExisting: true);
            return true;
        }

        private bool HandleClientNoteBatch(NetworkCommunicator peer, RequestMinstrelNoteBatchMessage msg)
        {
            if (peer?.ControlledAgent != null && msg?.Notes != null && Mission?.CurrentState == Mission.State.Continuing)
                AcceptNoteBatch(peer.ControlledAgent, msg.Program, msg.Notes);
            return true;
        }

        private void AcceptNoteBatch(Agent bard, int program, IReadOnlyList<DWDN_MinstrelNoteEvent> notes)
        {
            if (!_serverStates.TryGetValue(bard.Index, out var state) || state.IsPaused ||
                (state.Mode != DWDN_MinstrelPlayMode.Keyboard && state.Mode != DWDN_MinstrelPlayMode.CustomMidi) ||
                !TryGetActiveInstrumentInPlayMode(bard, out var profile) || state.Profile != profile ||
                !state.RateLimiter.TryFilterBatch(Mission.CurrentTime, notes, _acceptedNotesScratch, out _))
                return;

            var radii = state.Profile.GetEffectiveHearRadius(bard.Character?.StringId);
            var msg = new SyncMinstrelNoteBatchMessage(bard.Index, DWDN_MinstrelRateLimiter.Clamp7Bit(program), _acceptedNotesScratch);
            foreach (var peer in state.SyncedPeers)
            {
                if (!IsPeerWithinHearableRadius(peer, bard.Position, radii.ExitRadiusMeters))
                    continue;

                GameNetwork.BeginModuleEventAsServer(peer);
                GameNetwork.WriteMessage(msg);
                GameNetwork.EndModuleEventAsServer();
            }
#if !SERVER
            if (state.HostSynced && IsAgentWithinHearableRadius(Agent.Main, bard.Position, radii.ExitRadiusMeters))
                HandleServerSyncNoteBatch(msg);
#endif
        }

        private void StopServerAgent(int agentIndex, bool broadcastToSyncedPeers, Agent damagedAgent = null)
        {
            if (!_serverStates.TryGetValue(agentIndex, out var state))
                return;

            _serverStates.Remove(agentIndex);
            if (broadcastToSyncedPeers && GameNetwork.IsServer)
            {
                var msg = CreateStopMessage(agentIndex, interruptedByDamage: damagedAgent != null);
                foreach (var peer in state.SyncedPeers)
                    SendTrackToPeer(peer, msg);

                var owner = damagedAgent?.MissionPeer?.GetNetworkPeer();
                if (owner != null && !owner.IsServerPeer && !state.SyncedPeers.Contains(owner))
                    SendTrackToPeer(owner, msg);
#if !SERVER
                if (state.HostSynced && damagedAgent == null)
                    HandleServerSyncTrack(msg);
#endif
            }
        }

        private void TickServerValidationAndProximity(float dt)
        {
            _staleAgentIds.Clear();
            _completedAgentIds.Clear();
            foreach (var state in _serverStates.Values)
            {
                Agent bard = FindAgentByIndex(state.AgentIndex);
                if (!TryGetActiveInstrumentInPlayMode(bard, out var profile) || profile != state.Profile)
                    _staleAgentIds.Add(state.AgentIndex);
                else if (!state.IsPaused && DWDN_MinstrelLogic.ShouldAutoStopOnServer(
                    state.ElapsedAt(Mission.CurrentTime), state.TrackDurationSeconds))
                    _completedAgentIds.Add(state.AgentIndex);
            }

            foreach (int id in _staleAgentIds)
                StopServerAgent(id, broadcastToSyncedPeers: GameNetwork.IsServer);
            foreach (int id in _completedAgentIds)
                StopServerAgent(id, broadcastToSyncedPeers: false);

            _proximitySyncTimer += dt;
            if (!GameNetwork.IsServer || _proximitySyncTimer < 0.5f)
                return;
            _proximitySyncTimer = 0f;

            foreach (var state in _serverStates.Values)
            {
                Agent bard = FindAgentByIndex(state.AgentIndex);
                if (bard != null)
                    SyncNearbyPeers(bard, state, null, updateExisting: false);
            }
        }

        private void SyncNearbyPeers(Agent bard, ServerMinstrelState state, NetworkCommunicator sender,
            bool updateExisting, bool pauseUpdate = false)
        {
            if (!GameNetwork.IsServer)
                return;

            double elapsed = state.ElapsedAt(Mission.CurrentTime);
            bool canJoin = (updateExisting && !pauseUpdate) || state.Mode != DWDN_MinstrelPlayMode.BuiltinTrack ||
                DWDN_MinstrelLogic.ShouldSyncToLateJoiner(elapsed, state.TrackDurationSeconds);
            var radii = state.Profile.GetEffectiveHearRadius(bard.Character?.StringId);
            state.SyncedPeers.RemoveWhere(peer => !peer.IsConnectionActive);
            if (GameNetwork.NetworkPeers != null)
            {
                foreach (var peer in GameNetwork.NetworkPeers)
                {
                    if (peer == null || !peer.IsConnectionActive || peer.IsServerPeer ||
                        peer == sender || peer.ControlledAgent == bard)
                        continue;

                    bool synced = state.SyncedPeers.Contains(peer);
                    float radius = synced ? radii.ExitRadiusMeters : radii.HearRadiusMeters;
                    if (IsPeerWithinHearableRadius(peer, bard.Position, radius))
                    {
                        if ((synced && updateExisting) || (!synced && canJoin))
                        {
                            state.SyncedPeers.Add(peer);
                            SendTrackToPeer(peer, CreateSyncMessage(state, elapsed, synced && pauseUpdate));
                        }
                    }
                    else if (state.SyncedPeers.Remove(peer))
                    {
                        SendTrackToPeer(peer, CreateStopMessage(bard.Index));
                    }
                }
            }

#if !SERVER
            Agent host = Agent.Main;
            bool hostInRange = host != bard && IsAgentWithinHearableRadius(host, bard.Position,
                state.HostSynced ? radii.ExitRadiusMeters : radii.HearRadiusMeters);
            if (hostInRange && ((state.HostSynced && updateExisting) || (!state.HostSynced && canJoin)))
            {
                HandleServerSyncTrack(CreateSyncMessage(state, elapsed, state.HostSynced && pauseUpdate));
                state.HostSynced = true;
            }
            else if (!hostInRange && state.HostSynced)
            {
                HandleServerSyncTrack(CreateStopMessage(bard.Index));
                state.HostSynced = false;
            }
#endif
        }

        private static bool IsPeerWithinHearableRadius(NetworkCommunicator peer, Vec3 origin, float radius)
        {
            return peer.IsConnectionActive && IsAgentWithinHearableRadius(peer.ControlledAgent, origin, radius);
        }

        private static bool IsAgentWithinHearableRadius(Agent listener, Vec3 origin, float radius)
        {
            return listener != null && listener.IsActive() && listener.Position.DistanceSquared(origin) <= radius * radius;
        }

        private static int ToElapsedMs(double elapsed) =>
            (int)Math.Max(0, Math.Min(DWDN_MinstrelConstants.MaxElapsedMs, elapsed * 1000));

        // Stopped messages have no track ID. A marker distinguishes damage from a manual or proximity stop.
        private static SyncMinstrelTrackMessage CreateStopMessage(int agentIndex, bool interruptedByDamage = false) =>
            new SyncMinstrelTrackMessage(agentIndex, DWDN_MinstrelPlayMode.Stopped, -1,
                interruptedByDamage ? DamageStopTrackId : string.Empty, 0, 0);

        private static SyncMinstrelTrackMessage CreateSyncMessage(ServerMinstrelState state, double elapsed, bool pauseUpdate)
        {
            return new SyncMinstrelTrackMessage(state.AgentIndex, state.Mode, state.TrackIndex, state.TrackId,
                state.Program, ToElapsedMs(elapsed))
            {
                InstrumentItemId = state.Profile.ItemId,
                IsPaused = state.IsPaused,
                IsPauseUpdate = pauseUpdate
            };
        }

        private static void SendTrackToPeer(NetworkCommunicator peer, SyncMinstrelTrackMessage msg)
        {
            if (!peer.IsConnectionActive)
                return;
            GameNetwork.BeginModuleEventAsServer(peer);
            GameNetwork.WriteMessage(msg);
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
        // CLIENT LOGIC, LOCAL CONTROLS & BATCH STREAMING
        // =========================================================================

        public bool IsLocalPlayerHoldingLute => IsAgentValidToPlay(Agent.Main);

        private ClientMinstrelState LocalState =>
            Agent.Main != null && _clientStates.TryGetValue(Agent.Main.Index, out var state) ? state : null;

        public DWDN_InstrumentProfile ActiveLocalInstrumentProfile =>
            TryGetActiveInstrumentInPlayMode(Agent.Main, out var profile) ? profile : null;

        public bool IsLocalPlayerInInstrumentPlayMode => ActiveLocalInstrumentProfile != null;
        public string LocalTrackTitle => LocalState is ClientMinstrelState state && state.DurationSeconds > 0 ? state.CustomTitle : string.Empty;

        public bool IsLocalPaused => LocalState?.IsPaused ?? false;
        public double LocalTrackDurationSeconds => LocalState?.DurationSeconds ?? 0;
        public double LocalElapsedSeconds => LocalState is ClientMinstrelState state && state.DurationSeconds > 0
            ? Math.Min(state.DurationSeconds, state.ElapsedAt(Mission.CurrentTime))
            : 0;

        public DWDN_MinstrelPlayMode GetLocalPlayMode() => LocalState?.Mode ?? DWDN_MinstrelPlayMode.Stopped;

        public string GetLocalStatusLabel()
        {
            if (!IsLocalPlayerHoldingLute)
                return string.Empty;
            var profile = ActiveLocalInstrumentProfile;
            if (profile == null)
                return "Combat mode";
            if (_keyboardModeActive)
                return $"Keyboard (Oct. {_octaveShift:+#;-#;0}, {DWDN_MinstrelKeyboardMap.FormatOctaveRange(_octaveShift)})";
            var state = LocalState;
            if (state != null)
                return (state.IsPaused ? "Paused: " : "Playing: ") + state.CustomTitle;
            return profile.DisplayName + " ready";
        }

        public IReadOnlyList<BuiltinTrackInfo> GetBuiltinTracks()
        {
            var profile = ActiveLocalInstrumentProfile;
            if (profile == null)
                TryGetInstrumentProfile(Agent.Main, false, out profile);
            return Playlist.GetTracks(profile);
        }

        public string GetAudioModuleRoot() => _moduleRoot ?? (_moduleRoot = ResolveModuleRoot());

        public void ClearStatusError() => _lastStatusError = string.Empty;

        public void TogglePlayOrStopBuiltin()
        {
            var mode = GetLocalPlayMode();
            if (mode == DWDN_MinstrelPlayMode.BuiltinTrack || mode == DWDN_MinstrelPlayMode.CustomMidi)
                StopLocalPlayback();
            else
                PlayBuiltinTrack(_selectedBuiltinTrackIndex);
        }

        public void PlayNextBuiltinTrack()
        {
            var tracks = GetBuiltinTracks();
            if (tracks.Count > 0)
                PlayBuiltinTrack((_selectedBuiltinTrackIndex + 1) % tracks.Count);
        }

        public void PlayBuiltinTrackByIndex(int index) => PlayBuiltinTrack(index);

        public void PlayBuiltinTrack(int trackIndex)
        {
            var profile = ActiveLocalInstrumentProfile;
            if (profile == null)
                return;
            var tracks = GetBuiltinTracks();
            if (tracks.Count == 0)
            {
                _lastStatusError = "No built-in tracks are available.";
                return;
            }

            if (trackIndex < 0 || trackIndex >= tracks.Count)
                trackIndex = 0;
            _selectedBuiltinTrackIndex = trackIndex;
            var track = tracks[trackIndex];
            StartLocalPlayback(profile, DWDN_MinstrelPlayMode.BuiltinTrack, trackIndex, track.Id,
                track.Title, track.ParsedTrack);
        }

        public bool PlayCustomMidiFile(string filePath) => PlayCustomMidi(filePath, null);

        public bool PlayCustomMidi(string filePath, string title)
        {
            var profile = ActiveLocalInstrumentProfile;
            if (profile == null)
                return false;

            var loaded = DWDN_MinstrelCustomMidiCatalog.TryLoadTrack(
                filePath, DWDN_MinstrelConstants.DefaultLuteProgram, loop: false);
            if (!loaded.Success || loaded.Track == null)
            {
                _lastStatusError = loaded.ErrorMessage;
                return false;
            }

            _localCustomTitle = string.IsNullOrWhiteSpace(title) ? loaded.Track.Title : title;
            StartLocalPlayback(profile, DWDN_MinstrelPlayMode.CustomMidi, -1, string.Empty,
                _localCustomTitle, loaded.Track.Song);
            return true;
        }

        private void StartLocalPlayback(DWDN_InstrumentProfile profile, DWDN_MinstrelPlayMode mode, int index,
            string trackId, string title, DWDN_MidiSong song)
        {
            Agent main = Agent.Main;
            _keyboardModeActive = mode == DWDN_MinstrelPlayMode.Keyboard;
            if (mode != DWDN_MinstrelPlayMode.CustomMidi)
                _localCustomTitle = string.Empty;
            _lastStatusError = string.Empty;
            _outgoingBatcher.Clear();
            StopClientAgentAudio(main.Index);
            var state = new ClientMinstrelState
            {
                AgentIndex = main.Index,
                Profile = profile,
                Mode = mode,
                TrackIndex = index,
                TrackId = trackId,
                CustomTitle = title,
                DurationSeconds = song?.DurationSeconds ?? 0,
                LastResumeTime = Mission.CurrentTime
            };
            _clientStates[main.Index] = state;
            if (song != null)
            {
                Action<double, byte, byte> tap = null;
                if (mode == DWDN_MinstrelPlayMode.CustomMidi)
                    tap = (time, note, velocity) => _outgoingBatcher.EnqueueNote(
                        state.LastResumeTime + time - state.AccumulatedSeconds, state.Program, note, velocity);
                SoundPlayer.StartTrack(main.Index, profile, song, 0, tap);
            }
            SendTrackControlToAuthority(main, CreateLocalTrackRequest(state, pauseUpdate: false));
        }

        public void TogglePauseLocal()
        {
            Agent main = Agent.Main;
            var state = LocalState;
            if (state == null || state.DurationSeconds <= 0 || ActiveLocalInstrumentProfile != state.Profile ||
                state.ElapsedAt(Mission.CurrentTime) >= state.DurationSeconds)
                return;

            if (!state.IsPaused)
                FlushOutgoingBatch(main, force: true);

            state.AccumulatedSeconds = state.ElapsedAt(Mission.CurrentTime);
            state.LastResumeTime = Mission.CurrentTime;
            SetClientPaused(state, !state.IsPaused);
            SendTrackControlToAuthority(main, CreateLocalTrackRequest(state, pauseUpdate: true));
        }

        private void SetClientPaused(ClientMinstrelState state, bool paused)
        {
            state.IsPaused = paused;
            if (paused)
            {
                ClearClientPose(state);
                _soundPlayer?.Pause(state.AgentIndex);
            }
            else
                _soundPlayer?.Resume(state.AgentIndex);
        }

        public void SetKeyboardMode(bool enabled)
        {
            if (_keyboardModeActive == enabled)
                return;
            if (!enabled)
                StopLocalPlayback();
            else if (ActiveLocalInstrumentProfile is DWDN_InstrumentProfile profile)
                StartLocalPlayback(profile, DWDN_MinstrelPlayMode.Keyboard, -1, string.Empty, "Keyboard", null);
        }

        public void ToggleKeyboardMode() => SetKeyboardMode(!_keyboardModeActive);

        public void ShiftOctave(int delta)
        {
            _octaveShift = DWDN_MinstrelKeyboardMap.ClampOctaveShift(_octaveShift + delta);
        }

        public void PlayKeyboardNote(byte midiNote, byte velocity)
        {
            var profile = ActiveLocalInstrumentProfile;
            if (!_keyboardModeActive || profile == null || LocalState?.Profile != profile || velocity == 0)
                return;

            SoundPlayer.PlaySingleNote(Agent.Main.Index, profile, midiNote, velocity, Agent.Main.Position);
            _outgoingBatcher.EnqueueNote(Mission.CurrentTime, DWDN_MinstrelConstants.DefaultLuteProgram, midiNote, velocity);
        }

        public void StopLocalPlayback()
        {
            Agent main = Agent.Main;
            ClearLocalPlaybackState();
            if (main == null)
                return;
            StopClientAgentAudio(main.Index);
            SendTrackControlToAuthority(main, new RequestMinstrelTrackMessage(
                DWDN_MinstrelPlayMode.Stopped, -1, string.Empty));
        }

        private void ClearLocalPlaybackState()
        {
            _keyboardModeActive = false;
            _localCustomTitle = string.Empty;
            _outgoingBatcher.Clear();
        }

        private RequestMinstrelTrackMessage CreateLocalTrackRequest(ClientMinstrelState state, bool pauseUpdate)
        {
            return new RequestMinstrelTrackMessage(state.Mode, state.TrackIndex, state.TrackId, state.Program)
            {
                InstrumentItemId = state.Profile.ItemId,
                IsPaused = state.IsPaused,
                IsPauseUpdate = pauseUpdate,
                ElapsedMs = ToElapsedMs(state.ElapsedAt(Mission.CurrentTime))
            };
        }

        private void SendTrackControlToAuthority(Agent main, RequestMinstrelTrackMessage request)
        {
            if (GameNetwork.IsClient)
            {
                GameNetwork.BeginModuleEventAsClient();
                GameNetwork.WriteMessage(request);
                GameNetwork.EndModuleEventAsClient();
            }
            else if (GameNetwork.IsServer)
            {
                ApplyTrackRequest(main, request, GameNetwork.MyPeer);
            }
        }

        private void FlushOutgoingBatch(Agent main, bool force)
        {
            while (_outgoingBatcher.FlushIfReady(Mission.CurrentTime, force, _outgoingBatchScratch, out int program))
            {
                if (GameNetwork.IsClient)
                {
                    GameNetwork.BeginModuleEventAsClient();
                    GameNetwork.WriteMessage(new RequestMinstrelNoteBatchMessage(program, _outgoingBatchScratch));
                    GameNetwork.EndModuleEventAsClient();
                }
                else if (GameNetwork.IsServer)
                {
                    AcceptNoteBatch(main, program, _outgoingBatchScratch);
                }

                if (!force)
                    break;
            }
        }

        private void HandleServerSyncTrack(SyncMinstrelTrackMessage msg)
        {
            if (msg.PlayMode == (byte)DWDN_MinstrelPlayMode.Stopped)
            {
                if (msg.TrackId == DamageStopTrackId)
                    InterruptClientPlayback(msg.AgentIndex, FindAgentByIndex(msg.AgentIndex));
                else
                {
                    if (Agent.Main?.Index == msg.AgentIndex)
                        ClearLocalPlaybackState();
                    StopClientAgentAudio(msg.AgentIndex);
                }
                return;
            }

            Agent bard = FindAgentByIndex(msg.AgentIndex);
            if (bard == null || bard == Agent.Main ||
                !DWDN_InstrumentProfiles.TryGetByItemId(msg.InstrumentItemId, out var profile))
                return;

            var mode = (DWDN_MinstrelPlayMode)msg.PlayMode;
            double offset = msg.ElapsedMs / 1000.0;
            if (msg.IsPauseUpdate && _clientStates.TryGetValue(msg.AgentIndex, out var current) &&
                current.Mode == mode && current.Profile == profile && current.TrackId == msg.TrackId)
            {
                current.AccumulatedSeconds = offset;
                current.LastResumeTime = Mission.CurrentTime;
                _soundPlayer?.SyncElapsed(msg.AgentIndex, offset);
                if (msg.IsPaused)
                {
                    current.PendingNotes.Clear();
                    current.LastNoteDue = 0;
                }
                SetClientPaused(current, msg.IsPaused);
                return;
            }

            var track = mode == DWDN_MinstrelPlayMode.BuiltinTrack
                ? Playlist.FindTrack(profile, msg.TrackIndex, msg.TrackId)
                : null;
            StopClientAgentAudio(msg.AgentIndex);
            if (mode == DWDN_MinstrelPlayMode.BuiltinTrack && track == null)
                return;

            var state = new ClientMinstrelState
            {
                AgentIndex = msg.AgentIndex,
                Profile = profile,
                Mode = mode,
                TrackId = msg.TrackId,
                DurationSeconds = track?.DurationSeconds ?? 0,
                AccumulatedSeconds = offset,
                LastResumeTime = Mission.CurrentTime
            };
            _clientStates[msg.AgentIndex] = state;
            if (track != null)
                SoundPlayer.StartTrack(msg.AgentIndex, profile, track.ParsedTrack, offset);
            SetClientPaused(state, msg.IsPaused);
        }

        private void HandleServerSyncNoteBatch(SyncMinstrelNoteBatchMessage msg)
        {
            if (!_clientStates.TryGetValue(msg.AgentIndex, out var state) || state.IsPaused ||
                (state.Mode != DWDN_MinstrelPlayMode.Keyboard && state.Mode != DWDN_MinstrelPlayMode.CustomMidi))
                return;

            double due = Mission.CurrentTime;
            double latestDue = due + StreamNoteBufferSeconds;
            foreach (var note in msg.Notes)
            {
                due = Math.Min(latestDue, due + note.DeltaMs / 1000.0);
                if (state.PendingNotes.Count >= DWDN_MinstrelConstants.MaxNotesPerBatch * 4)
                    break;
                state.PendingNotes.Enqueue((Math.Max(due, state.LastNoteDue), note));
                state.LastNoteDue = Math.Max(due, state.LastNoteDue);
            }
        }

        private void TickClientPlayback(float dt)
        {
            Agent main = Agent.Main;
            double now = Mission.CurrentTime;
            _staleAgentIds.Clear();
            foreach (var state in _clientStates.Values)
            {
                Agent bard = FindAgentByIndex(state.AgentIndex);
                if (bard == null || !bard.IsActive() || bard.Health <= 0f ||
                    (bard == main && ActiveLocalInstrumentProfile != state.Profile))
                {
                    _staleAgentIds.Add(state.AgentIndex);
                    continue;
                }

                if (!state.IsPaused && state.Profile.ItemId == "dwdn_war_horn" &&
                    TryGetActiveInstrumentInPlayMode(bard, out var wieldedProfile) &&
                    wieldedProfile == state.Profile)
                    ApplyClientPose(bard, state);
                else
                    ClearClientPose(state);

                var profile = state.Profile;
                while (!state.IsPaused && state.PendingNotes.Count > 0 && state.PendingNotes.Peek().Due <= now)
                {
                    double due = state.PendingNotes.Peek().Due;
                    _dueNotes.Clear();
                    do
                    {
                        _dueNotes.Add(state.PendingNotes.Dequeue().Note);
                    } while (state.PendingNotes.Count > 0 && state.PendingNotes.Peek().Due == due);

                    DWDN_InstrumentNoteSelector.SelectNotesForTick(profile, _dueNotes, _selectedNotes);
                    foreach (var note in _selectedNotes)
                        SoundPlayer.PlaySingleNote(bard.Index, profile, note.Note, note.Velocity, bard.Position);
                }
            }

            foreach (int id in _staleAgentIds)
            {
                if (main?.Index == id)
                    StopLocalPlayback();
                else
                    StopClientAgentAudio(id);
            }

            _soundPlayer?.Tick(dt, ResolveAgentPosition);
            if (main != null && _outgoingBatcher.PendingCount > 0)
                FlushOutgoingBatch(main, force: false);

            _completedAgentIds.Clear();
            foreach (var state in _clientStates.Values)
            {
                if (state.IsPaused || state.DurationSeconds <= 0)
                    continue;

                double elapsed = state.ElapsedAt(now);
                if (state.Mode == DWDN_MinstrelPlayMode.CustomMidi && elapsed >= state.DurationSeconds)
                {
                    // Let listeners play buffered notes before sending the stream stop.
                    FlushOutgoingBatch(main, force: true);
                    if (elapsed < state.DurationSeconds + StreamNoteBufferSeconds)
                        continue;
                }
                if (elapsed >= state.DurationSeconds)
                    _completedAgentIds.Add(state.AgentIndex);
            }

            foreach (int id in _completedAgentIds)
            {
                if (main?.Index == id && LocalState?.Mode == DWDN_MinstrelPlayMode.CustomMidi)
                    StopLocalPlayback();
                else
                    StopClientAgentAudio(id);
            }
        }

        private Vec3? ResolveAgentPosition(int agentIndex)
        {
            Agent agent = FindAgentByIndex(agentIndex);
            return agent != null && agent.IsActive() ? (Vec3?)agent.Position : null;
        }

        private static void ApplyClientPose(Agent agent, ClientMinstrelState state)
        {
            ActionIndexCache playAction = ActionIndexCache.Create("act_play_cornu_stand");
            if (agent.GetCurrentAction(1) == playAction ||
                agent.SetActionChannel(1, in playAction, false, (AnimFlags)0,
                    0f, 1f, -0.2f, 0.4f, 0f, false, -0.2f, 0, true))
                state.PosedAgent = agent;
        }

        private static void ClearClientPose(ClientMinstrelState state)
        {
            Agent agent = state.PosedAgent;
            state.PosedAgent = null;
            if (agent != null && agent.IsActive() && agent.GetCurrentAction(1) == ActionIndexCache.Create("act_play_cornu_stand"))
            {
                ActionIndexCache none = ActionIndexCache.act_none;
                agent.SetActionChannel(1, in none, true, (AnimFlags)0);
            }
        }

        private void StopClientAgentAudio(int agentIndex)
        {
            if (_clientStates.TryGetValue(agentIndex, out var state))
            {
                ClearClientPose(state);
                _clientStates.Remove(agentIndex);
            }
            _soundPlayer?.Stop(agentIndex);
        }

        private void UpdateClientHorn(Agent agent, bool interrupted = false)
        {
            if (!CanUseInstrument(agent))
            {
                RemoveClientHorn(agent);
                return;
            }

            var slot = agent.GetPrimaryWieldedItemIndex();
            if (!TryGetWieldedProfile(agent, slot, true, out var profile) ||
                profile.ItemId != DWDN_HornVisualController.ItemId)
            {
                RemoveClientHorn(agent);
                return;
            }

            if (!_clientHorns.TryGetValue(agent, out var horn) || horn.Slot != slot)
            {
                horn?.Reset();
                horn = new DWDN_HornVisualController(agent, slot);
                _clientHorns[agent] = horn;
            }

            if (interrupted)
                horn.Interrupt();
            else
                horn.Tick();
        }

        private void RemoveClientHorn(Agent agent)
        {
            if (agent != null && _clientHorns.TryGetValue(agent, out var horn))
            {
                horn.Reset();
                _clientHorns.Remove(agent);
            }
        }

        public override void OnAgentMount(Agent agent)
        {
            base.OnAgentMount(agent);
            ClearClientInstrumentAttachments(agent);
        }

        public override void OnAgentDismount(Agent agent)
        {
            base.OnAgentDismount(agent);
            ClearClientInstrumentAttachments(agent);
        }

        private void ClearClientInstrumentAttachments(Agent agent)
        {
            if (agent == null)
                return;

            if (_clientHorns.TryGetValue(agent, out var horn))
                horn.Reset();
            if (_clientLutes.TryGetValue(agent, out var lute))
                lute.ClearAttachment();
        }

        private void TickClientInstrumentVisuals()
        {
            _clientVisualAgents.Clear();
            foreach (Agent agent in Mission.Agents)
            {
                _clientVisualAgents.Add(agent);
                UpdateClientHorn(agent);
                UpdateClientLute(agent);
            }

            _missingClientVisualAgents.Clear();
            foreach (Agent agent in _clientHorns.Keys)
                if (!_clientVisualAgents.Contains(agent))
                    _missingClientVisualAgents.Add(agent);
            foreach (Agent agent in _clientLutes.Keys)
                if (!_clientVisualAgents.Contains(agent))
                    _missingClientVisualAgents.Add(agent);
            foreach (Agent agent in _missingClientVisualAgents)
            {
                RemoveClientHorn(agent);
                RemoveClientLute(agent);
            }
        }

        private void UpdateClientLute(Agent agent)
        {
            if (!CanUseInstrument(agent))
            {
                RemoveClientLute(agent);
                return;
            }

            EquipmentIndex slot = agent.GetPrimaryWieldedItemIndex();
            if (!TryGetWieldedProfile(agent, slot, false, out var profile) ||
                profile.ItemId != DWDN_MinstrelConstants.LuteItemId)
            {
                RemoveClientLute(agent);
                return;
            }

            if (_clientLutes.TryGetValue(agent, out var lute) && lute.Slot != slot)
            {
                RemoveClientLute(agent);
                lute = null;
            }
            if (lute == null)
            {
                lute = new DWDN_LuteVisualController(agent, slot);
                _clientLutes.Add(agent, lute);
            }

            bool playbackActive = _clientStates.TryGetValue(agent.Index, out var state) &&
                !state.IsPaused && state.Profile.ItemId == DWDN_MinstrelConstants.LuteItemId;
            lute.Tick(agent.Equipment[slot].CurrentUsageIndex, playbackActive);
        }

        private void RemoveClientLute(Agent agent)
        {
            if (agent != null && _clientLutes.TryGetValue(agent, out var lute))
            {
                _clientLutes.Remove(agent);
                lute.Reset();
            }
        }

#endif
    }
}
