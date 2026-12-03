#if !SERVER
using System;
using System.Collections.Generic;

namespace DWDN_Script.Client.Behaviors
{
    internal sealed class DWDN_HornMeshMasks<TMesh>
    {
        private const uint FinalPass = 1u; // VisibilityMaskFlags.Final
        private readonly Func<TMesh, uint> _readMask;
        private readonly Action<TMesh, uint> _setMask;
        private readonly Dictionary<UIntPtr, (TMesh Mesh, uint Mask)> _originalMasks =
            new Dictionary<UIntPtr, (TMesh, uint)>();
        private UIntPtr _entity;

        public DWDN_HornMeshMasks(Func<TMesh, uint> readMask, Action<TMesh, uint> setMask)
        {
            _readMask = readMask;
            _setMask = setMask;
        }

        public void TrackEntity(UIntPtr entity)
        {
            if (_entity == entity)
                return;

            Restore();
            _entity = entity;
        }

        public void Hide(UIntPtr pointer, TMesh mesh)
        {
            uint mask = _readMask(mesh);
            if (mask == 0)
                return;

            // Native can first expose a shadow-only mesh and enable the render pass on a later tick.
            if (!_originalMasks.TryGetValue(pointer, out var original) ||
                ((original.Mask & FinalPass) == 0 && (mask & FinalPass) != 0))
                _originalMasks[pointer] = (mesh, mask);
            _setMask(mesh, 0);
        }

        public void Restore()
        {
            foreach (var original in _originalMasks.Values)
                _setMask(original.Mesh, original.Mask);

            _originalMasks.Clear();
            _entity = UIntPtr.Zero;
        }
    }
}
#endif
