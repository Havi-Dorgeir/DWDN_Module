using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Network.Messages;
using DWDN_Script.Common.Emotes;
using DWDN_Script.Common.Network;

namespace DWDN_Script.Common.Behaviors
{
    /// <summary>
    /// Shared client-server MissionBehavior managing DWDN emotes, bound voices,
    /// cooldown validation, and automatic cancellation on movement/combat/damage.
    /// </summary>
    public sealed class DWDN_EmoteBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static DWDN_EmoteBehavior Instance { get; private set; }

        private sealed class ActiveEmoteState
        {
            public DWDN_EmoteDefinition Emote;
            public ActionIndexCache Action;
            public float StartMissionTime;
        }

        private const float MoveCancelGraceSeconds = 0.25f;
        private const float MoveCancelVelocitySq = 0.04f;

        private readonly Dictionary<int, ActiveEmoteState> _activeEmotes = new Dictionary<int, ActiveEmoteState>();
        private readonly Dictionary<int, float> _lastEmoteTimeByAgent = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _lastVoiceTimeByAgent = new Dictionary<int, float>();
        private readonly List<int> _staleAgentIds = new List<int>(8);
        private bool _handlersRegistered;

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
            ClearState();
        }

        protected override void OnEndMission()
        {
            UnregisterNetworkHandlers();
            ClearState();
            if (Instance == this) Instance = null;
            base.OnEndMission();
        }

        private void ClearState()
        {
            _activeEmotes.Clear();
            _lastEmoteTimeByAgent.Clear();
            _lastVoiceTimeByAgent.Clear();
            _staleAgentIds.Clear();
        }

        private void RegisterNetworkHandlers()
        {
            if (_handlersRegistered || !GameNetwork.IsMultiplayer)
                return;

            try
            {
                var reg = new GameNetwork.NetworkMessageHandlerRegisterer(
                    GameNetwork.NetworkMessageHandlerRegisterer.RegisterMode.Add);
                if (GameNetwork.IsServer)
                {
                    reg.Register<RequestEmoteMessage>(HandleClientRequestEmote);
                }
                if (GameNetwork.IsClient)
                {
                    reg.Register<SyncEmoteVoiceMessage>(HandleServerSyncEmoteVoice);
                }
                _handlersRegistered = true;
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN Emote] Failed to register network handlers: " + ex.Message);
            }
        }

        private void UnregisterNetworkHandlers()
        {
            if (!_handlersRegistered)
                return;

            _handlersRegistered = false;
            try
            {
                var reg = new GameNetwork.NetworkMessageHandlerRegisterer(
                    GameNetwork.NetworkMessageHandlerRegisterer.RegisterMode.Remove);
                if (GameNetwork.IsServer)
                {
                    reg.Register<RequestEmoteMessage>(HandleClientRequestEmote);
                }
                if (GameNetwork.IsClient)
                {
                    reg.Register<SyncEmoteVoiceMessage>(HandleServerSyncEmoteVoice);
                }
            }
            catch
            {
                // Ignore teardown race when network session is already closed.
            }
        }

        /// <summary>
        /// Triggers or cancels an emote for the local player's main agent.
        /// Sends a network request on MP clients or applies directly on server/SP.
        /// </summary>
        public void RequestLocalEmote(int emoteIndex)
        {
            if (GameNetwork.IsClient)
            {
                GameNetwork.BeginModuleEventAsClient();
                GameNetwork.WriteMessage(new RequestEmoteMessage(emoteIndex));
                GameNetwork.EndModuleEventAsClient();
            }
            else if (Agent.Main != null)
            {
                ApplyEmoteOnServer(Agent.Main, emoteIndex);
            }
        }

        private bool HandleClientRequestEmote(NetworkCommunicator peer, RequestEmoteMessage message)
        {
            if (peer == null || message == null)
                return true;

            Agent agent = peer.ControlledAgent;
            if (agent == null || !agent.IsActive())
                return true;

            ApplyEmoteOnServer(agent, message.EmoteIndex);
            return true;
        }

        private void HandleServerSyncEmoteVoice(SyncEmoteVoiceMessage message)
        {
            if (message == null || Mission == null)
                return;

            if (!DWDN_EmoteCatalog.TryGet(message.EmoteIndex, out DWDN_EmoteDefinition emote))
                return;

            if (!DWDN_EmoteCatalog.TryResolveVoice(emote.Voice, out SkinVoiceManager.SkinVoiceType voiceType))
                return;

            Agent agent = FindAgentByIndex(message.AgentIndex);
            if (agent != null && agent.IsActive() && agent.IsHuman)
            {
                agent.MakeVoice(voiceType, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction);
            }
        }

        public void ApplyEmoteOnServer(Agent agent, int emoteIndex)
        {
            if (agent == null || !agent.IsActive() || !agent.IsHuman)
                return;

            if (emoteIndex == DWDN_EmoteCatalog.CancelEmoteIndex)
            {
                CancelAgentEmote(agent);
                return;
            }

            if (!DWDN_EmoteCatalog.TryGet(emoteIndex, out DWDN_EmoteDefinition emote))
                return;

            if (!CanAgentPlayEmote(agent, emote))
                return;

            float now = Mission != null ? Mission.CurrentTime : 0f;
            if (_lastEmoteTimeByAgent.TryGetValue(agent.Index, out float lastTime) &&
                now - lastTime < DWDN_EmoteCatalog.DefaultCooldownSeconds)
            {
                return;
            }

            ActionIndexCache action = ActionIndexCache.Create(emote.ActionName);
            if (action == ActionIndexCache.act_none || action.Index < 0)
            {
                Debug.Print($"[DWDN Emote] Action '{emote.ActionName}' could not be resolved.");
                return;
            }

            // Clear previous emote channel if switching between full-body and upper-body channels.
            if (_activeEmotes.TryGetValue(agent.Index, out ActiveEmoteState prev) &&
                prev.Emote.ActionChannel != emote.ActionChannel)
            {
                ActionIndexCache none = ActionIndexCache.act_none;
                agent.SetActionChannel(prev.Emote.ActionChannel, in none, ignorePriority: true, (AnimFlags)0UL);
            }

            bool applied = agent.SetActionChannel(
                emote.ActionChannel,
                in action,
                ignorePriority: true,
                (AnimFlags)0UL);

            if (!applied)
                return;

            _lastEmoteTimeByAgent[agent.Index] = now;
            _activeEmotes[agent.Index] = new ActiveEmoteState
            {
                Emote = emote,
                Action = action,
                StartMissionTime = now
            };

            if (emote.Voice != DWDN_EmoteVoiceKind.None &&
                DWDN_EmoteCatalog.TryResolveVoice(emote.Voice, out SkinVoiceManager.SkinVoiceType voiceType))
            {
                bool voiceReady = !_lastVoiceTimeByAgent.TryGetValue(agent.Index, out float lastVoice) ||
                                  now - lastVoice >= DWDN_EmoteCatalog.VoiceCooldownSeconds;
                if (voiceReady)
                {
                    _lastVoiceTimeByAgent[agent.Index] = now;
                    agent.MakeVoice(voiceType, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction);
                    if (GameNetwork.IsServer)
                    {
                        GameNetwork.BeginBroadcastModuleEvent();
                        GameNetwork.WriteMessage(new SyncEmoteVoiceMessage(agent.Index, emote.Index));
                        GameNetwork.EndBroadcastModuleEvent(GameNetwork.EventBroadcastFlags.None);
                    }
                }
            }
        }

        public void CancelAgentEmote(Agent agent)
        {
            if (agent == null)
                return;

            if (_activeEmotes.TryGetValue(agent.Index, out ActiveEmoteState state))
            {
                _activeEmotes.Remove(agent.Index);
                if (agent.IsActive())
                {
                    ActionIndexCache none = ActionIndexCache.act_none;
                    agent.SetActionChannel(state.Emote.ActionChannel, in none, ignorePriority: true, (AnimFlags)0UL);
                }
            }
        }

        public static bool CanAgentPlayEmote(Agent agent, DWDN_EmoteDefinition emote)
        {
            if (agent == null || emote == null)
                return false;

            if (!agent.IsActive() || !agent.IsHuman)
                return false;

            if (agent.IsInWater() || agent.IsUsingGameObject)
                return false;

            if (!emote.AllowMounted && agent.HasMount)
                return false;

            return true;
        }

        public override void OnAgentHit(
            Agent affectedAgent,
            Agent affectorAgent,
            in MissionWeapon affectorWeapon,
            in Blow blow,
            in AttackCollisionData attackCollisionData)
        {
            base.OnAgentHit(affectedAgent, affectorAgent, in affectorWeapon, in blow, in attackCollisionData);
            if (!GameNetwork.IsClientOrReplay && affectedAgent != null && _activeEmotes.ContainsKey(affectedAgent.Index))
            {
                CancelAgentEmote(affectedAgent);
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
            if (affectedAgent != null)
            {
                _activeEmotes.Remove(affectedAgent.Index);
                _lastEmoteTimeByAgent.Remove(affectedAgent.Index);
                _lastVoiceTimeByAgent.Remove(affectedAgent.Index);
            }
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (GameNetwork.IsClientOrReplay || _activeEmotes.Count == 0 || Mission == null)
                return;

            float now = Mission.CurrentTime;
            _staleAgentIds.Clear();

            foreach (var kv in _activeEmotes)
            {
                int agentIndex = kv.Key;
                ActiveEmoteState state = kv.Value;
                Agent agent = FindAgentByIndex(agentIndex);
                if (agent == null || !agent.IsActive())
                {
                    _staleAgentIds.Add(agentIndex);
                    continue;
                }

                if (!CanAgentPlayEmote(agent, state.Emote))
                {
                    ActionIndexCache none = ActionIndexCache.act_none;
                    agent.SetActionChannel(state.Emote.ActionChannel, in none, ignorePriority: true, (AnimFlags)0UL);
                    _staleAgentIds.Add(agentIndex);
                    continue;
                }

                ActionIndexCache current = agent.GetCurrentAction(state.Emote.ActionChannel);
                if (current != state.Action)
                {
                    _staleAgentIds.Add(agentIndex);
                    continue;
                }

                if (state.Emote.CancelOnMove && now - state.StartMissionTime >= MoveCancelGraceSeconds)
                {
                    Vec2 moveVel = agent.MovementVelocity;
                    bool moving = moveVel.LengthSquared > MoveCancelVelocitySq;
                    bool attackingOrDefending = agent.GetCurrentActionStage(1) != Agent.ActionStage.None &&
                                                state.Emote.ActionChannel == 0;
                    if (moving || attackingOrDefending)
                    {
                        ActionIndexCache none = ActionIndexCache.act_none;
                        agent.SetActionChannel(state.Emote.ActionChannel, in none, ignorePriority: true, (AnimFlags)0UL);
                        _staleAgentIds.Add(agentIndex);
                    }
                }
            }

            for (int i = 0; i < _staleAgentIds.Count; i++)
            {
                _activeEmotes.Remove(_staleAgentIds[i]);
            }
        }

        private Agent FindAgentByIndex(int agentIndex)
        {
            if (Mission == null)
                return null;

            var agents = Mission.Agents;
            for (int i = 0; i < agents.Count; i++)
            {
                Agent a = agents[i];
                if (a != null && a.Index == agentIndex)
                    return a;
            }
            return null;
        }
    }
}
