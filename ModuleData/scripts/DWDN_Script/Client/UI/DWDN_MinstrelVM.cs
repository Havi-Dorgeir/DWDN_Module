#if !SERVER
using System;
using System.Collections.Generic;
using TaleWorlds.Library;
using DWDN_Script.Client.Audio;
using DWDN_Script.Common.Behaviors;
using DWDN_Script.Common.Minstrel;

namespace DWDN_Script.Client.UI
{
    public sealed class DWDN_MinstrelTrackItemVM : ViewModel
    {
        private readonly Action<DWDN_MinstrelTrackItemVM> _onSelect;
        private string _title = "";
        private string _subtitle = "";
        private bool _isValid = true;
        private bool _isSelected;
        private string _statusColor = "#F1F5F9FF";

        public int TrackIndex { get; }
        public string Id { get; }
        public string FilePath { get; }
        public bool IsCustom { get; }

        public DWDN_MinstrelTrackItemVM(
            int trackIndex,
            string id,
            string title,
            string subtitle,
            string filePath,
            bool isCustom,
            bool isValid,
            Action<DWDN_MinstrelTrackItemVM> onSelect)
        {
            TrackIndex = trackIndex;
            Id = id ?? "";
            FilePath = filePath ?? "";
            IsCustom = isCustom;
            _title = title ?? id ?? "";
            _subtitle = subtitle ?? "";
            _isValid = isValid;
            _statusColor = isValid ? "#F1F5F9FF" : "#F87171FF";
            _onSelect = onSelect;
        }

        [DataSourceProperty]
        public string Title
        {
            get => _title;
            set { if (_title != value) { _title = value; OnPropertyChangedWithValue(value, nameof(Title)); } }
        }

        [DataSourceProperty]
        public string Subtitle
        {
            get => _subtitle;
            set { if (_subtitle != value) { _subtitle = value; OnPropertyChangedWithValue(value, nameof(Subtitle)); } }
        }

        [DataSourceProperty]
        public bool IsValid
        {
            get => _isValid;
            set { if (_isValid != value) { _isValid = value; OnPropertyChangedWithValue(value, nameof(IsValid)); } }
        }

