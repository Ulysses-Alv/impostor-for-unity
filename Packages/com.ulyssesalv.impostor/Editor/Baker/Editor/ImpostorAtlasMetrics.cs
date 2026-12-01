using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ImpostorPlugin.Editor
{
    internal static class ImpostorAtlasMetrics
    {
        private const long KiB = 1024;
        private const long MiB = KiB * KiB;

        internal static string EstimatedMemory(int resolution, ImpostorLighting? lighting)
        {
            long texels = (long)resolution * resolution;
            // Two RGBA8 textures, plus one R8 mask only for mixed lighting. No mipmaps.
            double baseSize = (double)(texels * 8) / MiB;
            double mixedSize = (double)(texels * 9) / MiB;
            return lighting switch
            {
                ImpostorLighting.Mixed => FormattableString.Invariant($"{mixedSize:0.##} MiB"),
                null => FormattableString.Invariant($"{baseSize:0.##}–{mixedSize:0.##} MiB"),
                _ => FormattableString.Invariant($"{baseSize:0.##} MiB")
            };
        }

        internal static bool TryGetSavedPngBytes(GameObject prefab, out long bytes)
        {
            bytes = 0;
            var material = prefab.GetComponent<MeshRenderer>()?.sharedMaterial;
            if (material == null) return false;

            try
            {
                long total = PngLength(material, "_ImpostorAlbedoMap") + PngLength(material, "_ImpostorNormalMap");
                if (material.IsKeywordEnabled("_IMPOSTOR_MIXED_LIGHTING"))
                    total += PngLength(material, "_ImpostorLightingMask");
                bytes = total;
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }

        private static long PngLength(Material material, string property)
        {
            var texture = material.HasProperty(property) ? material.GetTexture(property) : null;
            var path = texture != null ? AssetDatabase.GetAssetPath(texture) : null;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("The baked PNG is not available.", path);

            return new FileInfo(Path.Combine(Application.dataPath, "..", path)).Length;
        }

        internal static string FormatPngSize(long bytes) => bytes >= MiB
            ? FormattableString.Invariant($"{(double)bytes / MiB:0.##} MiB")
            : bytes >= KiB
                ? FormattableString.Invariant($"{(double)bytes / KiB:0.##} KiB")
                : FormattableString.Invariant($"{bytes} bytes");
    }
}
