using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Common.Admin;
using DWDN_Script.Common.Network;

namespace DWDN_Script.Client.UI.Admin
{
    public class DWDN_AdminPanelVM : ViewModel
    {
        private readonly DWDN_AdminMissionView _owner;
        private string _titleText = "DWDN ADMIN TOOLS v2";
        private string _subtitleText = "Гибридная Панель Управления Сервером и Ивентами";
        private string _searchText = "";
        private string _playerCountText = "Игроков: 0";
        private string _commandText = "";
        private string _broadcastText = "";
        private string _serverStatusText = "Статус: Готов к работе.";
        private string _selectedPlayerId = "";
        private string _selectedPlayerLabel = "Цель не выбрана (кликните «Выбрать» в списке)";
        private string _teamFilter = "all"; // all, attacker, defender, spectator
        private bool _hasPlayers;
        private bool _hasSelectedPlayer;
        private float _refreshTimer;

        // Вкладки
        private int _activeTab = 0; // 0=Players, 1=Combat, 2=Artillery, 3=Server

        // Серверные флаги
        private int _artilleryLimitTeam1 = 3;
        private int _artilleryLimitTeam2 = 3;
        private bool _isEventPaused = false;
        private bool _isWarmupDamageEnabled = true;

        private readonly List<DWDN_AdminPlayerRowVM> _allPlayers = new List<DWDN_AdminPlayerRowVM>();

        [DataSourceProperty]
        public string TitleText
        {
            get => _titleText;
            set { _titleText = value; OnPropertyChangedWithValue(value, "TitleText"); }
        }

        [DataSourceProperty]
        public string SubtitleText
        {
            get => _subtitleText;
            set { _subtitleText = value; OnPropertyChangedWithValue(value, "SubtitleText"); }
        }

