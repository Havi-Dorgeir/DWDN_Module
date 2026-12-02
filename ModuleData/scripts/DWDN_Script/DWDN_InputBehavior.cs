#if !SERVER
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Client.Audio;
using DWDN_Script.Client.UI;
using DWDN_Script.Client.UI.Admin;
using DWDN_Script.Common.Behaviors;

namespace DWDN_Script
{
    public class DWDN_InputBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private static readonly (InputKey InputKey, DWDN_MinstrelPianoKey PianoKey)[] PianoKeyBindings = new[]
        {
            (InputKey.Z, DWDN_MinstrelPianoKey.Z),
            (InputKey.S, DWDN_MinstrelPianoKey.S),
            (InputKey.X, DWDN_MinstrelPianoKey.X),
            (InputKey.D, DWDN_MinstrelPianoKey.D),
            (InputKey.C, DWDN_MinstrelPianoKey.C),
            (InputKey.V, DWDN_MinstrelPianoKey.V),
            (InputKey.G, DWDN_MinstrelPianoKey.G),
            (InputKey.B, DWDN_MinstrelPianoKey.B),
            (InputKey.H, DWDN_MinstrelPianoKey.H),
            (InputKey.N, DWDN_MinstrelPianoKey.N),
            (InputKey.J, DWDN_MinstrelPianoKey.J),
            (InputKey.M, DWDN_MinstrelPianoKey.M),

            (InputKey.Q, DWDN_MinstrelPianoKey.Q),
            (InputKey.D2, DWDN_MinstrelPianoKey.D2),
            (InputKey.W, DWDN_MinstrelPianoKey.W),
            (InputKey.D3, DWDN_MinstrelPianoKey.D3),
            (InputKey.E, DWDN_MinstrelPianoKey.E),
            (InputKey.R, DWDN_MinstrelPianoKey.R),
            (InputKey.D5, DWDN_MinstrelPianoKey.D5),
            (InputKey.T, DWDN_MinstrelPianoKey.T),
            (InputKey.D6, DWDN_MinstrelPianoKey.D6),
            (InputKey.Y, DWDN_MinstrelPianoKey.Y),
            (InputKey.D7, DWDN_MinstrelPianoKey.D7),
            (InputKey.U, DWDN_MinstrelPianoKey.U),
            (InputKey.I, DWDN_MinstrelPianoKey.I)
        };

        // Maps held InputKey -> exact MIDI note triggered on press so octave shifts mid-hold still release the original note
        private readonly Dictionary<InputKey, byte> _heldNotes = new Dictionary<InputKey, byte>(16);
        private readonly List<InputKey> _releaseScratch = new List<InputKey>(16);

        public override void OnClearScene()
        {
            base.OnClearScene();
            _heldNotes.Clear();
        }

