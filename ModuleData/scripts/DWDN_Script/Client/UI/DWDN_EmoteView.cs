#if !SERVER
using System;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.Data;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using DWDN_Script.Common.Behaviors;
using DWDN_Script.Common.Emotes;

namespace DWDN_Script.Client.UI
{
    /// <summary>
    /// Client MissionView replacing the vanilla Cheer/Bark radial menu with the DWDN
    /// 2-tier Emote Wheel (radial categories -> compact scrollable emote list).
    /// Triggered by the vanilla Cheer key (GameKey 31, default O).
    /// </summary>
    public sealed class DWDN_EmoteView : MissionView
    {
        private const int CheerGameKeyIndex = 31;

        public static DWDN_EmoteView Instance { get; private set; }

        private GauntletLayer _menuLayer;
        private GauntletMovieIdentifier _menuMovie;
        private DWDN_EmoteVM _viewModel;
        private MissionMainAgentController _mainAgentController;
        private bool _isFinalized;
        private bool _prevCheerKeyDown;
        private bool _skipNextOpenTick;

        public bool IsMenuOpen => _menuLayer != null;

        public DWDN_EmoteView()
        {
            ViewOrderPriority = 52;
            Instance = this;
        }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Instance = this;
            _isFinalized = false;
        }

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
            _isFinalized = false;
            _mainAgentController = Mission?.GetMissionBehavior<MissionMainAgentController>();
            _viewModel = new DWDN_EmoteVM(OnTriggerEmote, CloseMenu);
        }

        public override void OnMissionScreenFinalize()
        {
            _isFinalized = true;
            CloseMenu();
            _viewModel?.OnFinalize();
            _viewModel = null;
            _mainAgentController = null;
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnRemoveBehavior()
        {
            _isFinalized = true;
            CloseMenu();
            if (Instance == this) Instance = null;
            base.OnRemoveBehavior();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_isFinalized || Mission == null || MissionScreen == null)
                return;

            try
            {
                if (!IsMainAgentAvailable() || Mission.Mode == MissionMode.Deployment || MissionScreen.IsPhotoModeEnabled)
                {
                    if (IsMenuOpen)
                        CloseMenu();
                    _prevCheerKeyDown = false;
                    return;
                }

                if (_mainAgentController == null)
                    _mainAgentController = Mission.GetMissionBehavior<MissionMainAgentController>();

                if (IsMenuOpen)
                {
                    TickOpenMenuInput();
                    return;
                }

                if (_skipNextOpenTick)
                {
                    _skipNextOpenTick = false;
                    return;
                }

                if (MissionScreen.IsRadialMenuActive || Mission.IsOrderMenuOpen)
                    return;

                if (DWDN_MinstrelView.Instance != null && DWDN_MinstrelView.Instance.IsMenuOpen)
                    return;

                bool cheerDown = IsCheerKeyDown();
                if (cheerDown && !_prevCheerKeyDown)
                {
                    OpenMenu();
                }
                _prevCheerKeyDown = cheerDown;
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN Emote] Tick error: " + ex.Message);
                CloseMenu();
            }
        }

        private bool IsCheerKeyDown()
        {
            GameKeyContext combatCategory = HotKeyManager.GetCategory("CombatHotKeyCategory");
            if (_mainAgentController?.Input is InputContext ctrlInput &&
                combatCategory != null && ctrlInput.IsCategoryRegistered(combatCategory) &&
                ctrlInput.IsGameKeyDown(CheerGameKeyIndex))
                return true;

            if (MissionScreen?.SceneLayer?.Input != null)
            {
                InputContext sceneInput = MissionScreen.SceneLayer.Input;
                if (combatCategory != null && sceneInput.IsCategoryRegistered(combatCategory) &&
                    sceneInput.IsGameKeyDown(CheerGameKeyIndex))
                    return true;
                if (sceneInput.IsKeyDown(InputKey.O))
                    return true;
            }

            return false;
        }

        private void TickOpenMenuInput()
        {
            InputContext input = _menuLayer?.Input;
            if (input == null)
                return;

            if (input.IsKeyPressed(InputKey.Escape) || input.IsKeyPressed(InputKey.RightMouseButton))
            {
                if (_viewModel != null && _viewModel.IsEmoteListVisible)
                {
                    _viewModel.ExecuteBackToWheel();
                }
                else
                {
                    CloseMenu();
                }
                return;
            }

            GameKeyContext combatCategory = HotKeyManager.GetCategory("CombatHotKeyCategory");
            bool cheerDown = (combatCategory != null && input.IsCategoryRegistered(combatCategory) &&
                              input.IsGameKeyDown(CheerGameKeyIndex)) ||
                             input.IsKeyDown(InputKey.O);
            if (cheerDown && !_prevCheerKeyDown)
            {
                CloseMenu();
                _prevCheerKeyDown = true;
                return;
            }
            _prevCheerKeyDown = cheerDown;

            if (_viewModel != null && _viewModel.IsCategoryWheelVisible)
            {
                if (input.IsKeyPressed(InputKey.D1)) _viewModel.ExecuteSelectCheering();
                else if (input.IsKeyPressed(InputKey.D2)) _viewModel.ExecuteSelectApplauseDance();
                else if (input.IsKeyPressed(InputKey.D3)) _viewModel.ExecuteSelectStances();
                else if (input.IsKeyPressed(InputKey.D4)) _viewModel.ExecuteSelectIdle();
                else if (input.IsKeyPressed(InputKey.D5)) _viewModel.ExecuteSelectWork();
                else if (input.IsKeyPressed(InputKey.D6)) _viewModel.ExecuteSelectSocial();
            }
        }

        private void OpenMenu()
        {
            if (_isFinalized || _menuLayer != null || _viewModel == null)
                return;

            MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
            if (screen == null)
                return;

            try
            {
                _viewModel.ResetToCategoryWheel();
                _menuLayer = new GauntletLayer("DWDN_EmoteWheel", ViewOrderPriority);
                GameKeyContext combatCategory = HotKeyManager.GetCategory("CombatHotKeyCategory");
                if (combatCategory != null && !_menuLayer.Input.IsCategoryRegistered(combatCategory))
                {
                    _menuLayer.Input.RegisterHotKeyCategory(combatCategory);
                }
                _menuLayer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _menuMovie = _menuLayer.LoadMovie("DWDN_EmoteWheel", _viewModel);
                if (_menuMovie != null)
                {
                    screen.AddLayer(_menuLayer);
                    ScreenManager.TrySetFocus(_menuLayer);
                    _prevCheerKeyDown = true;
                }
                else
                {
                    Debug.Print("[DWDN Emote] Failed to load Gauntlet prefab 'DWDN_EmoteWheel'.");
                    CloseMenu();
                }
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN Emote] OpenMenu failed: " + ex.Message);
                CloseMenu();
            }
        }

        public void CloseMenu()
        {
            if (_menuLayer == null)
                return;

            _skipNextOpenTick = true;
            MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
            try
            {
                _menuLayer.InputRestrictions.ResetInputRestrictions();
                if ((object)ScreenManager.FocusedLayer == _menuLayer)
                {
                    ScreenManager.TryLoseFocus(_menuLayer);
                }
                if (_menuMovie != null)
                {
                    _menuLayer.ReleaseMovie(_menuMovie);
                }
                screen?.RemoveLayer(_menuLayer);
            }
            catch
            {
                // Ignore teardown race on mission exit.
            }

            _menuMovie = null;
            _menuLayer = null;
        }

        private void OnTriggerEmote(int emoteIndex)
        {
            DWDN_EmoteBehavior.Instance?.RequestLocalEmote(emoteIndex);
        }

        private static bool IsMainAgentAvailable()
        {
            Agent main = Agent.Main;
            return main != null && main.IsActive() && !main.IsUsingGameObject && !main.IsInWater();
        }
    }
}
#endif
