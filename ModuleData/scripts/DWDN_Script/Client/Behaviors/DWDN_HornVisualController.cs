#if !SERVER
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace DWDN_Script.Client.Behaviors
{
    internal sealed class DWDN_HornVisualController
    {
        internal const string ItemId = "dwdn_war_horn";
        private const string MeshName = "drinking_horn";
        private static readonly MatrixFrame ItemLFrame = new MatrixFrame(
            new Mat3(ToVec3(DWDN_HornGrip.Side), ToVec3(DWDN_HornGrip.Forward), ToVec3(DWDN_HornGrip.Up)),
            ToVec3(DWDN_HornGrip.Origin));

        private readonly DWDN_HornMeshMasks<Mesh> _heldMasks = new DWDN_HornMeshMasks<Mesh>(
            mesh => (uint)mesh.VisibilityMask,
            (mesh, mask) =>
            {
                if (mesh.IsValid)
                    mesh.SetVisibilityMask((VisibilityMaskFlags)mask);
            });
        private readonly Agent _agent;
        private Skeleton _skeleton;
        private sbyte _bone;
        private MetaMesh _horn;
        private bool _interrupted;

        public DWDN_HornVisualController(Agent agent, EquipmentIndex slot)
        {
            _agent = agent;
            Slot = slot;
        }

        public EquipmentIndex Slot { get; }

        public void Tick()
        {
            if (_interrupted)
                return;

            var visuals = _agent.AgentVisuals;
            Skeleton skeleton = DWDN_InstrumentVisualCleanup.GetSkeleton(visuals);
            WeakGameEntity weapon = _agent.GetWeaponEntityFromEquipmentSlot(Slot);
            if (skeleton == null || !skeleton.IsValid)
            {
                Reset();
                return;
            }

            sbyte bone = visuals.GetRealBoneIndex(HumanBone.ItemL);
            if (_skeleton != skeleton || _bone != bone || _horn == null || !_horn.IsValid ||
                !skeleton.HasBoneComponent(bone, _horn))
            {
                Reset();
                if (bone < 0)
                    return;

                MetaMesh horn = MetaMesh.GetCopy(MeshName, showErrors: false, mayReturnNull: true);
                if (!EnsureRenderMeshes(horn))
                    return;

                horn.Frame = ItemLFrame;
                skeleton.AddComponentToBone(bone, horn);
                _skeleton = skeleton;
                _bone = bone;
                _horn = horn;
            }

            // Keep the playing prop through gaps while the game rebuilds the held weapon visual.
            // Leave the native visual available if the replacement has lost its render meshes.
            if (!EnsureRenderMeshes(_horn))
            {
                Reset();
                return;
            }

            if (!weapon.IsValid)
            {
                _heldMasks.Restore();
                return;
            }

            _heldMasks.TrackEntity(weapon.Pointer);
            HideEntityMeshes(weapon);
        }

        private static Vec3 ToVec3((float X, float Y, float Z) v) => new Vec3(v.X, v.Y, v.Z);

        private static bool EnsureRenderMeshes(MetaMesh metaMesh)
        {
            if (metaMesh == null || !metaMesh.IsValid)
                return false;

            bool foundMesh = false;
            for (int i = 0; i < metaMesh.MeshCount; i++)
            {
                Mesh mesh = metaMesh.GetMeshAtIndex(i);
                if (mesh == null || !mesh.IsValid)
                    continue;

                var mask = mesh.VisibilityMask;
                if ((mask & VisibilityMaskFlags.Final) == 0)
                    mesh.SetVisibilityMask(mask | VisibilityMaskFlags.DefaultDynamic);
                foundMesh = true;
            }
            return foundMesh;
        }

        private void HideEntityMeshes(WeakGameEntity entity)
        {
            if (!entity.IsValid)
                return;

            int metaMeshCount = entity.MultiMeshComponentCount;
            for (int i = 0; i < metaMeshCount; i++)
            {
                MetaMesh metaMesh = entity.GetMetaMesh(i);
                if (metaMesh == null || !metaMesh.IsValid)
                    continue;

                for (int j = 0; j < metaMesh.MeshCount; j++)
                {
                    Mesh mesh = metaMesh.GetMeshAtIndex(j);
                    if (mesh == null || !mesh.IsValid)
                        continue;

                    _heldMasks.Hide(mesh.Pointer, mesh);
                }
            }

            int childCount = entity.ChildCount;
            for (int i = 0; i < childCount; i++)
                HideEntityMeshes(entity.GetChild(i));
        }

        public void Interrupt()
        {
            _interrupted = true;
            Reset();
        }

        public void Reset()
        {
            if (_horn != null && _horn.IsValid)
            {
                DWDN_InstrumentVisualCleanup.ClearRenderMeshes(_horn);
                DWDN_InstrumentVisualCleanup.RemoveFromSkeleton(_skeleton, _bone, _horn);
                if (_agent.IsActive())
                {
                    var visuals = _agent.AgentVisuals;
                    var current = DWDN_InstrumentVisualCleanup.GetSkeleton(visuals);
                    if (current != null && current != _skeleton)
                        DWDN_InstrumentVisualCleanup.RemoveFromSkeleton(current, visuals.GetRealBoneIndex(HumanBone.ItemL), _horn);
                }
            }
            _horn = null;
            _skeleton = null;
            _heldMasks.Restore();
        }
    }
}
#endif