        public override void OnRemoveBehavior()
        {
            _heldNotes.Clear();
            base.OnRemoveBehavior();
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (Mission == null || Mission.CurrentState != Mission.State.Continuing || GameNetwork.IsDedicatedServer)
            {
                _heldNotes.Clear();
                return;
            }

            if (HandleMinstrelInput())
            {
                return;
            }

            if (Input.IsKeyPressed(InputKey.N))
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "Вы нажали клавишу N!",
                    Colors.Green
                ));
                MBInformationManager.AddQuickInformation(new TextObject("{=!}Команда выполнена: активация навыка!"), 0, null);
            }

            if (Input.IsKeyDown(InputKey.LeftShift) && Input.IsKeyPressed(InputKey.F))
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "[DWDN] Нажата комбинация Shift + F",
                    Colors.Cyan
                ));
            }

            // [F10]/[Insert] hotkeys are handled exclusively in DWDN_AdminMissionView.
        }

        private bool HandleMinstrelInput()
        {
            DWDN_MinstrelBehavior minstrel = DWDN_MinstrelBehavior.Instance;
            if (minstrel == null || !minstrel.IsLocalPlayerHoldingLute)
            {
                ReleaseAllHeldNotes(minstrel);
                return false;
            }

            if (DWDN_SelectionMissionView.Instance != null && DWDN_SelectionMissionView.Instance.IsVisible)
            {
                ReleaseAllHeldNotes(minstrel);
                return true;
            }

            DWDN_MinstrelView view = DWDN_MinstrelView.Instance;
            InputContext ctx = view != null ? view.GetActiveInputContext() : null;
            if (ctx == null)
            {
                ReleaseAllHeldNotes(minstrel);
                return true;
            }

            // Toggle Music Selection Menu [L]
            if (ctx.IsKeyPressed(InputKey.L))
            {
                ReleaseAllHeldNotes(minstrel);
                view?.ToggleMenu();
                return true;
            }

            // Close menu or exit keyboard mode with [Escape]
            if (ctx.IsKeyPressed(InputKey.Escape))
            {
                if (view != null && view.IsMenuOpen)
                {
                    view.CloseMenu();
                    return true;
                }
                if (minstrel.IsKeyboardModeActive)
                {
                    ReleaseAllHeldNotes(minstrel);
                    minstrel.SetKeyboardMode(false);
                    return true;
                }
            }

            // Toggle Keyboard Play Mode [K]
            if (ctx.IsKeyPressed(InputKey.K))
            {
                ReleaseAllHeldNotes(minstrel);
                if (view != null && view.IsMenuOpen)
                {
                    view.CloseMenu();
                }
                minstrel.ToggleKeyboardMode();
                return true;
            }

            // Play / Stop current track [P]
            if (ctx.IsKeyPressed(InputKey.P))
            {
                ReleaseAllHeldNotes(minstrel);
                minstrel.TogglePlayOrStopBuiltin();
                return true;
            }

            // Next built-in track [O]
            if (ctx.IsKeyPressed(InputKey.O))
            {
                ReleaseAllHeldNotes(minstrel);
                minstrel.PlayNextBuiltinTrack();
                return true;
            }

            // Octave shift [ [ ] / [ ] ] (or Minus / Equals)
            if (ctx.IsKeyPressed(InputKey.OpenBraces) || ctx.IsKeyPressed(InputKey.Minus))
            {
                minstrel.ShiftOctave(-1);
            }
            if (ctx.IsKeyPressed(InputKey.CloseBraces) || ctx.IsKeyPressed(InputKey.Equals))
            {
                minstrel.ShiftOctave(1);
            }

            // LuteMod-style 2-octave keyboard note capture (only when Keyboard Mode is ON and menu is closed)
            if (minstrel.IsKeyboardModeActive && (view == null || !view.IsMenuOpen))
            {
                PollKeyboardPianoKeys(ctx, minstrel);
            }
            else
            {
                ReleaseAllHeldNotes(minstrel);
            }

            return true;
        }

        private void PollKeyboardPianoKeys(InputContext ctx, DWDN_MinstrelBehavior minstrel)
        {
            for (int i = 0; i < PianoKeyBindings.Length; i++)
            {
                var binding = PianoKeyBindings[i];
                if (ctx.IsKeyPressed(binding.InputKey))
                {
                    byte midiNote;
                    if (DWDN_MinstrelKeyboardMap.TryGetMidiNote(binding.PianoKey, minstrel.OctaveShift, out midiNote))
                    {
                        byte oldNote;
                        if (_heldNotes.TryGetValue(binding.InputKey, out oldNote))
                        {
                            minstrel.PlayKeyboardNote(oldNote, 0);
                        }
                        _heldNotes[binding.InputKey] = midiNote;
                        minstrel.PlayKeyboardNote(midiNote, DWDN_MinstrelKeyboardMap.DefaultVelocity);
                    }
                }
            }

            if (_heldNotes.Count > 0)
            {
                _releaseScratch.Clear();
                foreach (var kv in _heldNotes)
                {
                    if (!ctx.IsKeyDown(kv.Key))
                    {
                        _releaseScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _releaseScratch.Count; i++)
                {
                    InputKey releasedKey = _releaseScratch[i];
                    byte noteToStop = _heldNotes[releasedKey];
                    _heldNotes.Remove(releasedKey);
                    minstrel.PlayKeyboardNote(noteToStop, 0);
                }
            }
        }

        private void ReleaseAllHeldNotes(DWDN_MinstrelBehavior minstrel)
        {
            if (_heldNotes.Count == 0) return;

            if (minstrel != null && minstrel.IsKeyboardModeActive && minstrel.IsLocalPlayerHoldingLute)
            {
                foreach (var kv in _heldNotes)
                {
                    minstrel.PlayKeyboardNote(kv.Value, 0);
                }
            }
            _heldNotes.Clear();
        }
    }
}
#endif
