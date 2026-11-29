using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ImpostorPlugin
{
    internal sealed class BakedAtlases : IDisposable
    {
        internal RenderTexture Albedo { get; private set; }
        internal RenderTexture NormalDepth { get; private set; }
        internal RenderTexture LightingMask { get; private set; }
        internal ImpostorLighting Lighting { get; }

        internal BakedAtlases(int size, ImpostorLighting lighting)
        {
            Lighting = lighting;
            try
            {
                Albedo = ImpostorAtlasRenderer.Allocate(size, ImpostorAtlasRenderer.ColorFormat);
                NormalDepth = ImpostorAtlasRenderer.Allocate(size, ImpostorAtlasRenderer.DataFormat);
                if (lighting == ImpostorLighting.Mixed)
                    LightingMask = ImpostorAtlasRenderer.Allocate(size, ImpostorAtlasRenderer.MaskFormat);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (Albedo != null) RenderTexture.ReleaseTemporary(Albedo);
            if (NormalDepth != null) RenderTexture.ReleaseTemporary(NormalDepth);
            if (LightingMask != null) RenderTexture.ReleaseTemporary(LightingMask);
            Albedo = null;
            NormalDepth = null;
            LightingMask = null;
        }
    }

    internal static class ImpostorAtlasRenderer
    {
        internal const GraphicsFormat ColorFormat = GraphicsFormat.R8G8B8A8_SRGB;
        internal const GraphicsFormat DataFormat = GraphicsFormat.R8G8B8A8_UNorm;
        internal const GraphicsFormat MaskFormat = GraphicsFormat.R8_UNorm;
        private const string RenderPassKeyword = "_RENDER_PASS_ENABLED";
        private const string PackedNormalsKeyword = "_GBUFFER_NORMALS_OCT";

        internal static BakedAtlases Bake(ImpostorData data, IReadOnlyList<BakeMesh> meshes, Material baker,
            Func<int, int, bool> isCancelled, int rasterSize) =>
            RenderViews(data, meshes, baker, rasterSize, rasterSize / data.FramesCount, 0, data.Snapshots.Length, isCancelled);

        internal static BakedAtlases CaptureTile(ImpostorData data, IReadOnlyList<BakeMesh> meshes, Material baker,
            int tileSize, int viewIndex)
        {
            if ((uint)viewIndex >= (uint)data.Snapshots.Length)
                throw new ArgumentOutOfRangeException(nameof(viewIndex));
            return RenderViews(data, meshes, baker, tileSize, tileSize, viewIndex, 1, null);
        }

        private static BakedAtlases RenderViews(ImpostorData data, IReadOnlyList<BakeMesh> meshes, Material baker,
            int rasterSize, int size, int firstView, int viewCount, Func<int, int, bool> isCancelled)
        {
            var oldTarget = RenderTexture.active;
            bool oldSrgbWrite = GL.sRGBWrite;
            bool renderPassEnabled = Shader.IsKeywordEnabled(RenderPassKeyword);
            bool packedNormals = Shader.IsKeywordEnabled(PackedNormalsKeyword);
            var buffers = new List<RenderTexture>();
            BakedAtlases atlases = null;

            RenderTexture Reserve(GraphicsFormat format, int depthBits = 0)
            {
                var texture = Allocate(size, format, depthBits);
                buffers.Add(texture);
                return texture;
            }

            try
            {
                if (isCancelled?.Invoke(0, viewCount) == true)
                    throw new OperationCanceledException();

                var lighting = ClassifyLighting(meshes);
                bool mixed = lighting == ImpostorLighting.Mixed;
                atlases = new BakedAtlases(rasterSize, lighting);
                Clear(atlases.Albedo);
                Clear(atlases.NormalDepth);
                if (mixed) Clear(atlases.LightingMask);

                var gAlbedo = Reserve(ColorFormat);
                var gMaterial = Reserve(DataFormat);
                var gNormals = Reserve(GraphicsFormat.R8G8B8A8_SNorm);
                var gLighting = Reserve(GraphicsFormat.R16G16B16A16_SFloat);
                var gDepth = Reserve(GraphicsFormat.None, 24);
                var packedColor = Reserve(ColorFormat);
                var packedData = Reserve(DataFormat);
                RenderTargetIdentifier[] targets = { gAlbedo, gMaterial, gNormals, gLighting };
                baker.SetTexture("_CoverageMap", gLighting);
                baker.SetTexture("_DepthMap", gDepth);
                RenderTexture unlitCoverage = null;
                RenderTexture packedMask = null;
                RenderTargetBinding unlitTargets = default;
                if (mixed)
                {
                    unlitCoverage = Reserve(GraphicsFormat.R16G16B16A16_SFloat);
                    packedMask = Reserve(MaskFormat);
                    baker.SetTexture("_UnlitCoverageMap", unlitCoverage);
                    baker.EnableKeyword("_IMPOSTOR_BAKE_MIXED");

                    // Only target 3 changes. The Unlit draws must see the depth and
                    // retain the color/normal data written by the illuminated draws.
                    const RenderBufferLoadAction load = RenderBufferLoadAction.Load;
                    const RenderBufferStoreAction store = RenderBufferStoreAction.Store;
                    unlitTargets = new RenderTargetBinding(
                        new RenderTargetIdentifier[] { gAlbedo, gMaterial, gNormals, unlitCoverage },
                        new[] { load, load, load, load }, new[] { store, store, store, store },
                        gDepth, load, store);
                }

                // Use URP Lit's four color targets with signed, unpacked world-space normals.
                Shader.DisableKeyword(RenderPassKeyword);
                Shader.DisableKeyword(PackedNormalsKeyword);
                using var commands = new CommandBuffer { name = "Impostor capture" };
                for (int index = 0; index < viewCount; index++)
                {
                    if (index > 0 && isCancelled?.Invoke(index, viewCount) == true)
                        throw new OperationCanceledException();

                    GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                    DrawFrame(commands, data, data.Snapshots[firstView + index], size, meshes, targets, gDepth, unlitCoverage, unlitTargets);
                    baker.SetTexture("_MainTex", gAlbedo);
                    Graphics.Blit(gAlbedo, packedColor, baker, 0);
                    GL.sRGBWrite = false;
                    baker.SetTexture("_MainTex", gNormals);
                    Graphics.Blit(gNormals, packedData, baker, 1);

                    int x = index % data.FramesCount * size;
                    int y = index / data.FramesCount * size;
                    Graphics.CopyTexture(packedColor, 0, 0, 0, 0, size, size, atlases.Albedo, 0, 0, x, y);
                    Graphics.CopyTexture(packedData, 0, 0, 0, 0, size, size, atlases.NormalDepth, 0, 0, x, y);
                    if (mixed)
                    {
                        Graphics.Blit(gNormals, packedMask, baker, 2);
                        Graphics.CopyTexture(packedMask, 0, 0, 0, 0, size, size, atlases.LightingMask, 0, 0, x, y);
                    }
                }

                return atlases;
            }
            catch
            {
                // The active render target must be restored before releasing temporary textures.
                RenderTexture.active = oldTarget;
                atlases?.Dispose();
                throw;
            }
            finally
            {
                RenderTexture.active = oldTarget;
                GL.sRGBWrite = oldSrgbWrite;
                RestoreKeyword(RenderPassKeyword, renderPassEnabled);
                RestoreKeyword(PackedNormalsKeyword, packedNormals);
                foreach (var buffer in buffers)
                    RenderTexture.ReleaseTemporary(buffer);
            }
        }

        internal static ImpostorLighting ClassifyLighting(IReadOnlyList<BakeMesh> meshes)
        {
            bool lit = false;
            bool unlit = false;
            foreach (var draw in meshes)
            foreach (bool isUnlit in draw.UnlitSlots)
            {
                if (isUnlit) unlit = true;
                else lit = true;
                if (lit && unlit) return ImpostorLighting.Mixed;
            }

            return unlit ? ImpostorLighting.Unlit : ImpostorLighting.Lit;
        }

        internal static RenderTexture Allocate(int size, GraphicsFormat format, int depthBits = 0)
        {
            if (size > SystemInfo.maxTextureSize ||
                (format != GraphicsFormat.None && !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render)))
                throw new InvalidOperationException($"Cannot render a {size}px impostor target in {format} on this device.");
            var texture = RenderTexture.GetTemporary(size, size, depthBits, format);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        private static void Clear(RenderTexture texture)
        {
            RenderTexture.active = texture;
            GL.Clear(false, true, Color.clear);
        }

        private static void RestoreKeyword(string keyword, bool wasEnabled)
        {
            if (wasEnabled) Shader.EnableKeyword(keyword);
            else Shader.DisableKeyword(keyword);
        }

        internal static Matrix4x4 CaptureView(SnapshotData snapshot)
        {
            Vector3 up = Mathf.Abs(snapshot.direction.y) > 0.999f ? Vector3.forward : Vector3.up;
            return Matrix4x4.TRS(snapshot.position, Quaternion.LookRotation(snapshot.direction, up),
                new Vector3(1, 1, -1)).inverse;
        }

        internal static Matrix4x4 CaptureProjection(ImpostorData data) =>
            Matrix4x4.Ortho(-data.Radius, data.Radius, -data.Radius, data.Radius, 0f, data.Radius * 2f);

        private static void DrawFrame(CommandBuffer commands, ImpostorData data, SnapshotData snapshot, int rasterFrameSize,
            IReadOnlyList<BakeMesh> meshes, RenderTargetIdentifier[] targets, RenderTexture depth,
            RenderTexture unlitCoverage, RenderTargetBinding unlitTargets)
        {
            bool mixed = unlitCoverage != null;
            if (mixed)
            {
                commands.SetRenderTarget(unlitCoverage);
                commands.ClearRenderTarget(false, true, Color.clear);
            }
            commands.SetRenderTarget(targets, depth);
            commands.SetViewport(new Rect(0, 0, rasterFrameSize, rasterFrameSize));
            commands.ClearRenderTarget(true, true, Color.clear);
            commands.SetViewProjectionMatrices(CaptureView(snapshot), CaptureProjection(data));

            DrawSubmeshes(commands, meshes, mixed ? false : (bool?)null);
            if (mixed)
            {
                // URP's GBuffer passes use LEqual; drawing Unlit last gives it depth ties.
                commands.SetRenderTarget(unlitTargets);
                DrawSubmeshes(commands, meshes, true);
            }

            commands.SetInvertCulling(false);
            Graphics.ExecuteCommandBuffer(commands);
            commands.Clear();
        }

        private static void DrawSubmeshes(CommandBuffer commands, IReadOnlyList<BakeMesh> meshes, bool? unlit)
        {
            foreach (var draw in meshes)
            {
                commands.SetInvertCulling(draw.LocalToBake.determinant < 0f);
                for (int i = 0; i < draw.Materials.Length; i++)
                {
                    if (!unlit.HasValue || draw.UnlitSlots[i] == unlit.Value)
                        commands.DrawMesh(draw.Mesh, draw.LocalToBake, draw.Materials[i], i, draw.Passes[i]);
                }
            }
        }
    }
}
