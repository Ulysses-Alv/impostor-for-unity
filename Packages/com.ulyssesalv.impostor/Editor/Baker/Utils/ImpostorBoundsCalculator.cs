using System.Collections.Generic;
using UnityEngine;

namespace ImpostorPlugin.Utils
{
    internal static class ImpostorBoundsCalculator
    {
        internal static Bounds Calculate(IReadOnlyList<BakeMesh> meshes)
        {
            var bounds = new Bounds(meshes[0].LocalToBake.MultiplyPoint3x4(meshes[0].Mesh.bounds.center), Vector3.zero);
            foreach (var draw in meshes)
            {
                Bounds meshBounds = draw.Mesh.bounds;
                Vector3 min = meshBounds.min;
                Vector3 max = meshBounds.max;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? min.x : max.x,
                        (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
                    bounds.Encapsulate(draw.LocalToBake.MultiplyPoint3x4(corner));
                }
            }
            return bounds;
        }
    }
}
