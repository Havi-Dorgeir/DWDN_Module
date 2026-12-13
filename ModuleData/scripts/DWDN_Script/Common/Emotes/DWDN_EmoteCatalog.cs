using System;
using System.Collections.Generic;
using TaleWorlds.MountAndBlade;

namespace DWDN_Script.Common.Emotes
{
    public enum DWDN_EmoteCategory
    {
        Cheering = 0,
        ApplauseDance = 1,
        Stances = 2,
        Idle = 3,
        Work = 4,
        Social = 5
    }

    public enum DWDN_EmoteVoiceKind
    {
        None = 0,
        Victory = 1,
        Yell = 2,
        Thanks = 3,
        Command = 4,
        Follow = 5,
        Greeting = 6,
        Fear = 7,
        Sorry = 8,
        Grunt = 9
    }

    public sealed class DWDN_EmoteCategoryInfo
    {
        public DWDN_EmoteCategory Category { get; }
        public string DisplayName { get; }
        public string ShortLabel { get; }

        public DWDN_EmoteCategoryInfo(DWDN_EmoteCategory category, string displayName, string shortLabel)
        {
            Category = category;
            DisplayName = displayName;
            ShortLabel = shortLabel;
        }
    }

    public sealed class DWDN_EmoteDefinition
    {
        public int Index { get; }
        public DWDN_EmoteCategory Category { get; }
        public string DisplayName { get; }
        public string ActionName { get; }
        public string ClipName { get; }
        public int ActionChannel { get; }
        public bool IsLoop { get; }
        public bool AllowMounted { get; }
        public bool CancelOnMove { get; }
        public DWDN_EmoteVoiceKind Voice { get; }

        public DWDN_EmoteDefinition(
            int index,
            DWDN_EmoteCategory category,
            string displayName,
            string actionName,
            string clipName,
            int actionChannel,
            bool isLoop,
            bool allowMounted,
            bool cancelOnMove,
            DWDN_EmoteVoiceKind voice)
        {
            Index = index;
            Category = category;
            DisplayName = displayName;
            ActionName = actionName;
            ClipName = clipName;
            ActionChannel = actionChannel;
            IsLoop = isLoop;
            AllowMounted = allowMounted;
            CancelOnMove = cancelOnMove;
            Voice = voice;
        }
    }

    /// <summary>
    /// Shared catalog of all DWDN emotes, categories, animation channels, and bound voices.
    /// Indexed identically on client and server for compact network transmission.
    /// </summary>
    public static class DWDN_EmoteCatalog
    {
        public const int CancelEmoteIndex = -1;
        public const float DefaultCooldownSeconds = 1.5f;
        public const float VoiceCooldownSeconds = 3.0f;

        private static readonly DWDN_EmoteCategoryInfo[] _categories =
        {
            new DWDN_EmoteCategoryInfo(DWDN_EmoteCategory.Cheering, "Ликования", "Ликования"),
            new DWDN_EmoteCategoryInfo(DWDN_EmoteCategory.ApplauseDance, "Аплодисменты и танцы", "Танцы"),
            new DWDN_EmoteCategoryInfo(DWDN_EmoteCategory.Stances, "Стойки", "Стойки"),
            new DWDN_EmoteCategoryInfo(DWDN_EmoteCategory.Idle, "IDLE / Позы", "IDLE"),
            new DWDN_EmoteCategoryInfo(DWDN_EmoteCategory.Work, "Работа", "Работа"),
            new DWDN_EmoteCategoryInfo(DWDN_EmoteCategory.Social, "Социальное", "Социальное")
        };

        private static readonly DWDN_EmoteDefinition[] _emotes;

