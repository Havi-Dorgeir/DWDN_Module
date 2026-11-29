namespace DWDN_Script.Common.Admin
{
    /// <summary>
    /// Единый контракт административных действий DWDN Admin Tools для клиента и сервера.
    /// Исключает расхождения в строковых идентификаторах между Gauntlet UI, нативной Admin Panel и сервером.
    /// </summary>
    public static class DWDN_AdminProtocol
    {
        // Авторизация и конфиг
        public const string Login = "login";
        public const string RequestConfig = "request_config";

        // Действия над игроками
        public const string Heal = "heal";
        public const string HealAll = "heal_all";
        public const string Resupply = "resupply";
        public const string ResupplyAll = "resupply_all";
        public const string Ammo = "ammo";
        public const string AmmoAll = "ammo_all";
        public const string Repair = "repair";
        public const string RepairAll = "repair_all";
        public const string God = "god";
        public const string GodAllOff = "god_all_off";
        public const string Freeze = "freeze";
        public const string Disarm = "disarm";
        public const string Dismount = "dismount";
        public const string GiveHorse = "givehorse";
        public const string Speed = "speed";
        public const string Slay = "slay";
        public const string KillAll = "kill_all";
        public const string KillBots = "kill_bots";
        public const string Goto = "goto";
        public const string Bring = "bring";
        public const string BringAll = "bring_all";
        public const string Mark = "mark";
        public const string Recall = "recall";
        public const string SwitchTeam = "switchteam";
        public const string Spectate = "spectate";
        public const string Mute = "mute";
        public const string Unmute = "unmute";
        public const string Kick = "kick";
        public const string Ban = "ban";

        // Ивент-правила и сервер
        public const string EventPause = "event_pause";
        public const string WarmupDamage = "warmup_damage";
        public const string EndWarmup = "end_warmup";
        public const string ExtendWarmup = "extend_warmup";
        public const string EndRound = "end_round";
        public const string Map = "map";
        public const string Broadcast = "broadcast";
        public const string Alert = "alert";

        // Артиллерия DWDN
        public const string SpawnCannon = "spawncannon";
        public const string ClearCannons = "clearcannons";
        public const string ArtyLimit = "artylimit";
        public const string ArtyLimitTeam1 = "artylimit_team1";
        public const string ArtyLimitTeam2 = "artylimit_team2";
        public const string Cannons = "cannons";

        // Границы настроек
        public const int MinArtilleryLimit = 0;
        public const int MaxArtilleryLimit = 10;
    }
}
