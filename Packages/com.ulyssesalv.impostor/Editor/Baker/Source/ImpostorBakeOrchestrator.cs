using System;
using System.Collections.Generic;
using ImpostorPlugin.Utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace ImpostorPlugin
{
    internal enum ImpostorLighting
    {
        Lit,
        Unlit,
        Mixed
    }

    internal sealed class BakeMesh
    {
        internal readonly Mesh Mesh;
        internal readonly string Name;
        internal readonly Matrix4x4 LocalToBake;
        internal readonly Material[] Materials;
        internal readonly int[] Passes;
        internal readonly bool[] UnlitSlots;

        internal BakeMesh(string name, Mesh mesh, Matrix4x4 localToBake, Material[] materials, bool[] unlitSlots)
        {
            Name = name;
            Mesh = mesh;
            LocalToBake = localToBake;
            Materials = materials;
            Passes = new int[materials.Length];
            UnlitSlots = unlitSlots;
        }
    }

    internal static class ImpostorBakeOrchestrator
    {
        internal const string SourceShader = "Universal Render Pipeline/Lit";
        internal const string SimpleLitShader = "Universal Render Pipeline/Simple Lit";
        internal const string UnlitShader = "Universal Render Pipeline/Unlit";
        internal const string BakerShader = "IMP/ImpostorBaker";
        internal const string RuntimeShader = "Impostor/ImpostorURP";

        internal static GameObject Bake(Impostor source, string directory, Func<int, int, bool> isCancelled = null) =>
            Bake(source != null ? source.gameObject : null, ImpostorBakeSettings.FromComponent(source), directory, isCancelled);

        internal static GameObject Bake(GameObject source, ImpostorBakeSettings settings, string directory,
            Func<int, int, bool> isCancelled = null)
        {
            if (!ImpostorAssetCreator.IsValidDestination(directory))
                throw new ArgumentException("Choose an existing folder inside Assets.");
            var (data, meshes) = Prepare(source, settings);
            return Capture(data, meshes, data.AtlasResolution, isCancelled,
                (atlases, shader) => ImpostorAssetCreator.CreateAssets(source.name, directory, data, atlases, shader));
        }

        internal static ImpostorPreviewContent Preview(ImpostorData data, IReadOnlyList<BakeMesh> meshes,
            Func<int, int, bool> isCancelled = null) =>
            Capture(data, meshes, ImpostorPreviewContent.AtlasResolution, isCancelled,
                (atlases, shader) => ImpostorPreviewContent.Create(data, atlases, shader));

        internal static Texture2D PreviewCaptureView(ImpostorData data, IReadOnlyList<BakeMesh> meshes, int viewIndex) =>
            Capture(data, meshes, Math.Min(data.FrameResolution, 256), null, (tile, _) =>
            {
                var image = ImpostorAssetCreator.ReadAtlas(tile.Albedo, linear: false);
                try
                {
                    image.hideFlags = HideFlags.HideAndDontSave;
                    image.wrapMode = TextureWrapMode.Clamp;
                    image.filterMode = FilterMode.Point;
                    image.Apply(updateMipmaps: false);
                    return image;
                }
                catch
                {
                    Object.DestroyImmediate(image);
                    throw;
                }
            }, viewIndex);

        private static T Capture<T>(ImpostorData data, IReadOnlyList<BakeMesh> meshes, int rasterSize,
            Func<int, int, bool> isCancelled, Func<BakedAtlases, Shader, T> finish, int? viewIndex = null)
        {
            var (runtimeShader, bakerShader) = ValidateCapture(meshes, rasterSize);
            string previousPipelineTag = Shader.globalRenderPipeline;
            Material baker = null;
            try
            {
                Shader.globalRenderPipeline = UniversalRenderPipeline.k_ShaderTagName;
                baker = new Material(bakerShader) { hideFlags = HideFlags.HideAndDontSave };
                using var atlases = viewIndex is int index
                    ? ImpostorAtlasRenderer.CaptureTile(data, meshes, baker, rasterSize, index)
                    : ImpostorAtlasRenderer.Bake(data, meshes, baker, isCancelled, rasterSize);
                return finish(atlases, runtimeShader);
            }
            finally
            {
                if (baker != null) Object.DestroyImmediate(baker);
                Shader.globalRenderPipeline = previousPipelineTag;
            }
        }

        internal static (Shader runtime, Shader baker) ValidateCapture(IReadOnlyList<BakeMesh> meshes, int atlasSize)
        {
            ValidatePipeline();
            if (atlasSize > SystemInfo.maxTextureSize)
                throw new InvalidOperationException($"This graphics device cannot render a {atlasSize}px atlas. Pick a smaller atlas.");
            string previousPipelineTag = Shader.globalRenderPipeline;
            try
            {
                // In batch mode Unity may not have selected URP's SubShaders via a camera render yet.
                Shader.globalRenderPipeline = UniversalRenderPipeline.k_ShaderTagName;
                foreach (var draw in meshes)
                {
                    for (int i = 0; i < draw.Materials.Length; i++)
                    {
                        draw.Passes[i] = draw.Materials[i].FindPass("GBuffer");
                        if (draw.Passes[i] < 0)
                            throw new ArgumentException($"{draw.Name}, material slot {i + 1}: '{draw.Materials[i].shader.name}' has no active GBuffer pass.");
                    }
                }

                return (FindShader(RuntimeShader), FindShader(BakerShader));
            }
            finally
            {
                Shader.globalRenderPipeline = previousPipelineTag;
            }
        }

        internal static (ImpostorData data, List<BakeMesh> meshes) Prepare(Impostor source) =>
            Prepare(source != null ? source.gameObject : null, ImpostorBakeSettings.FromComponent(source));

        internal static (ImpostorData data, List<BakeMesh> meshes) Prepare(GameObject source, ImpostorBakeSettings settings)
        {
            if (source == null || !source.activeInHierarchy)
                throw new ArgumentException("Select an active source object.");
            int resolution = settings.AtlasResolution;
            int frames = settings.FramesCount;
            if (resolution != 512 && resolution != 1024 && resolution != 2048 && resolution != 4096)
                throw new ArgumentException("Choose an atlas size of 512, 1024, 2048 or 4096.");
            if (frames < 4 || frames > 16 || frames % 2 != 0 || resolution / frames < 32)
                throw new ArgumentException("Frames Count must be even, from 4 to 16, with at least 32 pixels per tile.");

            var root = source.transform;
            if (Mathf.Abs(root.localToWorldMatrix.determinant) == 0f)
                throw new ArgumentException($"{source.name}: the source has a zero scale.");
            var group = source.GetComponent<LODGroup>();
            foreach (var nested in source.GetComponentsInChildren<LODGroup>())
            {
                if (nested != group)
                    throw new ArgumentException($"{nested.name}: nested LODGroups are not supported. Bake each source separately.");
            }

            Renderer[] renderers;
            if (group != null)
            {
                var lods = group.GetLODs();
                renderers = lods.Length > 0 ? lods[0].renderers : Array.Empty<Renderer>();
            }
            else
            {
                renderers = source.GetComponentsInChildren<Renderer>();
            }

            var meshes = new List<BakeMesh>();
            var seen = new HashSet<Renderer>();
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || !seen.Add(renderer))
                    continue;

                if (renderer.transform != root && !renderer.transform.IsChildOf(root))
                    throw new ArgumentException($"{renderer.name}: move the LOD0 renderer under {source.name} or remove it from LOD0.");
                string label = renderer.transform == root ? source.name :
                    $"{source.name}/{AnimationUtility.CalculateTransformPath(renderer.transform, root)}";
                if (renderer is not MeshRenderer || !renderer.TryGetComponent<MeshFilter>(out var filter) ||
                    filter.sharedMesh == null || filter.sharedMesh.subMeshCount == 0 || filter.sharedMesh.vertexCount == 0)
                    throw new ArgumentException($"{label}: expected a static MeshRenderer with a non-empty MeshFilter.");
                if (renderer.HasPropertyBlock())
                    throw new ArgumentException($"{label}: MaterialPropertyBlock overrides are not supported. Apply them to the material.");

                var mesh = filter.sharedMesh;
                var matrix = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                if (Mathf.Abs(matrix.determinant) == 0f)
                    throw new ArgumentException($"{label}: the mesh has a zero scale.");

                var materials = renderer.sharedMaterials;
                if (materials.Length != mesh.subMeshCount)
                    throw new ArgumentException($"{label}: expected one material for each of its {mesh.subMeshCount} submeshes.");
                var unlitSlots = new bool[materials.Length];
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    string slot = $"{label}, material slot {i + 1}";
                    string shaderName = material != null && material.shader != null ? material.shader.name : null;
                    if (shaderName is not (SourceShader or SimpleLitShader or UnlitShader))
                        throw new ArgumentException($"{slot}: use URP/Lit, URP/Simple Lit or URP/Unlit (found '{shaderName ?? "no shader"}').");
                    if (material.GetFloat("_Surface") != 0f)
                        throw new ArgumentException($"{slot}: switch Surface Type to Opaque. Alpha Clipping is supported.");
                    if (material.GetFloat("_ZWrite") < 0.5f)
                        throw new ArgumentException($"{slot}: enable depth writing (ZWrite) for the bake.");
                    unlitSlots[i] = shaderName == UnlitShader;
                }

                meshes.Add(new BakeMesh(label, mesh, matrix, materials, unlitSlots));
            }

            if (meshes.Count == 0)
                throw new ArgumentException($"{source.name}: no enabled MeshRenderers to bake.");
            var bounds = ImpostorBoundsCalculator.Calculate(meshes);
            float extent = bounds.extents.magnitude;
            if (!(extent > 0.000001f) || float.IsInfinity(extent))
                throw new ArgumentException($"{source.name}: source bounds are empty or invalid.");

            return (new ImpostorData(resolution, frames, settings.IsHemisphere, bounds, settings.DisableParallax), meshes);
        }

        private static Shader FindShader(string name)
        {
            var shader = Shader.Find(name);
            if (shader == null)
                throw new InvalidOperationException($"Shader '{name}' is missing.");
            if (!shader.isSupported || ShaderUtil.ShaderHasError(shader))
            {
                var messages = ShaderUtil.GetShaderMessages(shader);
                string details = messages.Length == 0 ? "Check the graphics API and render pipeline."
                    : $"{messages[0].file}:{messages[0].line}: {messages[0].message}";
                throw new InvalidOperationException($"Shader '{name}' is unsupported or has compilation errors. {details}");
            }
            return shader;
        }

        private static void ValidatePipeline()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset asset)
                throw new InvalidOperationException("Set a URP asset as the active render pipeline.");
            using var settings = new SerializedObject(asset);
            int index = settings.FindProperty("m_DefaultRendererIndex")?.intValue ?? -1;
            if (index < 0 || index >= asset.rendererDataList.Length ||
                asset.rendererDataList[index] is not UniversalRendererData renderer ||
                renderer.renderingMode != RenderingMode.Forward)
                throw new InvalidOperationException("Set the active URP asset's default Universal Renderer to Forward.");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || SystemInfo.supportedRenderTargetCount < 4)
                throw new InvalidOperationException("Baking requires a graphics device with at least four simultaneous render targets.");
        }
    }
}
