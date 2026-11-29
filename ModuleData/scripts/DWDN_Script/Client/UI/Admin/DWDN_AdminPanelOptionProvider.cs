using System;
using System.Collections.Generic;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Multiplayer.Admin;
using DWDN_Script.Common.Admin;
using DWDN_Script.Common.Network;

namespace DWDN_Script.Client.UI.Admin
{
    /// <summary>
    /// Гибридный провайдер опций DWDN для стандартной нативной панели Esc -> Admin Panel.
    /// Реализует публичные интерфейсы TaleWorlds (IAdminPanelOptionProvider) без рефлексии и без замены нативного UI.
    /// </summary>
    public sealed class DWDN_AdminPanelOptionProvider : IAdminPanelOptionProvider
    {
        private readonly MBList<IAdminPanelOptionGroup> _groups = new MBList<IAdminPanelOptionGroup>();
        private readonly Dictionary<string, IAdminPanelOption> _optionsById = new Dictionary<string, IAdminPanelOption>();
        private readonly Dictionary<string, IAdminPanelAction> _actionsById = new Dictionary<string, IAdminPanelAction>();

        private readonly DWDN_NumericAdminOption _artilleryLimitTeam1Option;
        private readonly DWDN_NumericAdminOption _artilleryLimitTeam2Option;
        private readonly DWDN_ToggleAdminOption _eventPauseOption;
        private readonly DWDN_ToggleAdminOption _warmupDamageOption;

        public DWDN_AdminPanelOptionProvider()
        {
            var group = new DWDN_AdminOptionGroup("dwdn_admin_group", new TextObject("{=!}DWDN Admin Tools"));

            string team1Label = DWDN_AdminMissionView.GetTeamLabel(TaleWorlds.Core.BattleSideEnum.Attacker);
            string team2Label = DWDN_AdminMissionView.GetTeamLabel(TaleWorlds.Core.BattleSideEnum.Defender);

            // 1. Числовые опции: раздельный лимит артиллерии для Атаки и Защиты
            _artilleryLimitTeam1Option = new DWDN_NumericAdminOption(
                "dwdn_artillery_limit_team1",
                $"DWDN: Лимит артиллерии — {team1Label}",
                $"Максимальное число активных орудий для команды {team1Label}.",
                DWDN_AdminMissionView.CurrentArtilleryLimitTeam1,
                3,
                DWDN_AdminProtocol.MinArtilleryLimit,
                DWDN_AdminProtocol.MaxArtilleryLimit);
            RegisterOption(group, _artilleryLimitTeam1Option);

            _artilleryLimitTeam2Option = new DWDN_NumericAdminOption(
                "dwdn_artillery_limit_team2",
                $"DWDN: Лимит артиллерии — {team2Label}",
                $"Максимальное число активных орудий для команды {team2Label}.",
                DWDN_AdminMissionView.CurrentArtilleryLimitTeam2,
                3,
                DWDN_AdminProtocol.MinArtilleryLimit,
                DWDN_AdminProtocol.MaxArtilleryLimit);
            RegisterOption(group, _artilleryLimitTeam2Option);

            // 2. Переключатель: Ивент-пауза (глобальная заморозка)
            _eventPauseOption = new DWDN_ToggleAdminOption(
                "dwdn_event_pause",
                "DWDN: Ивент-пауза (заморозка всех)",
                "Замораживает передвижение и урон всех бойцов для построений и брифингов.",
                DWDN_AdminMissionView.IsEventPaused,
                false);
            RegisterOption(group, _eventPauseOption);

            // 3. Переключатель: Урон на разминке
            _warmupDamageOption = new DWDN_ToggleAdminOption(
                "dwdn_warmup_damage",
                "DWDN: Урон на разминке",
                "Если отключено, бойцы не получают урон во время фазы разминки.",
                DWDN_AdminMissionView.IsWarmupDamageEnabled,
                true);
            RegisterOption(group, _warmupDamageOption);

            // 4. Кнопка перехода в расширенную DWDN-панель
            RegisterAction(group, new DWDN_AdminAction(
                "dwdn_open_full_panel",
                "Открыть расширенную панель DWDN [F10]",
                "Закрывает нативное окно и открывает полную панель управления игроками, телепортами и артиллерией.",
                () =>
                {
                    Mission.Current?.GetMissionBehavior<MultiplayerAdminComponent>()?.ChangeAdminMenuActiveState(false);
                    DWDN_AdminMissionView.Instance?.OpenPanel();
                }));

            // 5. Быстрые действия прямо из нативной панели
            RegisterAction(group, new DWDN_AdminAction(
                "dwdn_quick_heal_all",
                "DWDN: Исцелить всех игроков",
                "Восстанавливает HP, щиты и боезапас всем живым игрокам.",
                () => SendAdminCommand(DWDN_AdminProtocol.HealAll)));

            RegisterAction(group, new DWDN_AdminAction(
                "dwdn_quick_clear_cannons",
                "DWDN: Удалить всю артиллерию",
                "Убирает все развёрнутые онагры и баллисты с поля боя.",
                () => SendAdminCommand(DWDN_AdminProtocol.ClearCannons)));

            RegisterAction(group, new DWDN_AdminAction(
                "dwdn_quick_kill_bots",
                "DWDN: Уничтожить всех ботов",
                "Мгновенно устраняет всех ботов в текущей миссии.",
                () => SendAdminCommand(DWDN_AdminProtocol.KillBots)));

            _groups.Add(group);
        }

