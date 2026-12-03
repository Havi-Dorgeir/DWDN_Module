#if !SERVER
namespace DWDN_Script.Client.Behaviors
{
    internal static class DWDN_HornGrip
    {
        // Fit drinking_horn to l_finger0 across musician_cornu_stand_loop.
        // Pivot at the mouthpiece to lift the tube clear of the left glove
        // while keeping the bell ahead and to the left of the visor.
        public static readonly (float X, float Y, float Z) Origin = (-0.15738219f, 0.01814305f, 0.00702631f);
        public static readonly (float X, float Y, float Z) Side = (0.57737233f, 0.25343736f, 0.77615009f);
        public static readonly (float X, float Y, float Z) Forward = (-0.64190617f, 0.72836266f, 0.23966017f);
        public static readonly (float X, float Y, float Z) Up = (-0.50457826f, -0.63657782f, 0.58324024f);
    }
}
#endif
