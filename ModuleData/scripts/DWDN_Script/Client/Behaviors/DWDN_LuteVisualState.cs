namespace DWDN_Script.Client.Behaviors
{
    internal enum DWDN_LuteVisualPhase
    {
        Unwielded,
        Combat,
        Playing,
        Interrupted
    }

    internal sealed class DWDN_LuteVisualState
    {
        public DWDN_LuteVisualPhase Phase { get; private set; }

        public void Interrupt(int usageIndex)
        {
            Phase = usageIndex == 1 ? DWDN_LuteVisualPhase.Interrupted : DWDN_LuteVisualPhase.Combat;
        }

        // A missing usage covers holstering, slot changes and agent removal.
        public DWDN_LuteVisualPhase Update(int? usageIndex, bool playbackActive = false)
        {
            switch (usageIndex)
            {
                case 0:
                    Phase = DWDN_LuteVisualPhase.Combat;
                    break;
                case 1 when Phase == DWDN_LuteVisualPhase.Interrupted && !playbackActive:
                    // A fresh playback session or switching usage releases the interruption.
                    break;
                case 1:
                    Phase = DWDN_LuteVisualPhase.Playing;
                    break;
                default:
                    Phase = DWDN_LuteVisualPhase.Unwielded;
                    break;
            }

            return Phase;
        }
    }
}
