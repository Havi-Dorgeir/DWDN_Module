using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace DWDN_Script.Server
{
    /// <summary>
    /// Ensures CultureTeam1 and CultureTeam2 never fall back to demoted vanilla cultures
    /// (e.g. engine defaults [0]/[2] in MultiplayerOptions.InitializeDefaultList or
    /// hardcoded vanilla picks in MultiplayerIntermissionVotingManager.SelectRandomCultures).
    /// Automatically supports any future custom cultures marked is_main_culture="true".
    /// </summary>
    public static class DWDN_CultureGuard
    {
        private const string PreferredFallbackCultureId = "dwdn";

        public static void EnsureValidTeamCultures()
        {
            if (!GameNetwork.IsServer && !GameNetwork.IsDedicatedServer)
                return;

            try
            {
                if (MBObjectManager.Instance == null)
                    return;

                var allCultures = MBObjectManager.Instance.GetObjectTypeList<BasicCultureObject>();
                if (allCultures == null || allCultures.Count == 0)
                    return;

                var validMainCultureIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string firstValidId = null;

                foreach (var culture in allCultures)
                {
                    if (culture == null || !culture.IsMainCulture || string.IsNullOrEmpty(culture.StringId))
                        continue;

                    if (!HasHeroClasses(culture))
                        continue;

                    validMainCultureIds.Add(culture.StringId);
                    if (firstValidId == null)
                        firstValidId = culture.StringId;
                }

                if (validMainCultureIds.Count == 0)
                    return;

                string fallbackId = validMainCultureIds.Contains(PreferredFallbackCultureId)
                    ? PreferredFallbackCultureId
                    : firstValidId;

                EnforceOption(MultiplayerOptions.OptionType.CultureTeam1, validMainCultureIds, fallbackId, MultiplayerOptions.MultiplayerOptionsAccessMode.CurrentMapOptions);
                EnforceOption(MultiplayerOptions.OptionType.CultureTeam2, validMainCultureIds, fallbackId, MultiplayerOptions.MultiplayerOptionsAccessMode.CurrentMapOptions);
                EnforceOption(MultiplayerOptions.OptionType.CultureTeam1, validMainCultureIds, fallbackId, MultiplayerOptions.MultiplayerOptionsAccessMode.NextMapOptions);
                EnforceOption(MultiplayerOptions.OptionType.CultureTeam2, validMainCultureIds, fallbackId, MultiplayerOptions.MultiplayerOptionsAccessMode.NextMapOptions);
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN CultureGuard] Failed to validate team cultures: " + ex.Message);
            }
        }

        private static bool HasHeroClasses(BasicCultureObject culture)
        {
            try
            {
                var classes = MultiplayerClassDivisions.GetMPHeroClasses(culture);
                return classes != null && classes.Any();
            }
            catch
            {
                // If MultiplayerClassDivisions is not initialized yet, trust IsMainCulture alone.
                return true;
            }
        }

        private static void EnforceOption(
            MultiplayerOptions.OptionType optionType,
            HashSet<string> validMainCultureIds,
            string fallbackId,
            MultiplayerOptions.MultiplayerOptionsAccessMode accessMode)
        {
            string current = optionType.GetStrValue(accessMode);
            if (!string.IsNullOrEmpty(current) && validMainCultureIds.Contains(current))
                return;

            optionType.SetValue(fallbackId, accessMode);
            Debug.Print($"[DWDN CultureGuard] Replaced non-main {optionType} ({accessMode}) '{current ?? "<null>"}' with '{fallbackId}'.");
        }
    }
}
