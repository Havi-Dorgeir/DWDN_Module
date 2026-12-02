#if !SERVER
using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.Data;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using DWDN_Script.Common.Behaviors;

namespace DWDN_Script.Client.UI
{
    /// <summary>
    /// Client MissionView managing the compact Minstrel HUD, the music-selection menu,
    /// and keyboard-mode input isolation (freeing cursor/focus cleanly on close, weapon switch, or death).
    /// </summary>
    public sealed class DWDN_MinstrelView : MissionView
    {
        public static DWDN_MinstrelView Instance { get; private set; }

        private GauntletLayer _hudLayer;
        private GauntletMovieIdentifier _hudMovie;
        private GauntletLayer _menuLayer;
        private GauntletMovieIdentifier _menuMovie;
        private GauntletLayer _keyboardLayer;
        private DWDN_MinstrelVM _viewModel;
        private bool _isFinalized;

        public bool IsMenuOpen => _menuLayer != null;

        public DWDN_MinstrelView()
        {
            ViewOrderPriority = 51;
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

            try
            {
                _viewModel = new DWDN_MinstrelVM(this);
                _hudLayer = new GauntletLayer("DWDN_MinstrelHUD", 15, false);
                _hudMovie = _hudLayer.LoadMovie("DWDN_MinstrelHUD", _viewModel);
                MissionScreen?.AddLayer(_hudLayer);
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN Minstrel] Failed to initialize HUD layer: " + ex.Message);
            }
        }

        public override void OnMissionScreenFinalize()
        {
            _isFinalized = true;
            TeardownAllLayers();
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnRemoveBehavior()
        {
            _isFinalized = true;
            TeardownAllLayers();
            if (Instance == this) Instance = null;
            base.OnRemoveBehavior();
        }

        public override bool OnEscape()
        {
            if (_menuLayer != null)
            {
                CloseMenu();
                return true;
            }

            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior != null && behavior.IsKeyboardModeActive)
            {
                behavior.SetKeyboardMode(false);
                SyncKeyboardCaptureLayer(false);
                return true;
            }

            return base.OnEscape();
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (_isFinalized || _viewModel == null || Mission == null || Mission.CurrentState != Mission.State.Continuing)
            {
                CloseMenu();
                SyncKeyboardCaptureLayer(false);
                return;
            }

            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            bool holdingLute = behavior != null && behavior.IsLocalPlayerHoldingLute;

            if (!holdingLute)
            {
                if (_menuLayer != null)
                {
                    CloseMenu();
                }
                SyncKeyboardCaptureLayer(false);
            }
            else
            {
                bool shouldCaptureKeyboard = behavior.IsKeyboardModeActive && _menuLayer == null;
                SyncKeyboardCaptureLayer(shouldCaptureKeyboard);
            }

            _viewModel.RefreshFromBehavior(behavior, _menuLayer != null);
        }

        public InputContext GetActiveInputContext()
        {
            ScreenLayer focused = ScreenManager.FocusedLayer;
            if (_menuLayer != null && (object)focused == _menuLayer)
            {
                return _menuLayer.Input;
            }
            if (_keyboardLayer != null && (object)focused == _keyboardLayer)
            {
                return _keyboardLayer.Input;
            }

            MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
            if (screen?.SceneLayer != null && (focused == null || (object)focused == screen.SceneLayer))
            {
                return screen.SceneLayer.Input;
            }

            return null;
        }

        public void ToggleMenu()
        {
            if (_menuLayer != null)
            {
                CloseMenu();
            }
            else
            {
                OpenMenu();
            }
        }

        public void OpenMenu()
        {
            if (_isFinalized || _menuLayer != null) return;
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior == null || !behavior.IsLocalPlayerHoldingLute) return;

            MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
            if (screen == null || _viewModel == null) return;

            try
            {
                SyncKeyboardCaptureLayer(false);
                _viewModel.RebuildTrackLists(behavior, ensureDocsFolder: true);
                _viewModel.RefreshFromBehavior(behavior, isMenuOpen: true);

                _menuLayer = new GauntletLayer("DWDN_MinstrelMenu", ViewOrderPriority);
                _menuLayer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _menuMovie = _menuLayer.LoadMovie("DWDN_MinstrelMenu", _viewModel);
                if (_menuMovie != null)
                {
                    screen.AddLayer(_menuLayer);
                    ScreenManager.TrySetFocus(_menuLayer);
                }
                else
                {
                    Debug.Print("[DWDN Minstrel] Failed to load Gauntlet prefab 'DWDN_MinstrelMenu'.");
                    CloseMenu();
                }
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN Minstrel] OpenMenu failed: " + ex.Message);
                CloseMenu();
            }
        }

        public void CloseMenu()
        {
            if (_menuLayer != null)
            {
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
                }
                _menuMovie = null;
                _menuLayer = null;
            }

            if (_viewModel != null)
            {
                _viewModel.RefreshFromBehavior(DWDN_MinstrelBehavior.Instance, isMenuOpen: false);
            }
        }

        private void SyncKeyboardCaptureLayer(bool shouldCapture)
        {
            if (shouldCapture)
            {
                if (_keyboardLayer == null && !_isFinalized)
                {
                    MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
                    if (screen != null)
                    {
                        _keyboardLayer = new GauntletLayer("DWDN_MinstrelKeyboard", ViewOrderPriority - 2);
                        _keyboardLayer.InputRestrictions.SetInputRestrictions(false, InputUsageMask.Keyboardkeys);
                        screen.AddLayer(_keyboardLayer);
                        ScreenManager.TrySetFocus(_keyboardLayer);
                    }
                }
            }
            else if (_keyboardLayer != null)
            {
                MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
                try
                {
                    _keyboardLayer.InputRestrictions.ResetInputRestrictions();
                    if ((object)ScreenManager.FocusedLayer == _keyboardLayer)
                    {
                        ScreenManager.TryLoseFocus(_keyboardLayer);
                    }
                    screen?.RemoveLayer(_keyboardLayer);
                }
                catch
                {
                }
                _keyboardLayer = null;
            }
        }

        private void TeardownAllLayers()
        {
            CloseMenu();
            SyncKeyboardCaptureLayer(false);

            if (_hudLayer != null)
            {
                MissionScreen screen = MissionScreen ?? (ScreenManager.TopScreen as MissionScreen);
                try
                {
                    if (_hudMovie != null)
                    {
                        _hudLayer.ReleaseMovie(_hudMovie);
                    }
                    screen?.RemoveLayer(_hudLayer);
                }
                catch
                {
                }
                _hudMovie = null;
                _hudLayer = null;
            }

            if (_viewModel != null)
            {
                _viewModel.OnFinalize();
                _viewModel = null;
            }
        }
    }
}
#endif