        private void RegisterOption(DWDN_AdminOptionGroup group, IAdminPanelOption option)
        {
            group.AddOption(option);
            _optionsById[option.UniqueId] = option;
        }

        private void RegisterAction(DWDN_AdminOptionGroup group, IAdminPanelAction action)
        {
            group.AddAction(action);
            _actionsById[action.UniqueId] = action;
        }

        public MBReadOnlyList<IAdminPanelOptionGroup> GetOptionGroups() => _groups;

        public IAdminPanelOption GetOptionWithId(string id)
        {
            return id != null && _optionsById.TryGetValue(id, out var opt) ? opt : null;
        }

        public IAdminPanelAction GetActionWithId(string id)
        {
            return id != null && _actionsById.TryGetValue(id, out var act) ? act : null;
        }

        public void ApplyOptions()
        {
            if (_artilleryLimitTeam1Option.IsDirty)
            {
                int val = _artilleryLimitTeam1Option.GetValue();
                SendAdminCommand(DWDN_AdminProtocol.ArtyLimitTeam1, "", val.ToString());
                _artilleryLimitTeam1Option.CommitValue();
            }

            if (_artilleryLimitTeam2Option.IsDirty)
            {
                int val = _artilleryLimitTeam2Option.GetValue();
                SendAdminCommand(DWDN_AdminProtocol.ArtyLimitTeam2, "", val.ToString());
                _artilleryLimitTeam2Option.CommitValue();
            }

            if (_eventPauseOption.IsDirty)
            {
                bool val = _eventPauseOption.GetValue();
                SendAdminCommand(DWDN_AdminProtocol.EventPause, "", val.ToString());
                _eventPauseOption.CommitValue();
            }

            if (_warmupDamageOption.IsDirty)
            {
                bool val = _warmupDamageOption.GetValue();
                SendAdminCommand(DWDN_AdminProtocol.WarmupDamage, "", val.ToString());
                _warmupDamageOption.CommitValue();
            }
        }

        public void OnTick(float dt) { }

        public void OnFinalize()
        {
            foreach (var g in _groups)
            {
                g.OnFinalize();
            }
        }

        private static void SendAdminCommand(string action, string target = "", string arg = "")
        {
            try
            {
                GameNetwork.BeginModuleEventAsClient();
                GameNetwork.WriteMessage(new RequestAdminActionMessage(action, target, arg));
                GameNetwork.EndModuleEventAsClient();
            }
            catch (Exception ex)
            {
                Debug.Print($"[DWDN AdminProvider] Failed to send '{action}': {ex.Message}");
            }
        }

        private sealed class DWDN_AdminOptionGroup : IAdminPanelOptionGroup
        {
            private readonly MBList<IAdminPanelOption> _options = new MBList<IAdminPanelOption>();
            private readonly MBList<IAdminPanelAction> _actions = new MBList<IAdminPanelAction>();

            public string UniqueId { get; }
            public bool RequiresRestart => false;
            public TextObject Name { get; }
            public MBReadOnlyList<IAdminPanelOption> Options => _options;
            public MBReadOnlyList<IAdminPanelAction> Actions => _actions;

