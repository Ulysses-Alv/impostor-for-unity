using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ImpostorPlugin
{
    // Owns everything produced by a transient capture, independently of its viewport.
    internal sealed class ImpostorPreviewContent : IDisposable
    {
        internal const int AtlasResolution = 512;
        internal ImpostorData Data { get; }
        internal Mesh Mesh { get; private set; }
        internal Material Material { get; private set; }
        internal ImpostorLighting Lighting { get; }
        private Texture2D _albedo;
        private Texture2D _normalDepth;
        private Texture2D _mask;

        private ImpostorPreviewContent(ImpostorData data, ImpostorLighting lighting)
        {
            Data = data;
            Lighting = lighting;
        }

        internal static ImpostorPreviewContent Create(ImpostorData data, BakedAtlases atlases, Shader shader)
        {
            var content = new ImpostorPreviewContent(data, atlases.Lighting);
            try
            {
                content._albedo = ImpostorAssetCreator.ReadAtlas(atlases.Albedo, false);
                content._normalDepth = ImpostorAssetCreator.ReadAtlas(atlases.NormalDepth, true);
                Upload(content._albedo);
                Upload(content._normalDepth);
                if (atlases.LightingMask != null)
                {
                    content._mask = ImpostorAssetCreator.ReadAtlas(atlases.LightingMask, true, singleChannel: true);
                    Upload(content._mask);
                }

                content.Mesh = ImpostorMeshFactory.Create(data.Center, data.Radius);
                content.Mesh.hideFlags = HideFlags.HideAndDontSave;
                content.Material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                ImpostorAssetCreator.ConfigureMaterial(content.Material, data, content.Lighting,
                    content._albedo, content._normalDepth, content._mask);
                return content;
            }
            catch
            {
                content.Dispose();
                throw;
            }
        }

        private static void Upload(Texture2D texture)
        {
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        }

        public void Dispose()
        {
            Destroy(Material);
            Destroy(Mesh);
            Destroy(_albedo);
            Destroy(_normalDepth);
            Destroy(_mask);
            Material = null;
            Mesh = null;
            _albedo = _normalDepth = _mask = null;
        }

        private static void Destroy(Object resource)
        {
            if (resource != null) Object.DestroyImmediate(resource);
        }
    }
}
