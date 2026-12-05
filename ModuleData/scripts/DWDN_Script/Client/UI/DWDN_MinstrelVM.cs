#if !SERVER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaleWorlds.Library;
using DWDN_Script.Client.Audio;
using DWDN_Script.Common.Behaviors;

namespace DWDN_Script.Client.UI
{
    public sealed class DWDN_MinstrelTrackItemVM : ViewModel
    {
        private readonly Action<DWDN_MinstrelTrackItemVM> _onSelect;
        private bool _isSelected;

        public int TrackIndex { get; }
        public string FilePath { get; }
        public bool IsValid { get; }
        public bool IsCustom => TrackIndex < 0;

        public DWDN_MinstrelTrackItemVM(int trackIndex, string filePath, string title, string subtitle,
            bool isValid, Action<DWDN_MinstrelTrackItemVM> onSelect, bool isHornMode)
        {
            TrackIndex = trackIndex;
            FilePath = filePath;
            Title = DWDN_MinstrelCustomMidiCatalog.FormatMenuTitle(title, IsCustom);
            DisplayTitle = DWDN_MinstrelVM.TruncateDisplayText(Title, isHornMode ? 42 : 72);
            Subtitle = subtitle;
            IsValid = isValid;
            _onSelect = onSelect;
        }

        public string Title { get; }

        [DataSourceProperty]
        public string DisplayTitle { get; }

        [DataSourceProperty]
        public string Subtitle { get; }

