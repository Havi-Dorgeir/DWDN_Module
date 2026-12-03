using System;
using System.Collections.Generic;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace DWDN_Script.Common.Network
{
    /// <summary>
    /// Ensures MissionPeer._perks has enough per-class slots for custom cultures defining more than
    /// TaleWorlds' hardcoded 16-slot initial allocation (e.g. DWDN's 17 MPClassDivision entries).
    /// Prevents ArgumentOutOfRangeException in MissionPeer.CultureChanged on both client and server.
    /// </summary>
    public static class DWDN_PeerPerksCapacityGuard
    {
        public const int MinimumSlotFloor = 32;
        public const int ExtraHeadroom = 4;

        private static readonly FieldInfo PeerPerksField =
            typeof(MissionPeer).GetField("_perks", BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool _installed;

        public static void Install()
        {
            if (_installed)
                return;

            _installed = true;
            NetworkCommunicator.OnPeerComponentAdded += OnPeerComponentAdded;
        }

        public static void EnsureAllPeers()
        {
            try
            {
                var peers = GameNetwork.NetworkPeersIncludingDisconnectedPeers;
                if (peers == null)
                    return;

                foreach (NetworkCommunicator netPeer in peers)
                {
                    MissionPeer missionPeer = netPeer?.GetComponent<MissionPeer>();
                    if (missionPeer != null)
                    {
                        EnsureMissionPeerPerks(missionPeer);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN] EnsureAllPeers perks capacity check error: " + ex.Message);
            }
        }

        public static int ComputeRequiredSlotCount(int maxClassCountPerCulture)
        {
            int needed = Math.Max(0, maxClassCountPerCulture) + ExtraHeadroom;
            return Math.Max(MinimumSlotFloor, needed);
        }

        public static int EnsureListCapacity(IList<int[]> perksList, int minCount)
        {
            if (perksList == null || minCount <= 0)
                return 0;

            int added = 0;
            while (perksList.Count < minCount)
            {
                perksList.Add(new int[3]);
                added++;
            }

            return added;
        }

        public static void EnsureMissionPeerPerks(MissionPeer missionPeer)
        {
            if (missionPeer == null || PeerPerksField == null)
                return;

            try
            {
                if (!(PeerPerksField.GetValue(missionPeer) is IList<int[]> perksList))
                    return;

                int required = ComputeRequiredSlotCount(GetMaxClassesForAnyCulture());
                int before = perksList.Count;
                if (before >= required)
                    return;

                int added = EnsureListCapacity(perksList, required);
                if (added > 0)
                {
                    Debug.Print($"[DWDN] Expanded MissionPeer._perks capacity from {before} to {perksList.Count} for peer '{missionPeer.Name}'.");
                }
            }
            catch (Exception ex)
            {
                Debug.Print("[DWDN] Failed to expand MissionPeer._perks: " + ex.Message);
            }
        }

        private static void OnPeerComponentAdded(PeerComponent component)
        {
            if (component is MissionPeer missionPeer)
            {
                EnsureMissionPeerPerks(missionPeer);
            }
        }

        private static int GetMaxClassesForAnyCulture()
        {
            var classes = MBObjectManager.Instance?.GetObjectTypeList<MultiplayerClassDivisions.MPHeroClass>();
            if (classes == null || classes.Count == 0)
                return 0;

            var countsByCulture = new Dictionary<BasicCultureObject, int>();
            int max = 0;
            foreach (var heroClass in classes)
            {
                BasicCultureObject culture = heroClass?.Culture;
                if (culture == null)
                    continue;

                countsByCulture.TryGetValue(culture, out int current);
                current++;
                countsByCulture[culture] = current;
                if (current > max)
                {
                    max = current;
                }
            }

            return max > 0 ? max : classes.Count;
        }
    }
}