        [DataSourceProperty]
        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChangedWithValue(value, nameof(IsSelected)); } }
        }

        [DataSourceProperty]
        public string StatusColor
        {
            get => _statusColor;
            set { if (_statusColor != value) { _statusColor = value; OnPropertyChangedWithValue(value, nameof(StatusColor)); } }
        }

        public void ExecuteSelect()
        {
            _onSelect?.Invoke(this);
        }
    }

    /// <summary>
    /// ViewModel for the compact Minstrel HUD strip and music-selection overlay menu.
    /// </summary>
    public sealed class DWDN_MinstrelVM : ViewModel
    {
        private readonly DWDN_MinstrelView _view;

        private bool _isHudVisible;
        private bool _isMenuOpen;
        private bool _isKeyboardActive;
        private bool _hasError;
        private bool _hasNoCustomTracks = true;
        private string _statusText = "Лютня готова";
        private string _hintsText = "[P] Играть/Стоп  [O] След.  [L] Меню  [K] Клавиатура";
        private string _errorText = "";
        private string _customFolderHint = "";
        private string _keyboardButtonText = "Режим клавиатуры: ВЫКЛ [K]";
        private string _octaveText = "Октава: 0 (C3 - C5)";

        private MBBindingList<DWDN_MinstrelTrackItemVM> _builtinTracks = new MBBindingList<DWDN_MinstrelTrackItemVM>();
        private MBBindingList<DWDN_MinstrelTrackItemVM> _customTracks = new MBBindingList<DWDN_MinstrelTrackItemVM>();

        public DWDN_MinstrelVM(DWDN_MinstrelView view)
        {
            _view = view;
            string docsDir = DWDN_MinstrelCustomMidiCatalog.GetDocumentsMidiDirectory();
            _customFolderHint = string.IsNullOrEmpty(docsDir)
                ? "Папка: ModuleData\\Audio\\CustomMidi\\"
                : "Папка: Documents\\Mount and Blade II Bannerlord\\DWDN_Midi\\";
        }

        [DataSourceProperty]
        public bool IsHudVisible
        {
            get => _isHudVisible;
            set { if (_isHudVisible != value) { _isHudVisible = value; OnPropertyChangedWithValue(value, nameof(IsHudVisible)); } }
        }

        [DataSourceProperty]
        public bool IsMenuOpen
        {
            get => _isMenuOpen;
            set { if (_isMenuOpen != value) { _isMenuOpen = value; OnPropertyChangedWithValue(value, nameof(IsMenuOpen)); } }
        }

        [DataSourceProperty]
        public bool IsKeyboardActive
        {
            get => _isKeyboardActive;
            set { if (_isKeyboardActive != value) { _isKeyboardActive = value; OnPropertyChangedWithValue(value, nameof(IsKeyboardActive)); } }
        }

        [DataSourceProperty]
        public bool HasError
        {
            get => _hasError;
            set { if (_hasError != value) { _hasError = value; OnPropertyChangedWithValue(value, nameof(HasError)); } }
        }

        [DataSourceProperty]
        public bool HasNoCustomTracks
        {
            get => _hasNoCustomTracks;
            set { if (_hasNoCustomTracks != value) { _hasNoCustomTracks = value; OnPropertyChangedWithValue(value, nameof(HasNoCustomTracks)); } }
        }

        [DataSourceProperty]
        public string StatusText
        {
            get => _statusText;
            set { if (_statusText != value) { _statusText = value; OnPropertyChangedWithValue(value, nameof(StatusText)); } }
        }

        [DataSourceProperty]
        public string HintsText
        {
            get => _hintsText;
            set { if (_hintsText != value) { _hintsText = value; OnPropertyChangedWithValue(value, nameof(HintsText)); } }
        }

        [DataSourceProperty]
        public string ErrorText
        {
            get => _errorText;
            set { if (_errorText != value) { _errorText = value; OnPropertyChangedWithValue(value, nameof(ErrorText)); } }
        }

        [DataSourceProperty]
        public string CustomFolderHint
        {
            get => _customFolderHint;
            set { if (_customFolderHint != value) { _customFolderHint = value; OnPropertyChangedWithValue(value, nameof(CustomFolderHint)); } }
        }

        [DataSourceProperty]
        public string KeyboardButtonText
        {
            get => _keyboardButtonText;
            set { if (_keyboardButtonText != value) { _keyboardButtonText = value; OnPropertyChangedWithValue(value, nameof(KeyboardButtonText)); } }
        }

        [DataSourceProperty]
        public string OctaveText
        {
            get => _octaveText;
            set { if (_octaveText != value) { _octaveText = value; OnPropertyChangedWithValue(value, nameof(OctaveText)); } }
        }

        [DataSourceProperty]
        public MBBindingList<DWDN_MinstrelTrackItemVM> BuiltinTracks
        {
            get => _builtinTracks;
            set { if (_builtinTracks != value) { _builtinTracks = value; OnPropertyChangedWithValue(value, nameof(BuiltinTracks)); } }
        }

        [DataSourceProperty]
        public MBBindingList<DWDN_MinstrelTrackItemVM> CustomTracks
        {
            get => _customTracks;
            set { if (_customTracks != value) { _customTracks = value; OnPropertyChangedWithValue(value, nameof(CustomTracks)); } }
        }

        public void RefreshFromBehavior(DWDN_MinstrelBehavior behavior, bool isMenuOpen)
        {
            if (behavior == null || !behavior.IsLocalPlayerHoldingLute)
            {
                IsHudVisible = false;
                IsMenuOpen = false;
                IsKeyboardActive = false;
                HasError = false;
                ErrorText = "";
                return;
            }

            IsHudVisible = true;
            IsMenuOpen = isMenuOpen;
            IsKeyboardActive = behavior.IsKeyboardModeActive;
            StatusText = behavior.GetLocalStatusLabel();

            string err = behavior.LastStatusError ?? "";
            ErrorText = err;
            HasError = !string.IsNullOrEmpty(err);

            if (behavior.IsKeyboardModeActive)
            {
                HintsText = "[Z..M / Q..I] Ноты   [ [ / ] ] Октава   [K / Esc] Выход";
                KeyboardButtonText = "Режим клавиатуры: ВКЛ [K]";
            }
            else
            {
                HintsText = "[P] Играть/Стоп   [O] След.   [L] Меню   [K] Клавиатура";
                KeyboardButtonText = "Режим клавиатуры: ВЫКЛ [K]";
            }

            OctaveText = string.Format("Октава: {0:+#;-#;0} ({1})",
                behavior.OctaveShift,
                DWDN_MinstrelKeyboardMap.FormatOctaveRange(behavior.OctaveShift));
        }

        public void RebuildTrackLists(DWDN_MinstrelBehavior behavior, bool ensureDocsFolder)
        {
            BuiltinTracks.Clear();
            CustomTracks.Clear();

            if (behavior == null) return;

            IReadOnlyList<DWDN_MinstrelTrackInfo> builtin = behavior.GetBuiltinTracks();
            for (int i = 0; i < builtin.Count; i++)
            {
                DWDN_MinstrelTrackInfo t = builtin[i];
                int durSec = t.Song != null ? (int)Math.Round(t.Song.DurationSeconds) : 0;
                string sub = string.Format("GM {0}  •  {1}:{2:00}", t.Program, durSec / 60, durSec % 60);
                BuiltinTracks.Add(new DWDN_MinstrelTrackItemVM(
                    i,
                    t.Id,
                    string.Format("{0}. {1}", i + 1, t.Title),
                    sub,
                    t.FullPath,
                    isCustom: false,
                    isValid: true,
                    onSelect: OnTrackItemClicked));
            }

            string moduleRoot = behavior.GetAudioModuleRoot();
            List<DWDN_CustomMidiEntry> custom = DWDN_MinstrelCustomMidiCatalog.ScanDefaultDirectories(
                moduleRoot,
                ensureDocumentsFolder: ensureDocsFolder);

            for (int i = 0; i < custom.Count; i++)
            {
                DWDN_CustomMidiEntry c = custom[i];
                string sub;
                if (c.IsValid)
                {
                    int durSec = (int)Math.Round(c.DurationSeconds);
                    sub = string.Format("{0}  •  {1}:{2:00}", c.SourceLabel, durSec / 60, durSec % 60);
                }
                else
                {
                    sub = string.Format("{0}  •  [Повреждён] {1}", c.SourceLabel, c.ErrorMessage);
                }

                CustomTracks.Add(new DWDN_MinstrelTrackItemVM(
                    -1,
                    c.Id,
                    c.IsValid ? c.Title : ("[!] " + c.Title),
                    sub,
                    c.FilePath,
                    isCustom: true,
                    isValid: c.IsValid,
                    onSelect: OnTrackItemClicked));
            }

            HasNoCustomTracks = CustomTracks.Count == 0;
        }

        private void OnTrackItemClicked(DWDN_MinstrelTrackItemVM item)
        {
            if (item == null) return;
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior == null) return;

            if (item.IsCustom)
            {
                behavior.PlayCustomMidiFile(item.FilePath);
            }
            else
            {
                behavior.PlayBuiltinTrackByIndex(item.TrackIndex);
            }

            RefreshFromBehavior(behavior, IsMenuOpen);
        }

        public void ExecuteCloseMenu()
        {
            _view?.CloseMenu();
        }

        public void ExecuteStop()
        {
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            behavior?.StopLocalPlayback();
            RefreshFromBehavior(behavior, IsMenuOpen);
        }

        public void ExecuteToggleKeyboardMode()
        {
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior == null) return;

            bool enable = !behavior.IsKeyboardModeActive;
            behavior.SetKeyboardMode(enable);
            if (enable)
            {
                _view?.CloseMenu();
            }
            RefreshFromBehavior(behavior, IsMenuOpen);
        }

        public void ExecuteRefreshCustomMidi()
        {
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior == null) return;
            behavior.ClearStatusError();
            RebuildTrackLists(behavior, ensureDocsFolder: true);
            RefreshFromBehavior(behavior, IsMenuOpen);
        }

        public void ExecuteOctaveDown()
        {
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            behavior?.ShiftOctave(-1);
            RefreshFromBehavior(behavior, IsMenuOpen);
        }

        public void ExecuteOctaveUp()
        {
            DWDN_MinstrelBehavior behavior = DWDN_MinstrelBehavior.Instance;
            behavior?.ShiftOctave(1);
            RefreshFromBehavior(behavior, IsMenuOpen);
        }
    }
}
#endif
