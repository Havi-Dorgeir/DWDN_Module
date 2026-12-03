#if !SERVER
using System;
using System.Collections.Generic;
using System.IO;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Client.Audio;
using DWDN_Script.Common.Minstrel;
using DWDN_Script.Common.Behaviors;
using DWDN_MinstrelPlaylist = DWDN_Script.Client.Audio.DWDN_MinstrelPlaylist;
using DWDN_MinstrelTrackInfo = DWDN_Script.Client.Audio.DWDN_MinstrelTrackInfo;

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
        private string _moduleRoot = string.Empty;
        private bool _initAttempted;
        private bool _warningDisplayed;

        public DWDN_MinstrelPlaylist Playlist => _playlist;
        public string ModuleRoot => !string.IsNullOrEmpty(_moduleRoot) ? _moduleRoot : ResolveModuleRoot();
        public bool IsAudioReady => _engine != null && _engine.IsInitialized && _mixer != null;

        public event Action<int, int, byte, byte> OnTappedLocalMidiNote;
        public event Action<int> OnTrackCompleted;

        public override void AfterStart()
        {
            base.AfterStart();
            if (Mission.GetMissionBehavior<DWDN_MinstrelBehavior>() == null)
                EnsureInitialized();
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (GameNetwork.IsDedicatedServer || Mission == null || Mission.CurrentState != Mission.State.Continuing)
            {
                return;
            }

            if (Mission.GetMissionBehavior<DWDN_MinstrelBehavior>() != null)
                return;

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
                startOffsetSeconds,
                tapEventsForNetwork: false);
            return src != null;
        }

        public bool StartBuiltinTrack(int agentIndex, Vec3 position, int trackIndex, string trackId, double startOffsetSeconds = 0.0)
        {
            EnsureInitialized();
            if (!IsAudioReady || _playlist == null) return false;

            DWDN_MinstrelTrackInfo track = null;
            if (!string.IsNullOrEmpty(trackId))
            {
                track = _playlist.GetTrackOrDefault(trackId);
            }
            if ((track == null || (!string.IsNullOrEmpty(trackId) && !string.Equals(track.Id, trackId, StringComparison.OrdinalIgnoreCase)))
                && trackIndex >= 0 && trackIndex < _playlist.Tracks.Count)
            {
                track = _playlist.Tracks[trackIndex];
            }
            if (track == null) return false;

            var src = _mixer.StartOrUpdateSource(
                agentIndex,
                new DWDN_AudioVec3(position.x, position.y, position.z + 1.3f),
                track,
                startOffsetSeconds,
                tapEventsForNetwork: false);
            return src != null;
        }

        public bool StartCustomTrack(int agentIndex, Vec3 position, DWDN_MinstrelTrackInfo customTrack, bool tapEventsForNetwork = true)
        {
            EnsureInitialized();
            if (!IsAudioReady || customTrack == null || customTrack.Song == null) return false;

            var src = _mixer.StartOrUpdateSource(
                agentIndex,
                new DWDN_AudioVec3(position.x, position.y, position.z + 1.3f),
                customTrack,
                0.0,
                tapEventsForNetwork);
            return src != null;
        }

        public void StartStreamSource(int agentIndex, Vec3 position, int program = DWDN_MinstrelConstants.DefaultLuteProgram)
        {
            EnsureInitialized();
            if (!IsAudioReady) return;

            DWDN_AudioVec3 srcPos = new DWDN_AudioVec3(position.x, position.y, position.z + 1.3f);
            var src = _mixer.StartOrUpdateStreamSource(agentIndex, srcPos, program);
            if (src != null && src.AssignedChannel < 0)
            {
                DWDN_AudioVec3 listenerPos;
                DWDN_AudioVec3 listenerRight;
                ResolveListenerFrame(out listenerPos, out listenerRight);
                _mixer.Update(0f, listenerPos, listenerRight);
            }
        }

        public void PlayLocalStreamNote(int agentIndex, Vec3 position, int program, byte note, byte velocity)
        {
            EnsureInitialized();
            if (!IsAudioReady) return;

            DWDN_AudioVec3 srcPos = new DWDN_AudioVec3(position.x, position.y, position.z + 1.3f);
            var src = _mixer.StartOrUpdateStreamSource(agentIndex, srcPos, program);
            if (src != null && src.AssignedChannel < 0)
            {
                DWDN_AudioVec3 listenerPos;
                DWDN_AudioVec3 listenerRight;
                ResolveListenerFrame(out listenerPos, out listenerRight);
                _mixer.Update(0f, listenerPos, listenerRight);
            }
            _mixer.EnqueueStreamNote(agentIndex, srcPos, program, note, velocity, delaySeconds: 0.0);
        }

        public void EnqueueRemoteNoteBatch(int agentIndex, Vec3 position, int program, IReadOnlyList<DWDN_MinstrelNoteEvent> notes)
        {
            EnsureInitialized();
            if (!IsAudioReady || notes == null || notes.Count == 0) return;

            DWDN_AudioVec3 srcPos = new DWDN_AudioVec3(position.x, position.y, position.z + 1.3f);
            double delayAcc = 0.035; // 35 ms jitter cushion so intra-batch deltaMs spacing stays smooth
            for (int i = 0; i < notes.Count; i++)
            {
                DWDN_MinstrelNoteEvent ev = notes[i];
                if (i > 0)
                {
                    delayAcc += ev.DeltaMs / 1000.0;
                }
                _mixer.EnqueueStreamNote(agentIndex, srcPos, program, ev.Note, ev.Velocity, delayAcc);
            }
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
                _moduleRoot = ResolveModuleRoot();
                _playlist = DWDN_MinstrelPlaylist.LoadFromModuleRoot(_moduleRoot);

                if (_playlist.Tracks.Count == 0 && !string.IsNullOrEmpty(_playlist.LoadError))
                {
                    ReportFallbackWarning("Minstrel playlist unavailable: " + _playlist.LoadError);
                    return;
                }

                string binDir = Path.Combine(_moduleRoot, "bin", "Win64_Shipping_Client");
                _engine = new DWDN_FluidSynthEngine();
                if (!_engine.Initialize(binDir, _playlist.ResolvedSoundFontPath, enableAudioDriver: true))
                {
                    ReportFallbackWarning("Minstrel audio disabled: " + _engine.LastError);
                    _engine.Dispose();
                    _engine = null;
                    return;
                }

                _mixer = new DWDN_MinstrelAudioMixer(_engine);
                _mixer.OnTappedSourceMidiEvent += HandleMixerTappedMidiEvent;
                _mixer.OnTrackCompleted += HandleMixerTrackCompleted;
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

        private void HandleMixerTappedMidiEvent(int sourceId, int program, DWDN_MidiEvent ev)
        {
            byte vel = ev.Kind == DWDN_MidiEventKind.NoteOff ? (byte)0 : ev.Data2;
            OnTappedLocalMidiNote?.Invoke(sourceId, program, ev.Data1, vel);
        }

        private void HandleMixerTrackCompleted(int sourceId)
        {
            OnTrackCompleted?.Invoke(sourceId);
        }

        private void ShutdownAudio()
        {
            if (_mixer != null)
            {
                _mixer.OnTappedSourceMidiEvent -= HandleMixerTappedMidiEvent;
                _mixer.OnTrackCompleted -= HandleMixerTrackCompleted;
            }
            try { _mixer?.Dispose(); } catch { }
            _mixer = null;

            try { _engine?.Dispose(); } catch { }
            _engine = null;
        }
    }
}
#endif