        [DataSourceProperty]
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (_searchText != value)
                {
                    _searchText = value ?? "";
                    OnPropertyChangedWithValue(value, "SearchText");
                    ApplyFilter();
                }
            }
        }

        [DataSourceProperty]
        public string PlayerCountText
        {
            get => _playerCountText;
            set { _playerCountText = value; OnPropertyChangedWithValue(value, "PlayerCountText"); }
        }

        [DataSourceProperty]
        public string CommandText
        {
            get => _commandText;
            set { _commandText = value ?? ""; OnPropertyChangedWithValue(value, "CommandText"); }
        }

        [DataSourceProperty]
        public string BroadcastText
        {
            get => _broadcastText;
            set { _broadcastText = value ?? ""; OnPropertyChangedWithValue(value, "BroadcastText"); }
        }

        [DataSourceProperty]
        public string ServerStatusText
        {
            get => _serverStatusText;
            set { _serverStatusText = value; OnPropertyChangedWithValue(value, "ServerStatusText"); }
        }

        [DataSourceProperty]
        public string SelectedPlayerLabel
        {
            get => _selectedPlayerLabel;
            set { _selectedPlayerLabel = value; OnPropertyChangedWithValue(value, "SelectedPlayerLabel"); }
        }

        [DataSourceProperty]
        public bool HasPlayers
        {
            get => _hasPlayers;
            set { _hasPlayers = value; OnPropertyChangedWithValue(value, "HasPlayers"); }
        }

        [DataSourceProperty]
        public bool HasSelectedPlayer
        {
            get => _hasSelectedPlayer;
            set { _hasSelectedPlayer = value; OnPropertyChangedWithValue(value, "HasSelectedPlayer"); }
        }

        [DataSourceProperty] public bool IsTabPlayers => _activeTab == 0;
        [DataSourceProperty] public bool IsTabCombat => _activeTab == 1;
        [DataSourceProperty] public bool IsTabArtillery => _activeTab == 2;
        [DataSourceProperty] public bool IsTabServer => _activeTab == 3;

        [DataSourceProperty]
        public string Team1Label => DWDN_AdminMissionView.GetTeamLabel(BattleSideEnum.Attacker);

        [DataSourceProperty]
        public string Team2Label => DWDN_AdminMissionView.GetTeamLabel(BattleSideEnum.Defender);

        [DataSourceProperty]
        public string BringTeam1ButtonText => $"Призвать {Team1Label} строем";

        [DataSourceProperty]
        public string BringTeam2ButtonText => $"Призвать {Team2Label} строем";

        [DataSourceProperty]
        public string HealTeam1ButtonText => $"Исцелить {Team1Label}";

        [DataSourceProperty]
        public string HealTeam2ButtonText => $"Исцелить {Team2Label}";

        [DataSourceProperty]
        public string ArtilleryLimitTeam1Text => $"{Team1Label}: {_artilleryLimitTeam1} шт.";

        [DataSourceProperty]
        public string ArtilleryLimitTeam2Text => $"{Team2Label}: {_artilleryLimitTeam2} шт.";

        [DataSourceProperty]
        public string EventPauseButtonText => _isEventPaused ? "Ивент-пауза: ВКЛ (Снять)" : "Ивент-пауза: ВЫКЛ (Заморозить всех)";

        [DataSourceProperty]
        public string WarmupDamageButtonText => _isWarmupDamageEnabled ? "Урон на разминке: ВКЛ (Отключить)" : "Урон на разминке: ВЫКЛ (Включить)";

        [DataSourceProperty]
        public MBBindingList<DWDN_AdminPlayerRowVM> PlayerRows { get; } = new MBBindingList<DWDN_AdminPlayerRowVM>();

        public DWDN_AdminPanelVM(DWDN_AdminMissionView owner)
        {
            _owner = owner;
            RefreshPlayers();
        }

        public void SyncConfigFromServer(int artilleryLimitTeam1, int artilleryLimitTeam2, bool eventPause, bool warmupDamageEnabled)
        {
            _artilleryLimitTeam1 = artilleryLimitTeam1;
            _artilleryLimitTeam2 = artilleryLimitTeam2;
            _isEventPaused = eventPause;
            _isWarmupDamageEnabled = warmupDamageEnabled;
            OnPropertyChanged("Team1Label");
            OnPropertyChanged("Team2Label");
            OnPropertyChanged("BringTeam1ButtonText");
            OnPropertyChanged("BringTeam2ButtonText");
            OnPropertyChanged("HealTeam1ButtonText");
            OnPropertyChanged("HealTeam2ButtonText");
            OnPropertyChanged("ArtilleryLimitTeam1Text");
            OnPropertyChanged("ArtilleryLimitTeam2Text");
            OnPropertyChanged("EventPauseButtonText");
            OnPropertyChanged("WarmupDamageButtonText");
        }

        public void UpdateServerStatus(string message)
        {
            ServerStatusText = "Ответ сервера: " + (message ?? "");
        }

        public void SelectPlayer(string playerId, string playerName)
        {
            _selectedPlayerId = playerId ?? "";
            HasSelectedPlayer = !string.IsNullOrEmpty(_selectedPlayerId);
            SelectedPlayerLabel = HasSelectedPlayer
                ? $"Выбрана цель: {playerName} (ID: {_selectedPlayerId})"
                : "Цель не выбрана (кликните «Выбрать» в списке)";
        }

        private void SetActiveTab(int tabIndex)
        {
            _activeTab = tabIndex;
            OnPropertyChanged("IsTabPlayers");
            OnPropertyChanged("IsTabCombat");
            OnPropertyChanged("IsTabArtillery");
            OnPropertyChanged("IsTabServer");
        }

        public void ExecuteSelectTabPlayers() => SetActiveTab(0);
        public void ExecuteSelectTabCombat() => SetActiveTab(1);
        public void ExecuteSelectTabArtillery() => SetActiveTab(2);
        public void ExecuteSelectTabServer() => SetActiveTab(3);

        public void ExecuteFilterAll() { _teamFilter = "all"; ApplyFilter(); }
        public void ExecuteFilterAttacker() { _teamFilter = "attacker"; ApplyFilter(); }
        public void ExecuteFilterDefender() { _teamFilter = "defender"; ApplyFilter(); }
        public void ExecuteFilterSpectator() { _teamFilter = "spectator"; ApplyFilter(); }

        public void Tick(float dt)
        {
            _refreshTimer += dt;
            if (_refreshTimer >= 1.5f)
            {
                _refreshTimer = 0f;
                RefreshPlayers();
            }
        }

        public void RefreshPlayers()
        {
            _allPlayers.Clear();
            if (GameNetwork.NetworkPeers != null)
            {
                foreach (var peer in GameNetwork.NetworkPeers)
                {
                    if (peer == null || peer.IsServerPeer) continue;

                    string id = peer.VirtualPlayer?.Id.ToString() ?? "-";
                    string name = peer.UserName ?? "Unknown";
                    string teamKey = "spectator";
                    string team = "Зритель";
                    var mp = peer.GetComponent<MissionPeer>();
                    if (mp?.Team != null)
                    {
                        if (mp.Team.Side == BattleSideEnum.Attacker) { team = Team1Label; teamKey = "attacker"; }
                        else if (mp.Team.Side == BattleSideEnum.Defender) { team = Team2Label; teamKey = "defender"; }
                    }

                    string status = (peer.ControlledAgent != null && peer.ControlledAgent.IsActive()) ? "Жив" : "Мертв";
                    int ping = (int)Math.Round(peer.AveragePingInMilliseconds);

                    _allPlayers.Add(new DWDN_AdminPlayerRowVM(this, id, name, team, teamKey, status, ping));
                }
            }

            ApplyFilter();
        }

        private void ApplyFilter()
        {
            PlayerRows.Clear();
            string q = (_searchText ?? "").Trim();

            foreach (var row in _allPlayers)
            {
                if (_teamFilter != "all" && row.TeamKey != _teamFilter)
                    continue;

                if (!string.IsNullOrEmpty(q) &&
                    row.PlayerName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    row.PlayerId.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                PlayerRows.Add(row);
            }

            PlayerCountText = $"Игроков: {PlayerRows.Count} / {_allPlayers.Count}";
            HasPlayers = PlayerRows.Count > 0;
        }

        public void SendAction(string action, string targetId = "", string arg = "")
        {
            try
            {
                GameNetwork.BeginModuleEventAsClient();
                GameNetwork.WriteMessage(new RequestAdminActionMessage(action, targetId, arg));
                GameNetwork.EndModuleEventAsClient();
            }
            catch (Exception ex)
            {
                UpdateServerStatus($"Ошибка отправки: {ex.Message}");
            }
        }

        // --- Общие / Окно ---
        public void ExecuteClose() => _owner?.ClosePanel();
        public void ExecuteRefresh() => RefreshPlayers();

        // --- Расширенные действия над выбранным игроком ---
        private void SendSelected(string action, string arg = "")
        {
            if (!HasSelectedPlayer)
            {
                UpdateServerStatus("Сначала выберите игрока кнопкой «Выбрать» в списке.");
                return;
            }
            SendAction(action, _selectedPlayerId, arg);
        }

        public void ExecuteSelectedResupply() => SendSelected(DWDN_AdminProtocol.Resupply);
        public void ExecuteSelectedAmmo() => SendSelected(DWDN_AdminProtocol.Ammo);
        public void ExecuteSelectedRepair() => SendSelected(DWDN_AdminProtocol.Repair);
        public void ExecuteSelectedGiveHorse() => SendSelected(DWDN_AdminProtocol.GiveHorse);
        public void ExecuteSelectedDismount() => SendSelected(DWDN_AdminProtocol.Dismount);
        public void ExecuteSelectedDisarm() => SendSelected(DWDN_AdminProtocol.Disarm);
        public void ExecuteSelectedSwitchTeam() => SendSelected(DWDN_AdminProtocol.SwitchTeam);
        public void ExecuteSelectedSpectate() => SendSelected(DWDN_AdminProtocol.Spectate);
        public void ExecuteSelectedMute() => SendSelected(DWDN_AdminProtocol.Mute);
        public void ExecuteSelectedUnmute() => SendSelected(DWDN_AdminProtocol.Unmute);
        public void ExecuteSelectedSpeedFast() => SendSelected(DWDN_AdminProtocol.Speed, "1.5");
        public void ExecuteSelectedSpeedNormal() => SendSelected(DWDN_AdminProtocol.Speed, "1.0");

        // --- Вкладка Бой и Телепорты ---
        public void ExecuteBringAll() => SendAction(DWDN_AdminProtocol.BringAll);
        public void ExecuteBringTeam1() => SendAction(DWDN_AdminProtocol.Bring, "team1");
        public void ExecuteBringTeam2() => SendAction(DWDN_AdminProtocol.Bring, "team2");
        public void ExecuteResupplyMe() => SendAction(DWDN_AdminProtocol.Resupply, "me");
        public void ExecuteResupplyAll() => SendAction(DWDN_AdminProtocol.ResupplyAll);
        public void ExecuteHealMe() => SendAction(DWDN_AdminProtocol.Heal, "me");
        public void ExecuteHealAll() => SendAction(DWDN_AdminProtocol.HealAll);
        public void ExecuteHealTeam1() => SendAction(DWDN_AdminProtocol.Heal, "team1");
        public void ExecuteHealTeam2() => SendAction(DWDN_AdminProtocol.Heal, "team2");
        public void ExecuteAmmoAll() => SendAction(DWDN_AdminProtocol.AmmoAll);
        public void ExecuteRepairAll() => SendAction(DWDN_AdminProtocol.RepairAll);
        public void ExecuteGodMe() => SendAction(DWDN_AdminProtocol.God, "me");
        public void ExecuteGodAllOff() => SendAction(DWDN_AdminProtocol.GodAllOff);
        public void ExecuteMark() => SendAction(DWDN_AdminProtocol.Mark);
        public void ExecuteRecallMe() => SendAction(DWDN_AdminProtocol.Recall, "me");
        public void ExecuteRecallAll() => SendAction(DWDN_AdminProtocol.Recall, "all");
        public void ExecuteToggleEventPause() => SendAction(DWDN_AdminProtocol.EventPause, "", (!_isEventPaused).ToString());
        public void ExecuteKillBots() => SendAction(DWDN_AdminProtocol.KillBots);
        public void ExecuteKillAllOthers() => SendAction(DWDN_AdminProtocol.KillAll);
        public void ExecuteSpeedMe10() => SendAction(DWDN_AdminProtocol.Speed, "me", "1.0");
        public void ExecuteSpeedMe15() => SendAction(DWDN_AdminProtocol.Speed, "me", "1.5");
        public void ExecuteSpeedMe20() => SendAction(DWDN_AdminProtocol.Speed, "me", "2.0");

        // --- Вкладка Артиллерия ---
        public void ExecuteSpawnMangonel() => SendAction(DWDN_AdminProtocol.SpawnCannon, "", "mangonel");
        public void ExecuteSpawnBallista() => SendAction(DWDN_AdminProtocol.SpawnCannon, "", "ballista");
        public void ExecuteClearCannons() => SendAction(DWDN_AdminProtocol.ClearCannons);
        public void ExecuteListCannons() => SendAction(DWDN_AdminProtocol.Cannons);
        public void ExecuteArtyLimitTeam1Decrease()
        {
            int next = Math.Max(DWDN_AdminProtocol.MinArtilleryLimit, _artilleryLimitTeam1 - 1);
            SendAction(DWDN_AdminProtocol.ArtyLimitTeam1, "", next.ToString());
        }
        public void ExecuteArtyLimitTeam1Increase()
        {
            int next = Math.Min(DWDN_AdminProtocol.MaxArtilleryLimit, _artilleryLimitTeam1 + 1);
            SendAction(DWDN_AdminProtocol.ArtyLimitTeam1, "", next.ToString());
        }
        public void ExecuteArtyLimitTeam2Decrease()
        {
            int next = Math.Max(DWDN_AdminProtocol.MinArtilleryLimit, _artilleryLimitTeam2 - 1);
            SendAction(DWDN_AdminProtocol.ArtyLimitTeam2, "", next.ToString());
        }
        public void ExecuteArtyLimitTeam2Increase()
        {
            int next = Math.Min(DWDN_AdminProtocol.MaxArtilleryLimit, _artilleryLimitTeam2 + 1);
            SendAction(DWDN_AdminProtocol.ArtyLimitTeam2, "", next.ToString());
        }

        // --- Вкладка Сервер и Консоль ---
        public void ExecuteEndWarmup() => SendAction(DWDN_AdminProtocol.EndWarmup);
        public void ExecuteExtendWarmup() => SendAction(DWDN_AdminProtocol.ExtendWarmup);
        public void ExecuteEndRound() => SendAction(DWDN_AdminProtocol.EndRound);
        public void ExecuteToggleWarmupDamage() => SendAction(DWDN_AdminProtocol.WarmupDamage, "", (!_isWarmupDamageEnabled).ToString());

        public void ExecuteSendBroadcast()
        {
            string msg = (_broadcastText ?? "").Trim();
            if (!string.IsNullOrEmpty(msg))
            {
                SendAction(DWDN_AdminProtocol.Broadcast, "", msg);
                BroadcastText = "";
            }
        }

        public void ExecuteSendCommand()
        {
            string cmd = (_commandText ?? "").Trim();
            if (!string.IsNullOrEmpty(cmd))
            {
                SendAction(cmd);
                CommandText = "";
            }
        }
    }

    public class DWDN_AdminPlayerRowVM : ViewModel
    {
        private readonly DWDN_AdminPanelVM _parent;

        public string PlayerId { get; }
        public string TeamKey { get; }

        [DataSourceProperty] public string PlayerName { get; }
        [DataSourceProperty] public string TeamName { get; }
        [DataSourceProperty] public string StatusText { get; }
        [DataSourceProperty] public string PingText { get; }

        public DWDN_AdminPlayerRowVM(DWDN_AdminPanelVM parent, string id, string name, string team, string teamKey, string status, int ping)
        {
            _parent = parent;
            PlayerId = id;
            TeamKey = teamKey;
            PlayerName = name;
            TeamName = team;
            StatusText = status;
            PingText = $"{ping} ms";
        }

        public void ExecuteSelect() => _parent.SelectPlayer(PlayerId, PlayerName);
        public void ExecuteHeal() => _parent.SendAction(DWDN_AdminProtocol.Heal, PlayerId);
        public void ExecuteGodMode() => _parent.SendAction(DWDN_AdminProtocol.God, PlayerId);
        public void ExecuteTeleport() => _parent.SendAction(DWDN_AdminProtocol.Goto, PlayerId);
        public void ExecuteBring() => _parent.SendAction(DWDN_AdminProtocol.Bring, PlayerId);
        public void ExecuteFreeze() => _parent.SendAction(DWDN_AdminProtocol.Freeze, PlayerId);
        public void ExecuteSlay() => _parent.SendAction(DWDN_AdminProtocol.Slay, PlayerId);
        public void ExecuteKick() => _parent.SendAction(DWDN_AdminProtocol.Kick, PlayerId, "Kicked by Admin");
        public void ExecuteBan() => _parent.SendAction(DWDN_AdminProtocol.Ban, PlayerId, "Banned by Admin");
    }
}
