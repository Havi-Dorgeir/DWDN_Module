#if !SERVER
using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace DWDN_Script.Client.Behaviors
{
    internal sealed class DWDN_LuteVisualController
    {
        private const int Channel = 1;
        private const string OudPrefab = "musical_instrument_oud";
        private const AnimFlags IncompatibleClipFlags = AnimFlags.anf_lock_movement |
            AnimFlags.anf_enforce_lowerbody | AnimFlags.anf_enforce_all | AnimFlags.anf_displace_position |
            AnimFlags.anf_ignore_all_collisions | AnimFlags.anf_ignore_static_body_collisions | AnimFlags.anf_cyclic;
        private static readonly ActionIndexCache OudPlay = ActionIndexCache.Create("act_play_oud_stand");
        // Fit at 25% of act_play_oud_stand against the oud's neck and soundboard.
        // Shift 2 cm toward the chest in the horizontal plane of the sampled pose.
        private static readonly MatrixFrame ItemLGrip = new MatrixFrame(
            new Mat3(new Vec3(0.40884802f, 0.64200466f, -0.64859334f),
                new Vec3(-0.53910758f, -0.40353739f, -0.73927045f),
                new Vec3(-0.73634667f, 0.65191077f, 0.18112412f)),
            new Vec3(0.09745743f, -0.02034715f, -0.05972704f));

        private readonly Agent _agent;
        private readonly DWDN_LuteVisualState _state = new DWDN_LuteVisualState();
        private Dictionary<UIntPtr, (Mesh Mesh, VisibilityMaskFlags Mask)> _hiddenMeshes =
            new Dictionary<UIntPtr, (Mesh, VisibilityMaskFlags)>();
        private Dictionary<UIntPtr, (Mesh Mesh, VisibilityMaskFlags Mask)> _currentMeshes =
            new Dictionary<UIntPtr, (Mesh, VisibilityMaskFlags)>();
        private Skeleton _skeleton;
        private sbyte _itemBone;
        private CompositeComponent _oud;
        private bool _ownsPlayAction;

        public DWDN_LuteVisualController(Agent agent, EquipmentIndex slot)
        {
            _agent = agent;
            Slot = slot;
        }

        public EquipmentIndex Slot { get; }

        public void Tick(int usageIndex, bool playbackActive)
        {
            if (_state.Update(usageIndex, playbackActive) != DWDN_LuteVisualPhase.Playing)
            {
                ClearPose();
                return;
            }

            if (!_ownsPlayAction && !HasMovementCompatibleClip())
                return;

            bool playing = _agent.GetCurrentAction(Channel) == OudPlay;
            if (!playing || _agent.GetCurrentActionProgress(Channel) >= 0.95f)
            {
                if (_agent.SetActionChannel(Channel, in OudPlay, ignorePriority: !_ownsPlayAction || playing,
                    additionalFlags: playing ? AnimFlags.anf_restart : (AnimFlags)0, blendInPeriod: 0.12f))
                    _ownsPlayAction = true;
            }

            if (_agent.GetCurrentAction(Channel) == OudPlay)
                UpdateAttachment();
            else
                ClearAttachment();
        }

        private bool HasMovementCompatibleClip()
        {
            return MBActionSet.CheckActionAnimationClipExists(_agent.ActionSet, in OudPlay) &&
                MBActionSet.GetActionAnimationDuration(_agent.ActionSet, in OudPlay) > 0f &&
                (MBActionSet.GetActionAnimationFlags(_agent.ActionSet, in OudPlay) & IncompatibleClipFlags) == 0;
        }

        private void UpdateAttachment()
        {
            var visuals = _agent.AgentVisuals;
            var skeleton = DWDN_InstrumentVisualCleanup.GetSkeleton(visuals);
            var weapon = _agent.GetWeaponEntityFromEquipmentSlot(Slot);
            if (skeleton == null || !skeleton.IsValid || !weapon.IsValid)
            {
                ClearAttachment();
                return;
            }

            sbyte bone = visuals.GetRealBoneIndex(HumanBone.ItemL);
            if (bone < 0)
            {
                ClearAttachment();
                return;
            }

            if (_skeleton != skeleton || _itemBone != bone || _oud == null || !skeleton.HasBoneComponent(bone, _oud))
            {
                ClearAttachment();
                var oud = _agent.AddPrefabComponentToBone(OudPrefab, bone);
                if (CompositeComponent.IsNull(oud))
                    return;

                oud.Frame = ItemLGrip;
                _oud = oud;
                _skeleton = skeleton;
                _itemBone = bone;
            }

            HideEntityMeshes(weapon);
            // Restore meshes the engine removed or rebuilt, even if the entity pointer stayed the same.
            RestoreMasks(_hiddenMeshes);
            var previousMeshes = _hiddenMeshes;
            _hiddenMeshes = _currentMeshes;
            _currentMeshes = previousMeshes;

            if (_hiddenMeshes.Count == 0)
                ClearAttachment();
        }

        private void HideEntityMeshes(WeakGameEntity entity)
        {
            if (!entity.IsValid)
                return;

            for (int i = 0; i < entity.MultiMeshComponentCount; i++)
            {
                MetaMesh metaMesh = entity.GetMetaMesh(i);
                if (metaMesh == null || !metaMesh.IsValid)
                    continue;

                for (int j = 0; j < metaMesh.MeshCount; j++)
                {
                    Mesh mesh = metaMesh.GetMeshAtIndex(j);
                    if (mesh == null || !mesh.IsValid || _currentMeshes.ContainsKey(mesh.Pointer))
                        continue;

                    VisibilityMaskFlags mask = mesh.VisibilityMask;
                    if (_hiddenMeshes.TryGetValue(mesh.Pointer, out var saved))
                    {
                        _currentMeshes.Add(mesh.Pointer, saved);
                        _hiddenMeshes.Remove(mesh.Pointer);
                    }
                    else
                    {
                        _currentMeshes.Add(mesh.Pointer, (mesh, mask));
                    }

                    if (mask != 0)
                        mesh.SetVisibilityMask((VisibilityMaskFlags)0);
                }
            }

            for (int i = 0; i < entity.ChildCount; i++)
                HideEntityMeshes(entity.GetChild(i));
        }

        private static void RestoreMasks(Dictionary<UIntPtr, (Mesh Mesh, VisibilityMaskFlags Mask)> meshes)
        {
            foreach (var original in meshes.Values)
            {
                if (original.Mesh.IsValid)
                    original.Mesh.SetVisibilityMask(original.Mask);
            }
            meshes.Clear();
        }

        public void ClearAttachment()
        {
            if (_oud != null && _oud.IsValid)
            {
                _oud.SetVisible(false);
                DWDN_InstrumentVisualCleanup.ClearRenderMeshes(_oud.GetFirstMetaMesh());
                DWDN_InstrumentVisualCleanup.RemoveFromSkeleton(_skeleton, _itemBone, _oud);
                if (_agent.IsActive())
                {
                    var visuals = _agent.AgentVisuals;
                    var current = DWDN_InstrumentVisualCleanup.GetSkeleton(visuals);
                    if (current != null && current != _skeleton)
                        DWDN_InstrumentVisualCleanup.RemoveFromSkeleton(current, visuals.GetRealBoneIndex(HumanBone.ItemL), _oud);
                }
                _oud.Dispose();
            }

            _oud = null;
            _skeleton = null;
            RestoreMasks(_hiddenMeshes);
        }

        private void ClearPose()
        {
            ClearAttachment();
            if (_ownsPlayAction && _agent.IsActive() && _agent.GetCurrentAction(Channel) == OudPlay)
            {
                var none = ActionIndexCache.act_none;
                _agent.SetActionChannel(Channel, in none, true, (AnimFlags)0);
            }
            _ownsPlayAction = false;
        }

        public void Interrupt(int usageIndex)
        {
            _state.Interrupt(usageIndex);
            ClearPose();
        }

        public void Reset()
        {
            _state.Update(null);
            ClearPose();
        }
    }
}
#endif
