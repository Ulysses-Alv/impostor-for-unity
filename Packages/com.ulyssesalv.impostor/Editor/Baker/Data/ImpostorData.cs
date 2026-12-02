using UnityEngine;

namespace ImpostorPlugin
{
    internal readonly struct ImpostorBakeSettings
    {
        internal readonly int AtlasResolution;
        internal readonly int FramesCount;
        internal readonly bool IsHemisphere;
        internal readonly bool DisableParallax;

        internal ImpostorBakeSettings(int atlasResolution, int framesCount, bool isHemisphere, bool disableParallax = false)
        {
            AtlasResolution = atlasResolution;
            FramesCount = framesCount;
            IsHemisphere = isHemisphere;
            DisableParallax = disableParallax;
        }

        internal static ImpostorBakeSettings FromComponent(Impostor source) => source == null ? default :
            new ImpostorBakeSettings(source.AtlasResolution, source.FramesCount, source.IsHemisphere, source.DisableParallax);
    }

    internal sealed class ImpostorData
    {
        internal const int ImageMargin = 4;

        internal readonly int AtlasResolution;
        internal readonly int FramesCount;
        internal readonly bool IsHemisphere;
        internal readonly bool DisableParallax;
        internal readonly Vector3 Center;
        internal readonly float Radius;
        internal readonly SnapshotData[] Snapshots;
        internal int FrameResolution => AtlasResolution / FramesCount;

        internal ImpostorData(int resolution, int framesCount, bool hemisphere, Bounds bounds, bool disableParallax = false)
        {
            AtlasResolution = resolution;
            FramesCount = framesCount;
            IsHemisphere = hemisphere;
            DisableParallax = disableParallax;
            Center = bounds.center;
            // A sphere enclosing the entire AABB keeps every orthographic view inside its tile.
            Radius = bounds.extents.magnitude * FrameResolution / (FrameResolution - 2f * ImageMargin);
            Snapshots = Utils.SnapshotTools.BuildSnapshots(FramesCount, Radius, Center, IsHemisphere);
        }
    }
}
