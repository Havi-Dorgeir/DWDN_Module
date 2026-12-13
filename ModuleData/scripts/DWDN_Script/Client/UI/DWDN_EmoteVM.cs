#if !SERVER
using System;
using System.Collections.Generic;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Common.Emotes;

namespace DWDN_Script.Client.UI
{
    public sealed class DWDN_EmoteItemVM : ViewModel
    {
        private readonly Action<int> _onSelect;
        private readonly int _emoteIndex;
        private string _displayName;
        private string _badgeText;
        private bool _hasBadge;
        private bool _isEnabled;

        public DWDN_EmoteItemVM(DWDN_EmoteDefinition emote, bool isAgentMounted, Action<int> onSelect)
        {
            _emoteIndex = emote.Index;
            _onSelect = onSelect;
            _displayName = emote.DisplayName;
            _isEnabled = emote.AllowMounted || !isAgentMounted;

            if (!_isEnabled)
            {
                _badgeText = "Только пешком";
                _hasBadge = true;
            }
            else if (emote.Voice != DWDN_EmoteVoiceKind.None)
            {
                _badgeText = "Крик";
                _hasBadge = true;
            }
            else
            {
                _badgeText = string.Empty;
                _hasBadge = false;
            }
        }

        [DataSourceProperty]
        public string DisplayName
        {
            get => _displayName;
            set
            {
                if (value != _displayName)
                {
                    _displayName = value;
                    OnPropertyChangedWithValue(value, nameof(DisplayName));
                }
            }
        }

        [DataSourceProperty]
        public string BadgeText
        {
            get => _badgeText;
            set
            {
                if (value != _badgeText)
                {
                    _badgeText = value;
                    OnPropertyChangedWithValue(value, nameof(BadgeText));
                }
            }
        }

        [DataSourceProperty]
        public bool HasBadge
        {
            get => _hasBadge;
            set
            {
                if (value != _hasBadge)
                {
                    _hasBadge = value;
                    OnPropertyChangedWithValue(value, nameof(HasBadge));
                }
            }
        }

        [DataSourceProperty]
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (value != _isEnabled)
                {
                    _isEnabled = value;
                    OnPropertyChangedWithValue(value, nameof(IsEnabled));
                }
            }
        }

        public void ExecuteSelect()
        {
            if (!_isEnabled)
                return;

            _onSelect?.Invoke(_emoteIndex);
        }
    }

    public sealed class DWDN_EmoteVM : ViewModel
    {
        private readonly Action<int> _onTriggerEmote;
        private readonly Action _onClose;

        private bool _isCategoryWheelVisible = true;
        private bool _isEmoteListVisible;
        private string _activeCategoryTitle = string.Empty;
        private MBBindingList<DWDN_EmoteItemVM> _emotes = new MBBindingList<DWDN_EmoteItemVM>();

        public DWDN_EmoteVM(Action<int> onTriggerEmote, Action onClose)
        {
            _onTriggerEmote = onTriggerEmote;
            _onClose = onClose;
        }

        [DataSourceProperty]
        public bool IsCategoryWheelVisible
        {
            get => _isCategoryWheelVisible;
            set
            {
                if (value != _isCategoryWheelVisible)
                {
                    _isCategoryWheelVisible = value;
                    OnPropertyChangedWithValue(value, nameof(IsCategoryWheelVisible));
                }
            }
        }

        [DataSourceProperty]
        public bool IsEmoteListVisible
        {
            get => _isEmoteListVisible;
            set
            {
                if (value != _isEmoteListVisible)
                {
                    _isEmoteListVisible = value;
                    OnPropertyChangedWithValue(value, nameof(IsEmoteListVisible));
                }
            }
        }

        [DataSourceProperty]
        public string ActiveCategoryTitle
        {
            get => _activeCategoryTitle;
            set
            {
                if (value != _activeCategoryTitle)
                {
                    _activeCategoryTitle = value;
                    OnPropertyChangedWithValue(value, nameof(ActiveCategoryTitle));
                }
            }
        }

        [DataSourceProperty]
        public MBBindingList<DWDN_EmoteItemVM> Emotes
        {
            get => _emotes;
            set
            {
                if (value != _emotes)
                {
                    _emotes = value;
                    OnPropertyChangedWithValue(value, nameof(Emotes));
                }
            }
        }

        public void ResetToCategoryWheel()
        {
            Emotes.Clear();
            ActiveCategoryTitle = string.Empty;
            IsEmoteListVisible = false;
            IsCategoryWheelVisible = true;
        }

        public void OpenCategory(DWDN_EmoteCategory category)
        {
            bool mounted = Agent.Main != null && Agent.Main.HasMount;
            Emotes.Clear();

            string title = category.ToString();
            var categories = DWDN_EmoteCatalog.Categories;
            for (int i = 0; i < categories.Count; i++)
            {
                if (categories[i].Category == category)
                {
                    title = categories[i].DisplayName;
                    break;
                }
            }

            List<DWDN_EmoteDefinition> items = DWDN_EmoteCatalog.GetByCategory(category);
            for (int i = 0; i < items.Count; i++)
            {
                Emotes.Add(new DWDN_EmoteItemVM(items[i], mounted, OnEmoteItemSelected));
            }

            ActiveCategoryTitle = title;
            IsCategoryWheelVisible = false;
            IsEmoteListVisible = true;
        }

        private void OnEmoteItemSelected(int emoteIndex)
        {
            _onTriggerEmote?.Invoke(emoteIndex);
            _onClose?.Invoke();
        }

        public void ExecuteSelectCheering() => OpenCategory(DWDN_EmoteCategory.Cheering);
        public void ExecuteSelectApplauseDance() => OpenCategory(DWDN_EmoteCategory.ApplauseDance);
        public void ExecuteSelectStances() => OpenCategory(DWDN_EmoteCategory.Stances);
        public void ExecuteSelectIdle() => OpenCategory(DWDN_EmoteCategory.Idle);
        public void ExecuteSelectWork() => OpenCategory(DWDN_EmoteCategory.Work);
        public void ExecuteSelectSocial() => OpenCategory(DWDN_EmoteCategory.Social);

        public void ExecuteBackToWheel() => ResetToCategoryWheel();

        public void ExecuteCancelEmote()
        {
            _onTriggerEmote?.Invoke(DWDN_EmoteCatalog.CancelEmoteIndex);
            _onClose?.Invoke();
        }

        public void ExecuteClose()
        {
            _onClose?.Invoke();
        }
    }
}
#endif