        static DWDN_EmoteCatalog()
        {
            var list = new List<DWDN_EmoteDefinition>(65);
            void Add(DWDN_EmoteCategory cat, string name, string action, string clip, int channel, bool loop, bool mounted, bool cancelOnMove, DWDN_EmoteVoiceKind voice)
            {
                list.Add(new DWDN_EmoteDefinition(list.Count, cat, name, action, clip, channel, loop, mounted, cancelOnMove, voice));
            }

            // 1. Cheering (9) - upper body channel 1, usable mounted, bound to Victory/Yell voices
            Add(DWDN_EmoteCategory.Cheering, "Ликование высокое 1", "act_cheering_high_01", "cheering_high_01", 1, false, true, false, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.Cheering, "Ликование высокое 2", "act_cheering_high_02", "cheering_high_02", 1, false, true, false, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.Cheering, "Ликование высокое 3", "act_cheering_high_03", "cheering_high_03", 1, false, true, false, DWDN_EmoteVoiceKind.Yell);
            Add(DWDN_EmoteCategory.Cheering, "Ликование высокое 4", "act_cheering_high_04", "cheering_high_04", 1, false, true, false, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.Cheering, "Ликование высокое 5", "act_cheering_high_05", "cheering_high_05", 1, false, true, false, DWDN_EmoteVoiceKind.Yell);
            Add(DWDN_EmoteCategory.Cheering, "Ликование высокое 7", "act_cheering_high_07", "cheering_high_07", 1, false, true, false, DWDN_EmoteVoiceKind.Yell);
            Add(DWDN_EmoteCategory.Cheering, "Ликование низкое 3", "act_cheering_low_03", "cheering_low_03", 1, false, true, false, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.Cheering, "Ликование низкое 5", "act_cheering_low_05", "cheering_low_05", 1, false, true, false, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.Cheering, "Ликование низкое 10", "act_cheering_low_10", "cheering_low_10", 1, false, true, false, DWDN_EmoteVoiceKind.Victory);

            // 2. Applause & Dance (11)
            Add(DWDN_EmoteCategory.ApplauseDance, "Аплодисменты 1", "act_dwdn_emote_applaud_1", "anim_applaud_1", 0, true, false, true, DWDN_EmoteVoiceKind.Thanks);
            Add(DWDN_EmoteCategory.ApplauseDance, "Аплодисменты 6", "act_dwdn_emote_applaud_6", "anim_applaud_6", 0, true, false, true, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.ApplauseDance, "Аплодисменты 7", "act_dwdn_emote_applaud_7", "anim_applaud_7", 0, true, false, true, DWDN_EmoteVoiceKind.Thanks);
            Add(DWDN_EmoteCategory.ApplauseDance, "Игра на домбре", "act_dwdn_emote_musician_dombra", "musician_dombra_stand_loop", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.ApplauseDance, "Игра на флейте", "act_dwdn_emote_musician_flute", "musician_flute_stand_loop", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.ApplauseDance, "Музыкант: активно", "act_musician_idle_stand_active", "musician_idle_stand_active", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.ApplauseDance, "Музыкант: спокойно", "act_musician_idle_stand_calm", "musician_idle_stand_calm", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.ApplauseDance, "Музыкант: весело", "act_musician_idle_stand_cheerful", "musician_idle_stand_cheerful", 0, true, false, true, DWDN_EmoteVoiceKind.Victory);
            Add(DWDN_EmoteCategory.ApplauseDance, "Игра на хомусе", "act_dwdn_emote_musician_khomus", "musician_khomus_stand_loop", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.ApplauseDance, "Танец: выносливость", "act_dwdn_emote_childhood_toddler_endurance", "anim_childhood_toddler_endurance", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.ApplauseDance, "Северный танец", "act_dwdn_emote_tavern_dance_norse", "anim_tavern_dance_norse", 0, true, false, true, DWDN_EmoteVoiceKind.Yell);

            // 3. Stances (12)
            Add(DWDN_EmoteCategory.Stances, "Стойка: осанка", "act_dwdn_emote_childhood_appearances", "anim_childhood_appearances", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: оружие", "act_dwdn_emote_childhood_arms", "anim_childhood_arms", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: следопыт", "act_dwdn_emote_childhood_explorer", "anim_childhood_explorer", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: лидер 1", "act_dwdn_emote_childhood_leader", "anim_childhood_leader", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: лидер 2", "act_dwdn_emote_childhood_leader_2", "anim_childhood_leader_2", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: манеры 1", "act_dwdn_emote_childhood_manners", "anim_childhood_manners", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: манеры 2", "act_dwdn_emote_childhood_manners_2", "anim_childhood_manners_2", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: манеры 3", "act_dwdn_emote_childhood_manners_3", "anim_childhood_manners_3", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: раздумья", "act_dwdn_emote_childhood_memory", "anim_childhood_memory", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: счёт", "act_dwdn_emote_childhood_numbers", "anim_childhood_numbers", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: надменная", "act_dwdn_emote_childhood_spoiled", "anim_childhood_spoiled", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Stances, "Стойка: наставник", "act_dwdn_emote_childhood_closed_tutor", "childhood_closed_tutor", 0, true, false, true, DWDN_EmoteVoiceKind.None);

            // 4. IDLE (12)
            Add(DWDN_EmoteCategory.Idle, "Нищий 1", "act_dwdn_emote_beggar_idle", "anim_beggar_idle", 0, true, false, true, DWDN_EmoteVoiceKind.Sorry);
            Add(DWDN_EmoteCategory.Idle, "Нищий 2", "act_dwdn_emote_beggar_idle2", "anim_beggar_idle2", 0, true, false, true, DWDN_EmoteVoiceKind.Sorry);
            Add(DWDN_EmoteCategory.Idle, "Отдых 7", "act_dwdn_emote_hangout_idle_7", "anim_hangout_idle_7", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Отдых 8", "act_dwdn_emote_hangout_idle_8", "anim_hangout_idle_8", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Лорд 4", "act_dwdn_emote_lord_idle_4", "anim_lord_idle_4", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Лорд 5", "act_dwdn_emote_lord_idle_5", "anim_lord_idle_5", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Стража: присяга", "act_main_story_pledge_troop_guard_idle", "anim_main_story_pledge_troop_guard_idle", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Стража: пост", "act_main_story_troop_guard_idle_2", "anim_main_story_troop_guard_idle_2", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Испуг 2", "act_dwdn_emote_scared_idle_2", "anim_scared_idle_2", 0, true, false, true, DWDN_EmoteVoiceKind.Fear);
            Add(DWDN_EmoteCategory.Idle, "Испуг 3", "act_dwdn_emote_scared_idle_3", "anim_scared_idle_3", 0, true, false, true, DWDN_EmoteVoiceKind.Fear);
            Add(DWDN_EmoteCategory.Idle, "Руки на груди", "act_dwdn_emote_guard_crossedarms", "guard_idle_crossedarms", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Idle, "Опереться на стену", "act_dwdn_emote_stand_wall", "anim_stand_wall", 0, true, false, true, DWDN_EmoteVoiceKind.None);

            // 5. Work (8)
            Add(DWDN_EmoteCategory.Work, "Рыбалка", "act_dwdn_emote_villager_fishing", "anim_npc_villager_fishing", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Work, "Копание", "act_dwdn_emote_farmer_digging", "anim_npc_farmer_only_digging", 0, true, false, true, DWDN_EmoteVoiceKind.Grunt);
            Add(DWDN_EmoteCategory.Work, "Уход за конём", "act_dwdn_emote_horse_grooming", "anim_npc_horse_grooming", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Work, "Работа лопатой", "act_dwdn_emote_villager_shoveling", "anim_npc_villager_shoveling", 0, true, false, true, DWDN_EmoteVoiceKind.Grunt);
            Add(DWDN_EmoteCategory.Work, "Лесоруб", "act_dwdn_emote_villager_lumberjack", "anim_npc_villager_lumberjack", 0, true, false, true, DWDN_EmoteVoiceKind.Grunt);
            Add(DWDN_EmoteCategory.Work, "Мытьё пола", "act_dwdn_emote_cleaning_floor", "anim_dungeon_prisoner_cleaning_floor_cycle", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Work, "Починка", "act_dwdn_emote_fixer_2_pair", "anim_fixer_2_pair", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Work, "Срезка кустов", "act_dwdn_emote_bush_cutting", "anim_npc_farmer_bush_cutting", 0, true, false, true, DWDN_EmoteVoiceKind.None);

            // 6. Social (13)
            Add(DWDN_EmoteCategory.Social, "Трактирщица", "act_dwdn_emote_barmaid_hangout_3", "anim_barmaid_hangout_3", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Social, "Приказ: вперёд!", "act_command", "anim_command", 1, false, true, false, DWDN_EmoteVoiceKind.Command);
            Add(DWDN_EmoteCategory.Social, "Приказ: за мной!", "act_command_follow", "anim_command_follow", 1, false, true, false, DWDN_EmoteVoiceKind.Follow);
            Add(DWDN_EmoteCategory.Social, "Пьяный 1", "act_dwdn_emote_drunk_1", "anim_cutscene_npc_drunk_1", 0, true, false, true, DWDN_EmoteVoiceKind.Greeting);
            Add(DWDN_EmoteCategory.Social, "Пьяный 2", "act_dwdn_emote_drunk_2", "anim_cutscene_npc_drunk_2", 0, true, false, true, DWDN_EmoteVoiceKind.Yell);
            Add(DWDN_EmoteCategory.Social, "Пьяный 3", "act_dwdn_emote_drunk_3", "anim_cutscene_npc_drunk_3", 0, true, false, true, DWDN_EmoteVoiceKind.Greeting);
            Add(DWDN_EmoteCategory.Social, "Пьяный (пара)", "act_dwdn_emote_drunk_pair_1", "anim_drunk_pair_1", 0, true, false, true, DWDN_EmoteVoiceKind.Yell);
            Add(DWDN_EmoteCategory.Social, "Приветствие 1", "act_greeting_front_1", "anim_greeting_01", 1, false, true, false, DWDN_EmoteVoiceKind.Greeting);
            Add(DWDN_EmoteCategory.Social, "Приветствие 4", "act_greeting_front_4", "anim_greeting_04", 1, false, true, false, DWDN_EmoteVoiceKind.Greeting);
            Add(DWDN_EmoteCategory.Social, "Приветствие 5", "act_greeting_front_5", "anim_greeting_05", 1, false, true, false, DWDN_EmoteVoiceKind.Greeting);
            Add(DWDN_EmoteCategory.Social, "Опереться на забор", "act_dwdn_emote_lean_fence", "anim_lean_fence", 0, true, false, true, DWDN_EmoteVoiceKind.None);
            Add(DWDN_EmoteCategory.Social, "Усталость 1", "act_conversation_weary_loop", "convo_stand_weary_male1", 0, true, false, true, DWDN_EmoteVoiceKind.Grunt);
            Add(DWDN_EmoteCategory.Social, "Усталость 2", "act_conversation_weary2_loop", "convo_stand_weary_male2", 0, true, false, true, DWDN_EmoteVoiceKind.Grunt);

            _emotes = list.ToArray();
        }