            public DWDN_AdminOptionGroup(string uniqueId, TextObject name)
            {
                UniqueId = uniqueId;
                Name = name;
            }

            public void AddOption(IAdminPanelOption option) => _options.Add(option);
            public void AddAction(IAdminPanelAction action) => _actions.Add(action);
            public void OnFinalize() { }
        }

        private sealed class DWDN_AdminAction : IAdminPanelAction
        {
            private readonly Action _callback;

            public string UniqueId { get; }
            public string Name { get; }
            public string Description { get; }

            public DWDN_AdminAction(string uniqueId, string name, string description, Action callback)
            {
                UniqueId = uniqueId;
                Name = name;
                Description = description;
                _callback = callback;
            }

            public bool GetIsAvailable() => true;
            public bool GetIsDisabled(out string reason) { reason = string.Empty; return false; }
            public void OnActionExecuted() => _callback?.Invoke();
        }

        private sealed class DWDN_ToggleAdminOption : IAdminPanelOption<bool>
        {
            private bool _initialValue;
            private bool _currentValue;
            private readonly bool _defaultValue;
            private Action _onRefresh;

            public string UniqueId { get; }
            public string Name { get; }
            public string Description { get; }
            public bool RequiresMissionRestart => false;
            public bool IsRequired => false;
            public bool IsDirty => _currentValue != _initialValue;
            public bool CanRevertToDefaultValue => _currentValue != _defaultValue;

            public DWDN_ToggleAdminOption(string uniqueId, string name, string description, bool initialValue, bool defaultValue)
            {
                UniqueId = uniqueId;
                Name = name;
                Description = description;
                _initialValue = initialValue;
                _currentValue = initialValue;
                _defaultValue = defaultValue;
            }

            public bool GetValue() => _currentValue;
            public void SetValue(bool value) { _currentValue = value; _onRefresh?.Invoke(); }
            public void CommitValue() { _initialValue = _currentValue; _onRefresh?.Invoke(); }
            public bool GetIsAvailable() => true;
            public bool GetIsDisabled(out string reason) { reason = string.Empty; return false; }
            public void RevertChanges() { _currentValue = _initialValue; _onRefresh?.Invoke(); }
            public void RestoreDefaults() { _currentValue = _defaultValue; _onRefresh?.Invoke(); }
            public void SetOnRefreshCallback(Action callback) => _onRefresh = callback;
        }

        private sealed class DWDN_NumericAdminOption : IAdminPanelNumericOption
        {
            private int _initialValue;
            private int _currentValue;
            private readonly int _defaultValue;
            private readonly int _min;
            private readonly int _max;
            private Action _onRefresh;

            public string UniqueId { get; }
            public string Name { get; }
            public string Description { get; }
            public bool RequiresMissionRestart => false;
            public bool IsRequired => false;
            public bool IsDirty => _currentValue != _initialValue;
            public bool CanRevertToDefaultValue => _currentValue != _defaultValue;

            public DWDN_NumericAdminOption(string uniqueId, string name, string description, int initialValue, int defaultValue, int min, int max)
            {
                UniqueId = uniqueId;
                Name = name;
                Description = description;
                _min = min;
                _max = max;
                _initialValue = Math.Max(min, Math.Min(max, initialValue));
                _currentValue = _initialValue;
                _defaultValue = defaultValue;
            }

            public int GetValue() => _currentValue;
            public void SetValue(int value) { _currentValue = Math.Max(_min, Math.Min(_max, value)); _onRefresh?.Invoke(); }
            public void CommitValue() { _initialValue = _currentValue; _onRefresh?.Invoke(); }
            public int? GetMinimumValue() => _min;
            public int? GetMaximumValue() => _max;
            public bool GetIsAvailable() => true;
            public bool GetIsDisabled(out string reason) { reason = string.Empty; return false; }
            public void RevertChanges() { _currentValue = _initialValue; _onRefresh?.Invoke(); }
            public void RestoreDefaults() { _currentValue = _defaultValue; _onRefresh?.Invoke(); }
            public void SetOnRefreshCallback(Action callback) => _onRefresh = callback;
        }
    }
}
