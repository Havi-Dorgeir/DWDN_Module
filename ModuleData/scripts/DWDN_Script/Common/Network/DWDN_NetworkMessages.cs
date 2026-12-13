using System;
using System.Collections.Generic;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Network.Messages;
using DWDN_Script.Common.Duchies;
using DWDN_Script.Common.Minstrel;

namespace DWDN_Script.Common.Network
{
    /// <summary>
    /// Сетевой пакет: запрос игрока на отцепку коня и перевод артиллерии в боевое положение.
    /// Отправляется клиентом на сервер при нажатии [F] возле упряжи/сцепки.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestDeployArtilleryMessage : GameNetworkMessage
    {
        public int EngineId { get; set; }

        public RequestDeployArtilleryMessage() { }
        public RequestDeployArtilleryMessage(int engineId)
        {
            EngineId = engineId;
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(EngineId, CompressionBasic.DebugIntNonCompressionInfo);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            EngineId = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"RequestDeployArtilleryMessage: EngineId={EngineId}";
    }

    /// <summary>
    /// Сетевой пакет: запрос игрока на сцепку или отцепку коня (двустороннее действие).
    /// Отправляется клиентом на сервер при удержании [F] на дышле орудия.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestToggleArtilleryHitchMessage : GameNetworkMessage
    {
        public int EngineId { get; set; }
        public int HorseAgentIndex { get; set; } = -1;
        public bool Attach { get; set; }

        public RequestToggleArtilleryHitchMessage() { }
        public RequestToggleArtilleryHitchMessage(int engineId, int horseAgentIndex, bool attach)
        {
            EngineId = engineId;
            HorseAgentIndex = horseAgentIndex;
            Attach = attach;
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(EngineId, CompressionBasic.DebugIntNonCompressionInfo);
            WriteAgentIndexToPacket(HorseAgentIndex);
            WriteBoolToPacket(Attach);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            EngineId = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            HorseAgentIndex = ReadAgentIndexFromPacket(ref bufferReadValid);
            Attach = ReadBoolFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"RequestToggleArtilleryHitchMessage: EngineId={EngineId}, Horse={HorseAgentIndex}, Attach={Attach}";
    }

    /// <summary>
    /// Сетевой пакет: полная рекурсивная синхронизация MissionObjectId всех вложенных
    /// узлов осадного орудия (StandingPoint, SiegeMachineStonePile, ammo_pos и др.) от сервера к клиентам.
    /// Также передает индекс упряжной лошади и флаг использования ванильной тележки.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncArtilleryDescendantsMessage : GameNetworkMessage
    {
        public int EngineId { get; set; }
        public MissionObjectId RootObjectId { get; set; }
        public string PrefabName { get; set; } = "";
        public int TeamSide { get; set; }
        public MatrixFrame Frame { get; set; }
        public int HorseAgentIndex { get; set; } = -1;
        public bool UsesCart { get; set; }
        public List<MissionObjectId> DescendantObjectIds { get; set; } = new List<MissionObjectId>();

        public SyncArtilleryDescendantsMessage() { }
        public SyncArtilleryDescendantsMessage(int engineId, MissionObjectId rootObjectId, string prefabName, int teamSide, MatrixFrame frame, int horseAgentIndex, bool usesCart, List<MissionObjectId> descendantObjectIds)
        {
            EngineId = engineId;
            RootObjectId = rootObjectId;
            PrefabName = prefabName ?? "";
            TeamSide = teamSide;
            Frame = frame;
            HorseAgentIndex = horseAgentIndex;
            UsesCart = usesCart;
            DescendantObjectIds = descendantObjectIds ?? new List<MissionObjectId>();
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(EngineId, CompressionBasic.DebugIntNonCompressionInfo);
            WriteMissionObjectIdToPacket(RootObjectId);
            WriteStringToPacket(PrefabName ?? "");
            WriteIntToPacket(TeamSide, CompressionBasic.DebugIntNonCompressionInfo);
            WriteMatrixFrameToPacket(Frame);
            WriteAgentIndexToPacket(HorseAgentIndex);
            WriteBoolToPacket(UsesCart);
            int count = DescendantObjectIds?.Count ?? 0;
            WriteIntToPacket(count, CompressionBasic.DebugIntNonCompressionInfo);
            for (int i = 0; i < count; i++)
            {
                WriteMissionObjectIdToPacket(DescendantObjectIds[i]);
            }
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            EngineId = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            RootObjectId = ReadMissionObjectIdFromPacket(ref bufferReadValid);
            PrefabName = ReadStringFromPacket(ref bufferReadValid);
            TeamSide = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            Frame = ReadMatrixFrameFromPacket(ref bufferReadValid);
            HorseAgentIndex = ReadAgentIndexFromPacket(ref bufferReadValid);
            UsesCart = ReadBoolFromPacket(ref bufferReadValid);
            int count = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            DescendantObjectIds = new List<MissionObjectId>(count);
            for (int i = 0; i < count; i++)
            {
                DescendantObjectIds.Add(ReadMissionObjectIdFromPacket(ref bufferReadValid));
            }
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncArtilleryDescendantsMessage: EngineId={EngineId}, Prefab={PrefabName}, Horse={HorseAgentIndex}, Cart={UsesCart}, Children={DescendantObjectIds.Count}";
    }

    /// <summary>
    /// Сетевой пакет: трансляция перехода орудия в боевой режим (отцепка коня, активация боеприпасов и станций огня).
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SetArtilleryCombatStateMessage : GameNetworkMessage
    {
        public int EngineId { get; set; }
        public bool IsCombatState { get; set; }
        public MatrixFrame Frame { get; set; }
        public int HorseAgentIndex { get; set; } = -1;
        public int RemainingAmmo { get; set; } = 25;

        public SetArtilleryCombatStateMessage() { }
        public SetArtilleryCombatStateMessage(int engineId, bool isCombatState, MatrixFrame frame)
        {
            EngineId = engineId;
            IsCombatState = isCombatState;
            Frame = frame;
            HorseAgentIndex = -1;
            RemainingAmmo = 25;
        }
        public SetArtilleryCombatStateMessage(int engineId, bool isCombatState, MatrixFrame frame, int horseAgentIndex, int remainingAmmo)
        {
            EngineId = engineId;
            IsCombatState = isCombatState;
            Frame = frame;
            HorseAgentIndex = horseAgentIndex;
            RemainingAmmo = remainingAmmo;
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(EngineId, CompressionBasic.DebugIntNonCompressionInfo);
            WriteBoolToPacket(IsCombatState);
            WriteMatrixFrameToPacket(Frame);
            WriteAgentIndexToPacket(HorseAgentIndex);
            WriteIntToPacket(RemainingAmmo, CompressionBasic.DebugIntNonCompressionInfo);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            EngineId = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            IsCombatState = ReadBoolFromPacket(ref bufferReadValid);
            Frame = ReadMatrixFrameFromPacket(ref bufferReadValid);
            HorseAgentIndex = ReadAgentIndexFromPacket(ref bufferReadValid);
            RemainingAmmo = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SetArtilleryCombatStateMessage: EngineId={EngineId}, Combat={IsCombatState}, Horse={HorseAgentIndex}, Ammo={RemainingAmmo}";
    }

    /// <summary>
    /// Сетевой пакет: отправка выбранного комплекта экипировки с клиента на сервер.
    /// Использует официальный Mod-атрибут Bannerlord: DefineGameNetworkMessageTypeForMod.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestCustomLoadoutMessage : GameNetworkMessage
    {
        public string DuchyId { get; set; } = "";
        public string ClassId { get; set; } = "";
        public string HeadId { get; set; } = "";
        public string CapeId { get; set; } = "";
        public string BodyId { get; set; } = "";
        public string GlovesId { get; set; } = "";
        public string LegsId { get; set; } = "";
        public string Weapon0Id { get; set; } = "";
        public string Weapon1Id { get; set; } = "";
        public string Weapon2Id { get; set; } = "";
        public string Weapon3Id { get; set; } = "";
        public string HorseId { get; set; } = "";

        public RequestCustomLoadoutMessage()
        {
        }

        public RequestCustomLoadoutMessage(DWDN_LoadoutSelection selection)
        {
            if (selection != null)
            {
                DuchyId = selection.DuchyId ?? "";
                ClassId = selection.ClassId ?? "";
                HeadId = selection.HeadId ?? "";
                CapeId = selection.CapeId ?? "";
                BodyId = selection.BodyId ?? "";
                GlovesId = selection.GlovesId ?? "";
                LegsId = selection.LegsId ?? "";
                Weapon0Id = selection.Weapon0Id ?? "";
                Weapon1Id = selection.Weapon1Id ?? "";
                Weapon2Id = selection.Weapon2Id ?? "";
                Weapon3Id = selection.Weapon3Id ?? "";
                HorseId = selection.HorseId ?? "";
            }
        }

        protected override void OnWrite()
        {
            WriteStringToPacket(DuchyId);
            WriteStringToPacket(ClassId);
            WriteStringToPacket(HeadId);
            WriteStringToPacket(CapeId);
            WriteStringToPacket(BodyId);
            WriteStringToPacket(GlovesId);
            WriteStringToPacket(LegsId);
            WriteStringToPacket(Weapon0Id);
            WriteStringToPacket(Weapon1Id);
            WriteStringToPacket(Weapon2Id);
            WriteStringToPacket(Weapon3Id);
            WriteStringToPacket(HorseId);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            DuchyId = ReadStringFromPacket(ref bufferReadValid);
            ClassId = ReadStringFromPacket(ref bufferReadValid);
            HeadId = ReadStringFromPacket(ref bufferReadValid);
            CapeId = ReadStringFromPacket(ref bufferReadValid);
            BodyId = ReadStringFromPacket(ref bufferReadValid);
            GlovesId = ReadStringFromPacket(ref bufferReadValid);
            LegsId = ReadStringFromPacket(ref bufferReadValid);
            Weapon0Id = ReadStringFromPacket(ref bufferReadValid);
            Weapon1Id = ReadStringFromPacket(ref bufferReadValid);
            Weapon2Id = ReadStringFromPacket(ref bufferReadValid);
            Weapon3Id = ReadStringFromPacket(ref bufferReadValid);
            HorseId = ReadStringFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter()
        {
            return MultiplayerMessageFilter.GameMode;
        }

        protected override string OnGetLogFormat()
        {
            return $"RequestCustomLoadoutMessage: Duchy={DuchyId}, Class={ClassId}, Horse={HorseId}, W0={Weapon0Id}, W1={Weapon1Id}, W2={Weapon2Id}, W3={Weapon3Id}, Head={HeadId}, Body={BodyId}";
        }

        public DWDN_LoadoutSelection ToSelection()
        {
            return new DWDN_LoadoutSelection
            {
                DuchyId = this.DuchyId,
                ClassId = this.ClassId,
                HeadId = this.HeadId,
                CapeId = this.CapeId,
                BodyId = this.BodyId,
                GlovesId = this.GlovesId,
                LegsId = this.LegsId,
                Weapon0Id = this.Weapon0Id,
                Weapon1Id = this.Weapon1Id,
                Weapon2Id = this.Weapon2Id,
                Weapon3Id = this.Weapon3Id,
                HorseId = this.HorseId
            };
        }
    }

    /// <summary>
    /// Сетевой пакет: запрос административного действия с клиента на сервер.
    /// Отправляется при взаимодействии с кастомной админ-панелью DWDN Admin Tools.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestAdminActionMessage : GameNetworkMessage
    {
        public string Action { get; set; } = "";
        public string TargetPlayerId { get; set; } = "";
        public string Argument { get; set; } = "";

        public RequestAdminActionMessage() { }

        public RequestAdminActionMessage(string action, string targetPlayerId = "", string argument = "")
        {
            Action = action ?? "";
            TargetPlayerId = targetPlayerId ?? "";
            Argument = argument ?? "";
        }

        protected override void OnWrite()
        {
            WriteStringToPacket(Action ?? "");
            WriteStringToPacket(TargetPlayerId ?? "");
            WriteStringToPacket(Argument ?? "");
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            Action = ReadStringFromPacket(ref bufferReadValid);
            TargetPlayerId = ReadStringFromPacket(ref bufferReadValid);
            Argument = ReadStringFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"RequestAdminActionMessage: Action={Action}, Target={TargetPlayerId}, Arg={Argument}";
    }

    /// <summary>
    /// Сетевой пакет: синхронизация статуса администратора от сервера клиенту.
    /// Позволяет клиентскому UI знать, доступны ли права модератора/администратора.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncAdminStateMessage : GameNetworkMessage
    {
        public bool IsAdmin { get; set; }

        public SyncAdminStateMessage() { }

        public SyncAdminStateMessage(bool isAdmin)
        {
            IsAdmin = isAdmin;
        }

        protected override void OnWrite()
        {
            WriteBoolToPacket(IsAdmin);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            IsAdmin = ReadBoolFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncAdminStateMessage: IsAdmin={IsAdmin}";
    }

    /// <summary>
    /// Сетевой пакет: обратная связь о результате административного действия от сервера клиенту.
    /// Используется для вывода статуса прямо в GUI-панели DWDN Admin Tools.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncAdminResultMessage : GameNetworkMessage
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";

        public SyncAdminResultMessage() { }

        public SyncAdminResultMessage(bool success, string message)
        {
            Success = success;
            Message = message ?? "";
        }

        protected override void OnWrite()
        {
            WriteBoolToPacket(Success);
            WriteStringToPacket(Message ?? "");
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            Success = ReadBoolFromPacket(ref bufferReadValid);
            Message = ReadStringFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncAdminResultMessage: Success={Success}, Message={Message}";
    }

    /// <summary>
    /// Сетевой пакет: синхронизация актуальных серверных флагов DWDN (лимит артиллерии, ивент-пауза, урон на разминке).
    /// Используется и в нативной Esc → Admin Panel, и в расширенной панели DWDN.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncAdminConfigMessage : GameNetworkMessage
    {
        public int ArtilleryLimitTeam1 { get; set; } = 3;
        public int ArtilleryLimitTeam2 { get; set; } = 3;
        public bool EventPause { get; set; }
        public bool WarmupDamageEnabled { get; set; } = true;

        public SyncAdminConfigMessage() { }

        public SyncAdminConfigMessage(int artilleryLimitTeam1, int artilleryLimitTeam2, bool eventPause, bool warmupDamageEnabled)
        {
            ArtilleryLimitTeam1 = artilleryLimitTeam1;
            ArtilleryLimitTeam2 = artilleryLimitTeam2;
            EventPause = eventPause;
            WarmupDamageEnabled = warmupDamageEnabled;
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(ArtilleryLimitTeam1, CompressionBasic.DebugIntNonCompressionInfo);
            WriteIntToPacket(ArtilleryLimitTeam2, CompressionBasic.DebugIntNonCompressionInfo);
            WriteBoolToPacket(EventPause);
            WriteBoolToPacket(WarmupDamageEnabled);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            ArtilleryLimitTeam1 = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            ArtilleryLimitTeam2 = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            EventPause = ReadBoolFromPacket(ref bufferReadValid);
            WarmupDamageEnabled = ReadBoolFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncAdminConfigMessage: ArtyT1={ArtilleryLimitTeam1}, ArtyT2={ArtilleryLimitTeam2}, EventPause={EventPause}, WarmupDamage={WarmupDamageEnabled}";
    }

    internal static class DWDN_MinstrelNetCompression
    {
        public static readonly CompressionInfo.Integer PlayMode = new CompressionInfo.Integer(0, 3, true);
        public static readonly CompressionInfo.Integer TrackIndex = new CompressionInfo.Integer(-1, DWDN_MinstrelConstants.MaxTrackIndex, true);
        public static readonly CompressionInfo.Integer Midi7Bit = new CompressionInfo.Integer(0, 127, true);
        public static readonly CompressionInfo.Integer BatchCount = new CompressionInfo.Integer(0, DWDN_MinstrelConstants.MaxNotesPerBatch, true);
        public static readonly CompressionInfo.Integer DeltaMs = new CompressionInfo.Integer(0, DWDN_MinstrelConstants.MaxDeltaMs, true);
        public static readonly CompressionInfo.Integer ElapsedMs = new CompressionInfo.Integer(0, DWDN_MinstrelConstants.MaxElapsedMs, true);

        public static int Clamp(int value, int min, int max)
        {
            return value < min ? min : (value > max ? max : value);
        }
    }

    /// <summary>
    /// Client -> Server: request to start, switch, or stop Minstrel lute playback.
    /// Built-in tracks use TrackIndex/TrackId. CustomMidi and Keyboard modes signal active stream state.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestMinstrelTrackMessage : GameNetworkMessage
    {
        public byte PlayMode { get; set; }
        public int TrackIndex { get; set; } = -1;
        public string TrackId { get; set; } = "";
        public int Program { get; set; } = DWDN_MinstrelConstants.DefaultLuteProgram;
        public int ElapsedMs { get; set; }
        public bool IsPaused { get; set; }
        public bool IsPauseUpdate { get; set; }
        public string InstrumentItemId { get; set; } = "";

        public RequestMinstrelTrackMessage() { }

        public RequestMinstrelTrackMessage(DWDN_MinstrelPlayMode playMode, int trackIndex, string trackId, int program = DWDN_MinstrelConstants.DefaultLuteProgram)
        {
            PlayMode = (byte)playMode;
            TrackIndex = trackIndex;
            TrackId = trackId ?? "";
            Program = program;
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(PlayMode, 0, 3), DWDN_MinstrelNetCompression.PlayMode);
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(TrackIndex, -1, DWDN_MinstrelConstants.MaxTrackIndex), DWDN_MinstrelNetCompression.TrackIndex);
            WriteStringToPacket(TrackId ?? "");
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(Program, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ElapsedMs, 0, DWDN_MinstrelConstants.MaxElapsedMs), DWDN_MinstrelNetCompression.ElapsedMs);
            WriteBoolToPacket(IsPaused);
            WriteBoolToPacket(IsPauseUpdate);
            WriteStringToPacket(InstrumentItemId ?? "");
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            PlayMode = (byte)ReadIntFromPacket(DWDN_MinstrelNetCompression.PlayMode, ref bufferReadValid);
            TrackIndex = ReadIntFromPacket(DWDN_MinstrelNetCompression.TrackIndex, ref bufferReadValid);
            TrackId = ReadStringFromPacket(ref bufferReadValid);
            Program = ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
            ElapsedMs = ReadIntFromPacket(DWDN_MinstrelNetCompression.ElapsedMs, ref bufferReadValid);
            IsPaused = ReadBoolFromPacket(ref bufferReadValid);
            IsPauseUpdate = ReadBoolFromPacket(ref bufferReadValid);
            InstrumentItemId = ReadStringFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"RequestMinstrelTrackMessage: Mode={PlayMode}, Index={TrackIndex}, Track={TrackId}, Prog={Program}";
    }

    /// <summary>
    /// Server -> Client: synchronizes a minstrel agent's playback state, built-in track, and elapsed offset.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncMinstrelTrackMessage : GameNetworkMessage
    {
        public int AgentIndex { get; set; } = -1;
        public byte PlayMode { get; set; }
        public int TrackIndex { get; set; } = -1;
        public string TrackId { get; set; } = "";
        public int Program { get; set; } = DWDN_MinstrelConstants.DefaultLuteProgram;
        public int ElapsedMs { get; set; }
        public bool IsPaused { get; set; }
        public bool IsPauseUpdate { get; set; }
        public string InstrumentItemId { get; set; } = "";

        public SyncMinstrelTrackMessage() { }

        public SyncMinstrelTrackMessage(
            int agentIndex,
            DWDN_MinstrelPlayMode playMode,
            int trackIndex,
            string trackId,
            int program,
            int elapsedMs)
        {
            AgentIndex = agentIndex;
            PlayMode = (byte)playMode;
            TrackIndex = trackIndex;
            TrackId = trackId ?? "";
            Program = program;
            ElapsedMs = elapsedMs;
        }

        protected override void OnWrite()
        {
            WriteAgentIndexToPacket(AgentIndex);
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(PlayMode, 0, 3), DWDN_MinstrelNetCompression.PlayMode);
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(TrackIndex, -1, DWDN_MinstrelConstants.MaxTrackIndex), DWDN_MinstrelNetCompression.TrackIndex);
            WriteStringToPacket(TrackId ?? "");
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(Program, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ElapsedMs, 0, DWDN_MinstrelConstants.MaxElapsedMs), DWDN_MinstrelNetCompression.ElapsedMs);
            WriteBoolToPacket(IsPaused);
            WriteBoolToPacket(IsPauseUpdate);
            WriteStringToPacket(InstrumentItemId ?? "");
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            AgentIndex = ReadAgentIndexFromPacket(ref bufferReadValid);
            PlayMode = (byte)ReadIntFromPacket(DWDN_MinstrelNetCompression.PlayMode, ref bufferReadValid);
            TrackIndex = ReadIntFromPacket(DWDN_MinstrelNetCompression.TrackIndex, ref bufferReadValid);
            TrackId = ReadStringFromPacket(ref bufferReadValid);
            Program = ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
            ElapsedMs = ReadIntFromPacket(DWDN_MinstrelNetCompression.ElapsedMs, ref bufferReadValid);
            IsPaused = ReadBoolFromPacket(ref bufferReadValid);
            IsPauseUpdate = ReadBoolFromPacket(ref bufferReadValid);
            InstrumentItemId = ReadStringFromPacket(ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncMinstrelTrackMessage: Agent={AgentIndex}, Mode={PlayMode}, Index={TrackIndex}, Track={TrackId}, ElapsedMs={ElapsedMs}";
    }

    /// <summary>
    /// Client -> Server: compact batch (up to 16 notes) for custom MIDI or live keyboard streaming.
    /// Neither .mid files nor SoundFont assets are ever transmitted over the network.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestMinstrelNoteBatchMessage : GameNetworkMessage
    {
        public int Program { get; set; } = DWDN_MinstrelConstants.DefaultLuteProgram;
        public List<DWDN_MinstrelNoteEvent> Notes { get; set; } = new List<DWDN_MinstrelNoteEvent>();

        public RequestMinstrelNoteBatchMessage() { }

        public RequestMinstrelNoteBatchMessage(int program, IReadOnlyList<DWDN_MinstrelNoteEvent> notes)
        {
            Program = program;
            Notes = new List<DWDN_MinstrelNoteEvent>();
            if (notes != null)
            {
                int count = Math.Min(notes.Count, DWDN_MinstrelConstants.MaxNotesPerBatch);
                for (int i = 0; i < count; i++)
                {
                    Notes.Add(notes[i]);
                }
            }
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(Program, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
            int count = Notes != null ? Math.Min(Notes.Count, DWDN_MinstrelConstants.MaxNotesPerBatch) : 0;
            WriteIntToPacket(count, DWDN_MinstrelNetCompression.BatchCount);
            for (int i = 0; i < count; i++)
            {
                DWDN_MinstrelNoteEvent ev = Notes[i];
                WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ev.Note, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
                WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ev.Velocity, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
                WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ev.DeltaMs, 0, DWDN_MinstrelConstants.MaxDeltaMs), DWDN_MinstrelNetCompression.DeltaMs);
            }
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            Program = ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
            int count = ReadIntFromPacket(DWDN_MinstrelNetCompression.BatchCount, ref bufferReadValid);
            if (!bufferReadValid || count < 0 || count > DWDN_MinstrelConstants.MaxNotesPerBatch)
            {
                Notes = new List<DWDN_MinstrelNoteEvent>();
                return false;
            }

            Notes = new List<DWDN_MinstrelNoteEvent>(count);
            for (int i = 0; i < count; i++)
            {
                byte note = (byte)ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
                byte vel = (byte)ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
                ushort delta = (ushort)ReadIntFromPacket(DWDN_MinstrelNetCompression.DeltaMs, ref bufferReadValid);
                Notes.Add(new DWDN_MinstrelNoteEvent(note, vel, delta));
            }
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"RequestMinstrelNoteBatchMessage: Prog={Program}, Count={Notes?.Count ?? 0}";
    }

    /// <summary>
    /// Server -> Client: rate-limited note batch broadcast to listeners within ~35m.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncMinstrelNoteBatchMessage : GameNetworkMessage
    {
        public int AgentIndex { get; set; } = -1;
        public int Program { get; set; } = DWDN_MinstrelConstants.DefaultLuteProgram;
        public List<DWDN_MinstrelNoteEvent> Notes { get; set; } = new List<DWDN_MinstrelNoteEvent>();

        public SyncMinstrelNoteBatchMessage() { }

        public SyncMinstrelNoteBatchMessage(int agentIndex, int program, IReadOnlyList<DWDN_MinstrelNoteEvent> notes)
        {
            AgentIndex = agentIndex;
            Program = program;
            Notes = new List<DWDN_MinstrelNoteEvent>();
            if (notes != null)
            {
                int count = Math.Min(notes.Count, DWDN_MinstrelConstants.MaxNotesPerBatch);
                for (int i = 0; i < count; i++)
                {
                    Notes.Add(notes[i]);
                }
            }
        }

        protected override void OnWrite()
        {
            WriteAgentIndexToPacket(AgentIndex);
            WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(Program, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
            int count = Notes != null ? Math.Min(Notes.Count, DWDN_MinstrelConstants.MaxNotesPerBatch) : 0;
            WriteIntToPacket(count, DWDN_MinstrelNetCompression.BatchCount);
            for (int i = 0; i < count; i++)
            {
                DWDN_MinstrelNoteEvent ev = Notes[i];
                WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ev.Note, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
                WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ev.Velocity, 0, 127), DWDN_MinstrelNetCompression.Midi7Bit);
                WriteIntToPacket(DWDN_MinstrelNetCompression.Clamp(ev.DeltaMs, 0, DWDN_MinstrelConstants.MaxDeltaMs), DWDN_MinstrelNetCompression.DeltaMs);
            }
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            AgentIndex = ReadAgentIndexFromPacket(ref bufferReadValid);
            Program = ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
            int count = ReadIntFromPacket(DWDN_MinstrelNetCompression.BatchCount, ref bufferReadValid);
            if (!bufferReadValid || count < 0 || count > DWDN_MinstrelConstants.MaxNotesPerBatch)
            {
                Notes = new List<DWDN_MinstrelNoteEvent>();
                return false;
            }

            Notes = new List<DWDN_MinstrelNoteEvent>(count);
            for (int i = 0; i < count; i++)
            {
                byte note = (byte)ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
                byte vel = (byte)ReadIntFromPacket(DWDN_MinstrelNetCompression.Midi7Bit, ref bufferReadValid);
                ushort delta = (ushort)ReadIntFromPacket(DWDN_MinstrelNetCompression.DeltaMs, ref bufferReadValid);
                Notes.Add(new DWDN_MinstrelNoteEvent(note, vel, delta));
            }
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncMinstrelNoteBatchMessage: Agent={AgentIndex}, Prog={Program}, Count={Notes?.Count ?? 0}";
    }

    /// <summary>
    /// Broadcast by server when all field artillery engines are cleared mid-mission (!clearcannons).
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class ClearArtilleryMessage : GameNetworkMessage
    {
        public ClearArtilleryMessage() { }

        protected override void OnWrite() { }

        protected override bool OnRead() => true;

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => "ClearArtilleryMessage";
    }

    /// <summary>
    /// Client-to-server request to play a DWDN emote by catalog index, or cancel (-1).
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromClient)]
    public sealed class RequestEmoteMessage : GameNetworkMessage
    {
        public int EmoteIndex { get; set; }

        public RequestEmoteMessage() { }

        public RequestEmoteMessage(int emoteIndex)
        {
            EmoteIndex = emoteIndex;
        }

        protected override void OnWrite()
        {
            WriteIntToPacket(EmoteIndex, CompressionBasic.DebugIntNonCompressionInfo);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            EmoteIndex = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"RequestEmoteMessage: EmoteIndex={EmoteIndex}";
    }

    /// <summary>
    /// Server-to-client broadcast to play the voice bound to a triggered emote.
    /// </summary>
    [DefineGameNetworkMessageTypeForMod(GameNetworkMessageSendType.FromServer)]
    public sealed class SyncEmoteVoiceMessage : GameNetworkMessage
    {
        public int AgentIndex { get; set; }
        public int EmoteIndex { get; set; }

        public SyncEmoteVoiceMessage() { }

        public SyncEmoteVoiceMessage(int agentIndex, int emoteIndex)
        {
            AgentIndex = agentIndex;
            EmoteIndex = emoteIndex;
        }

        protected override void OnWrite()
        {
            WriteAgentIndexToPacket(AgentIndex);
            WriteIntToPacket(EmoteIndex, CompressionBasic.DebugIntNonCompressionInfo);
        }

        protected override bool OnRead()
        {
            bool bufferReadValid = true;
            AgentIndex = ReadAgentIndexFromPacket(ref bufferReadValid);
            EmoteIndex = ReadIntFromPacket(CompressionBasic.DebugIntNonCompressionInfo, ref bufferReadValid);
            return bufferReadValid;
        }

        protected override MultiplayerMessageFilter OnGetLogFilter() => MultiplayerMessageFilter.GameMode;
        protected override string OnGetLogFormat() => $"SyncEmoteVoiceMessage: Agent={AgentIndex}, EmoteIndex={EmoteIndex}";
    }
}