        public static IReadOnlyList<DWDN_EmoteCategoryInfo> Categories => _categories;
        public static IReadOnlyList<DWDN_EmoteDefinition> All => _emotes;
        public static int Count => _emotes.Length;

        public static bool TryGet(int index, out DWDN_EmoteDefinition emote)
        {
            if (index >= 0 && index < _emotes.Length)
            {
                emote = _emotes[index];
                return true;
            }
            emote = null;
            return false;
        }

        public static List<DWDN_EmoteDefinition> GetByCategory(DWDN_EmoteCategory category)
        {
            var result = new List<DWDN_EmoteDefinition>(16);
            for (int i = 0; i < _emotes.Length; i++)
            {
                if (_emotes[i].Category == category)
                    result.Add(_emotes[i]);
            }
            return result;
        }

        public static bool TryResolveVoice(DWDN_EmoteVoiceKind voiceKind, out SkinVoiceManager.SkinVoiceType voiceType)
        {
            switch (voiceKind)
            {
                case DWDN_EmoteVoiceKind.Victory:
                    voiceType = SkinVoiceManager.VoiceType.Victory;
                    return true;
                case DWDN_EmoteVoiceKind.Yell:
                    voiceType = SkinVoiceManager.VoiceType.Yell;
                    return true;
                case DWDN_EmoteVoiceKind.Thanks:
                    voiceType = SkinVoiceManager.VoiceType.MpThanks;
                    return true;
                case DWDN_EmoteVoiceKind.Command:
                    voiceType = SkinVoiceManager.VoiceType.Charge;
                    return true;
                case DWDN_EmoteVoiceKind.Follow:
                    voiceType = SkinVoiceManager.VoiceType.Follow;
                    return true;
                case DWDN_EmoteVoiceKind.Greeting:
                    voiceType = SkinVoiceManager.VoiceType.MpAffirmative;
                    return true;
                case DWDN_EmoteVoiceKind.Fear:
                    voiceType = SkinVoiceManager.VoiceType.Fear;
                    return true;
                case DWDN_EmoteVoiceKind.Sorry:
                    voiceType = SkinVoiceManager.VoiceType.MpSorry;
                    return true;
                case DWDN_EmoteVoiceKind.Grunt:
                    voiceType = SkinVoiceManager.VoiceType.Grunt;
                    return true;
                default:
                    voiceType = default;
                    return false;
            }
        }
    }
}