        [DataSourceProperty]
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChangedWithValue(value, nameof(IsSelected));
            }
        }

        public void ExecuteSelect() => _onSelect(this);
    }

    public sealed class DWDN_MinstrelVM : ViewModel
    {
        private readonly DWDN_MinstrelView _view;
        private readonly List<DWDN_MinstrelTrackItemVM> _tracks = new List<DWDN_MinstrelTrackItemVM>();
        private DWDN_MinstrelTrackItemVM _selectedTrack;
        private string _searchQuery = "";
        private string _catalogError = "";
        private bool _isHudVisible;
        private bool _isHornMode;
        private string _statusText = "";
        private string _hintsText = "";
        private string _errorText = "";
        private bool _hasError;
        private string _pauseButtonText = "Пауза";
        private string _currentTrackDisplay = "—";
        private string _playbackTimeDisplay = "00:00 / 00:00";
        private bool _canPlaySelected;
        private bool _canPause;

        public DWDN_MinstrelVM(DWDN_MinstrelView view)
        {
            _view = view;
        }

        [DataSourceProperty]
        public bool IsHudVisible
        {
            get => _isHudVisible;
            private set
            {
                if (_isHudVisible == value) return;
                _isHudVisible = value;
                OnPropertyChangedWithValue(value, nameof(IsHudVisible));
            }
        }

        [DataSourceProperty]
        public bool IsHornMode
        {
            get => _isHornMode;
            private set
            {
                if (_isHornMode == value) return;
                _isHornMode = value;
                OnPropertyChangedWithValue(value, nameof(IsHornMode));
                OnPropertyChangedWithValue(IsLuteMode, nameof(IsLuteMode));
                OnPropertyChangedWithValue(MenuTitle, nameof(MenuTitle));
            }
        }

        [DataSourceProperty]
        public string StatusText
        {
            get => _statusText;
            private set
            {
                if (_statusText == value) return;
                _statusText = value;
                OnPropertyChangedWithValue(value, nameof(StatusText));
            }
        }

        [DataSourceProperty]
        public string HintsText
        {
            get => _hintsText;
            private set
            {
                if (_hintsText == value) return;
                _hintsText = value;
                OnPropertyChangedWithValue(value, nameof(HintsText));
            }
        }

        [DataSourceProperty]
        public string ErrorText
        {
            get => _errorText;
            private set
            {
                if (_errorText == value) return;
                _errorText = value;
                OnPropertyChangedWithValue(value, nameof(ErrorText));
            }
        }

        [DataSourceProperty]
        public bool HasError
        {
            get => _hasError;
            private set
            {
                if (_hasError == value) return;
                _hasError = value;
                OnPropertyChangedWithValue(value, nameof(HasError));
            }
        }

        [DataSourceProperty]
        public string PauseButtonText
        {
            get => _pauseButtonText;
            private set
            {
                if (_pauseButtonText == value) return;
                _pauseButtonText = value;
                OnPropertyChangedWithValue(value, nameof(PauseButtonText));
            }
        }

        [DataSourceProperty]
        public string CurrentTrackDisplay
        {
            get => _currentTrackDisplay;
            private set
            {
                if (_currentTrackDisplay == value) return;
                _currentTrackDisplay = value;
                OnPropertyChangedWithValue(value, nameof(CurrentTrackDisplay));
            }
        }

        [DataSourceProperty]
        public string PlaybackTimeDisplay
        {
            get => _playbackTimeDisplay;
            private set
            {
                if (_playbackTimeDisplay == value) return;
                _playbackTimeDisplay = value;
                OnPropertyChangedWithValue(value, nameof(PlaybackTimeDisplay));
            }
        }

        [DataSourceProperty]
        public bool CanPlaySelected
        {
            get => _canPlaySelected;
            private set
            {
                if (_canPlaySelected == value) return;
                _canPlaySelected = value;
                OnPropertyChangedWithValue(value, nameof(CanPlaySelected));
            }
        }

        [DataSourceProperty]
        public bool CanPause
        {
            get => _canPause;
            private set
            {
                if (_canPause == value) return;
                _canPause = value;
                OnPropertyChangedWithValue(value, nameof(CanPause));
            }
        }

        [DataSourceProperty]
        public bool IsLuteMode => !IsHornMode;

        [DataSourceProperty]
        public string MenuTitle => IsHornMode ? "Боевой горн" : "Лютня";

        [DataSourceProperty]
        public MBBindingList<DWDN_MinstrelTrackItemVM> FilteredTracks { get; } =
            new MBBindingList<DWDN_MinstrelTrackItemVM>();

        [DataSourceProperty]
        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                value = value ?? string.Empty;
                if (_searchQuery == value) return;
                _searchQuery = value;
                OnPropertyChangedWithValue(value, nameof(SearchQuery));
                ApplyTrackFilter();
            }
        }

        public void RefreshFromBehavior(DWDN_MinstrelBehavior behavior)
        {
            IsHudVisible = behavior?.IsLocalPlayerInInstrumentPlayMode == true;
            if (!IsHudVisible) return;

            IsHornMode = behavior.ActiveLocalInstrumentProfile?.UsesCompactHornMenu == true;
            StatusText = TruncateDisplayText(behavior.GetLocalStatusLabel(), 40);
            HintsText = IsHornMode
                ? "[RMB] Signals   [P] Play/Stop   [O] Next"
                : behavior.IsKeyboardModeActive
                    ? "[Z..M / Q..I] Notes   [ [ / ] ] Octave   [K / Esc] Exit   [RMB] Menu"
                    : "[RMB / L] Menu   [P] Play/Stop   [O] Next   [K] Keyboard";

            ErrorText = string.IsNullOrEmpty(behavior.LastStatusError) ? _catalogError : behavior.LastStatusError;
            HasError = !string.IsNullOrEmpty(ErrorText);
            PauseButtonText = behavior.IsLocalPaused ? "Продолжить" : "Пауза";
            CanPause = behavior.LocalTrackDurationSeconds > 0;
            CurrentTrackDisplay = CanPause ? TruncateDisplayText(behavior.LocalTrackTitle, IsHornMode ? 26 : 58) : "—";
            PlaybackTimeDisplay = $"{FormatTime(behavior.LocalElapsedSeconds)} / {FormatTime(behavior.LocalTrackDurationSeconds)}";
        }

        public void RebuildTrackLists(DWDN_MinstrelBehavior behavior)
        {
            IsHornMode = behavior.ActiveLocalInstrumentProfile?.UsesCompactHornMenu == true;
            string selectedPath = _selectedTrack?.FilePath;
            _tracks.Clear();
            _catalogError = string.Empty;

            var builtin = behavior.GetBuiltinTracks();
            for (int i = 0; i < builtin.Count; i++)
            {
                var track = builtin[i];
                _tracks.Add(new DWDN_MinstrelTrackItemVM(i, track.FilePath, track.Title,
                    FormatTime(track.DurationSeconds), true, SelectAndPlayTrack, IsHornMode));
            }

            if (IsLuteMode)
            {
                string directory = DWDN_MinstrelCustomMidiCatalog.GetDocumentsMidiDirectory();
                try
                {
                    if (string.IsNullOrEmpty(directory))
                        throw new IOException("The Documents folder is unavailable.");

                    Directory.CreateDirectory(directory);
                    var directories = new[] { new KeyValuePair<string, string>(directory, "Documents") };
                    foreach (var track in DWDN_MinstrelCustomMidiCatalog.ScanDirectories(directories))
                    {
                        _tracks.Add(new DWDN_MinstrelTrackItemVM(-1, track.FilePath, track.Title,
                            track.IsValid ? FormatTime(track.DurationSeconds) : track.ErrorMessage,
                            track.IsValid, SelectAndPlayTrack, IsHornMode));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _catalogError = "Could not read the custom MIDI folder: " + ex.Message;
                }
            }

            SelectTrack(_tracks.Find(track => string.Equals(track.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase)));
            ApplyTrackFilter();
        }

        private void ApplyTrackFilter()
        {
            FilteredTracks.Clear();
            DWDN_MinstrelTrackItemVM firstPlayable = null;

            foreach (var track in _tracks)
            {
                if (!DWDN_MinstrelCustomMidiCatalog.MatchesMenuSearch(track.Title, SearchQuery))
                    continue;

                FilteredTracks.Add(track);
                if (firstPlayable == null && track.IsValid)
                    firstPlayable = track;
            }

            if (_selectedTrack == null || !FilteredTracks.Contains(_selectedTrack))
                SelectTrack(firstPlayable);
        }

        private void SelectAndPlayTrack(DWDN_MinstrelTrackItemVM track)
        {
            SelectTrack(track);
            ExecutePlaySelected();
        }

        private void SelectTrack(DWDN_MinstrelTrackItemVM track)
        {
            if (_selectedTrack != null) _selectedTrack.IsSelected = false;
            _selectedTrack = track;
            if (track != null) track.IsSelected = true;
            CanPlaySelected = track?.IsValid == true;
        }

        internal static string TruncateDisplayText(string text, int maxLength)
        {
            string singleLine = (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ')
                .Replace('\u0085', ' ').Replace('\u2028', ' ').Replace('\u2029', ' ');
            if (singleLine.Length <= maxLength)
                return singleLine;

            int[] elements = StringInfo.ParseCombiningCharacters(singleLine);
            return elements.Length <= maxLength
                ? singleLine
                : singleLine.Substring(0, elements[maxLength - 1]).TrimEnd() + "…";
        }

        private static string FormatTime(double seconds)
        {
            int wholeSeconds = (int)Math.Max(0, seconds);
            return $"{wholeSeconds / 60:00}:{wholeSeconds % 60:00}";
        }

        public void ExecutePlaySelected()
        {
            var behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior?.IsLocalPlayerInInstrumentPlayMode != true || _selectedTrack?.IsValid != true)
                return;

            if (_selectedTrack.IsCustom)
                behavior.PlayCustomMidiFile(_selectedTrack.FilePath);
            else
                behavior.PlayBuiltinTrackByIndex(_selectedTrack.TrackIndex);

            RefreshFromBehavior(behavior);
        }

        public void ExecuteTogglePause()
        {
            var behavior = DWDN_MinstrelBehavior.Instance;
            behavior?.TogglePauseLocal();
            RefreshFromBehavior(behavior);
        }

        public void ExecuteStop()
        {
            var behavior = DWDN_MinstrelBehavior.Instance;
            behavior?.StopLocalPlayback();
            RefreshFromBehavior(behavior);
        }

        public void ExecuteRefreshCustom()
        {
            var behavior = DWDN_MinstrelBehavior.Instance;
            if (behavior?.ActiveLocalInstrumentProfile?.UsesCompactHornMenu != false) return;
            behavior.ClearStatusError();
            RebuildTrackLists(behavior);
            RefreshFromBehavior(behavior);
        }

        public void ExecuteClearSearch() => SearchQuery = string.Empty;
        public void ExecuteClose() => _view.CloseMenu();
    }
}
#endif
