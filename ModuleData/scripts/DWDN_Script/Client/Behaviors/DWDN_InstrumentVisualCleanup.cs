#if !SERVER
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace DWDN_Script.Client.Behaviors
{
    internal static class DWDN_InstrumentVisualCleanup
    {
        public static Skeleton GetSkeleton(MBAgentVisuals visuals) =>
            visuals != null && visuals.IsValid() ? visuals.GetSkeleton() : null;

        // A replaced skeleton can stop reporting the attachment while the renderer still holds its mesh.
        public static void ClearRenderMeshes(MetaMesh metaMesh)
        {
            if (metaMesh == null || !metaMesh.IsValid)
                return;

            for (int i = 0; i < metaMesh.MeshCount; i++)
            {
                Mesh mesh = metaMesh.GetMeshAtIndex(i);
                if (mesh != null && mesh.IsValid)
                    mesh.SetVisibilityMask((VisibilityMaskFlags)0);
            }
            metaMesh.ClearMeshes();
        }

        public static void RemoveFromSkeleton(Skeleton skeleton, sbyte bone, GameEntityComponent component)
        {
            if (skeleton == null || !skeleton.IsValid)
                return;

            sbyte boneCount = skeleton.GetBoneCount();
            if (bone >= 0 && bone < boneCount && skeleton.HasBoneComponent(bone, component))
            {
                skeleton.RemoveBoneComponent(bone, component);
                return;
            }

            for (sbyte index = 0; index < boneCount; index++)
            {
                if (skeleton.HasBoneComponent(index, component))
                    skeleton.RemoveBoneComponent(index, component);
            }
        }
    }
}
#endif
