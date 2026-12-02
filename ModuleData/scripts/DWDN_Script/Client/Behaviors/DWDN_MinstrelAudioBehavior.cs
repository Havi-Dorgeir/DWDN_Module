#if !SERVER
using System;
using System.IO;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Client.Audio;

namespace DWDN_Script.Client.Behaviors
{
    /// <summary>
    /// Client-only MissionBehavior bridging Bannerlord Mission camera/agents with
    /// DWDN_FluidSynthEngine and DWDN_MinstrelAudioMixer.
    /// Gracefully reports missing native DLLs or SoundFont in chat/log without crashing.
    /// </summary>
    public class DWDN_MinstrelAudioBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private DWDN_FluidSynthEngine _engine;
        private DWDN_MinstrelAudioMixer _mixer;
        private DWDN_MinstrelPlaylist _playlist;
        private bool _initAttempted;
        private bool _warningDisplayed;

        public DWDN_MinstrelPlaylist Playlist => _playlist;
        public bool IsAudioReady => _engine != null && _engine.IsInitialized && _mixer != null;

        public override void AfterStart()
        {
            base.AfterStart();
            EnsureInitialized();
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (GameNetwork.IsDedicatedServer || Mission == null || Mission.CurrentState != Mission.State.Continuing)
            {
                return;
            }

            if (!_initAttempted)
            {
                EnsureInitialized();
            }

            if (_mixer == null || !IsAudioReady)
            {
                return;
            }

            DWDN_AudioVec3 listenerPos;
            DWDN_AudioVec3 listenerRight;
            ResolveListenerFrame(out listenerPos, out listenerRight);

            // Sync positions for any currently active minstrel sources whose agents exist in mission
            if (Mission.Agents != null)
            {
                for (int i = 0; i < Mission.Agents.Count; i++)
                {
                    Agent agent = Mission.Agents[i];
                    if (agent != null && agent.IsActive())
                    {
                        Vec3 pos = agent.Position;
                        _mixer.UpdateSourcePosition(agent.Index, new DWDN_AudioVec3(pos.x, pos.y, pos.z + 1.3f));
                    }
                }
            }

            _mixer.Update(dt, listenerPos, listenerRight);
        }

        public bool StartMinstrelSource(int agentIndex, Vec3 position, string trackId = null, double startOffsetSeconds = 0.0)
        {
            EnsureInitialized();
            if (!IsAudioReady || _playlist == null) return false;

            DWDN_MinstrelTrackInfo track = _playlist.GetTrackOrDefault(trackId);
            if (track == null) return false;

            var src = _mixer.StartOrUpdateSource(
                agentIndex,
                new DWDN_AudioVec3(position.x, position.y, position.z + 1.3f),
                track,
                startOffsetSeconds);
            return src != null;
        }

        public void StopMinstrelSource(int agentIndex)
        {
            _mixer?.StopSource(agentIndex);
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, killingBlow);
            if (affectedAgent != null)
            {
                _mixer?.StopSource(affectedAgent.Index);
            }
        }

        public override void OnRemoveBehavior()
        {
            ShutdownAudio();
            base.OnRemoveBehavior();
        }

        protected override void OnEndMission()
        {
            ShutdownAudio();
            base.OnEndMission();
        }

        private void EnsureInitialized()
        {
            if (_initAttempted || GameNetwork.IsDedicatedServer) return;
            _initAttempted = true;

            try
            {
                string moduleRoot = ResolveModuleRoot();
                _playlist = DWDN_MinstrelPlaylist.LoadFromModuleRoot(moduleRoot);

                if (_playlist.Tracks.Count == 0 && !string.IsNullOrEmpty(_playlist.LoadError))
                {
                    ReportFallbackWarning("Minstrel playlist unavailable: " + _playlist.LoadError);
                    return;
                }

                string binDir = Path.Combine(moduleRoot, "bin", "Win64_Shipping_Client");
                _engine = new DWDN_FluidSynthEngine();
                if (!_engine.Initialize(binDir, _playlist.ResolvedSoundFontPath, enableAudioDriver: true))
                {
                    ReportFallbackWarning("Minstrel audio disabled: " + _engine.LastError);
                    _engine.Dispose();
                    _engine = null;
                    return;
                }

                _mixer = new DWDN_MinstrelAudioMixer(_engine);
                Debug.Print(string.Format(
                    "[DWDN Minstrel] FluidSynth initialized (driver={0}, sf2='{1}', tracks={2}).",
                    _engine.ActiveDriver,
                    _playlist.ResolvedSoundFontPath,
                    _playlist.Tracks.Count));
            }
            catch (Exception ex)
            {
                ReportFallbackWarning("Minstrel audio initialization error: " + ex.Message);
                ShutdownAudio();
            }
        }

        private void ResolveListenerFrame(out DWDN_AudioVec3 pos, out DWDN_AudioVec3 right)
        {
            if (Mission?.Scene != null)
            {
                MatrixFrame cam = Mission.Scene.LastFinalRenderCameraFrame;
                if (cam.rotation.s.LengthSquared > 0.001f)
                {
                    pos = new DWDN_AudioVec3(cam.origin.x, cam.origin.y, cam.origin.z);
                    right = new DWDN_AudioVec3(cam.rotation.s.x, cam.rotation.s.y, cam.rotation.s.z);
                    return;
                }
            }

            if (Agent.Main != null && Agent.Main.IsActive())
            {
                MatrixFrame mf = Agent.Main.Frame;
                pos = new DWDN_AudioVec3(mf.origin.x, mf.origin.y, mf.origin.z + 1.6f);
                right = new DWDN_AudioVec3(mf.rotation.s.x, mf.rotation.s.y, mf.rotation.s.z);
                return;
            }

            pos = new DWDN_AudioVec3(0f, 0f, 0f);
            right = new DWDN_AudioVec3(1f, 0f, 0f);
        }

        private void ReportFallbackWarning(string message)
        {
            Debug.Print("[DWDN Minstrel WARNING] " + message);
            if (!_warningDisplayed)
            {
                _warningDisplayed = true;
                try
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        "[DWDN Minstrel] " + message,
                        Colors.Yellow));
                }
                catch
                {
                    // Ignore UI messaging failures during early/teardown states
                }
            }
        }

        private static string ResolveModuleRoot()
        {
            string asmDir = Path.GetDirectoryName(typeof(DWDN_MinstrelAudioBehavior).Assembly.Location);
            string found = DWDN_FluidSynthNative.FindModuleRootUpwards(asmDir);
            if (!string.IsNullOrEmpty(found))
            {
                return found;
            }
            return Path.Combine(SubModule.GetGameBasePath(), "Modules", "DWDN_TRY");
        }

        private void ShutdownAudio()
        {
            try { _mixer?.Dispose(); } catch { }
            _mixer = null;

            try { _engine?.Dispose(); } catch { }
            _engine = null;
        }
    }
}
#endif
