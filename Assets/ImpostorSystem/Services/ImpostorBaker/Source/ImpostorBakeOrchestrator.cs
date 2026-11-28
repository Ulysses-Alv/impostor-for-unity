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

        internal static GameObject Bake(Impostor source, string directory, Func<int, int, bool> isCancelled = null)
        {
            if (!ImpostorAssetCreator.IsValidDestination(directory))
                throw new ArgumentException("Choose an existing folder inside Assets.");
            ValidatePipeline();
            var (data, meshes) = Prepare(source);
            string previousPipelineTag = Shader.globalRenderPipeline;
            Material baker = null;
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

                var runtimeShader = FindShader(RuntimeShader);
                baker = new Material(FindShader(BakerShader)) { hideFlags = HideFlags.HideAndDontSave };
                using var atlases = ImpostorAtlasRenderer.Bake(data, meshes, baker, isCancelled);
                return ImpostorAssetCreator.CreateAssets(source.name, directory, data, atlases, runtimeShader);
            }
            finally
            {
                if (baker != null) Object.DestroyImmediate(baker);
                Shader.globalRenderPipeline = previousPipelineTag;
            }
        }

        internal static (ImpostorData data, List<BakeMesh> meshes) Prepare(Impostor source)
        {
            if (source == null || !source.gameObject.activeInHierarchy)
                throw new ArgumentException("Select an active source object.");
            int resolution = source.AtlasResolution;
            int frames = source.FramesCount;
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

                string label = renderer.name;
                if (renderer.transform != root && !renderer.transform.IsChildOf(root))
                    throw new ArgumentException($"{label}: the LOD0 renderer must be under {source.name}.");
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

            return (new ImpostorData(resolution, frames, source.IsHemisphere, bounds), meshes);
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
