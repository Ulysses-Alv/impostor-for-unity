using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ImpostorPlugin
{
    internal static class ImpostorAssetCreator
    {
        internal static bool IsValidDestination(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\\'))
                return false;
            if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal))
                return false;
            foreach (string segment in path.Split('/'))
                if (segment is "" or "." or "..") return false;
            return AssetDatabase.IsValidFolder(path);
        }

        internal static GameObject CreateAssets(string sourceName, string directory, ImpostorData data,
            BakedAtlases atlases, Shader runtimeShader)
        {
            string name = string.Join("_", sourceName.Split(Path.GetInvalidFileNameChars())).Trim() + "_Impostor";
            string requestedPath = AssetDatabase.GenerateUniqueAssetPath($"{directory}/{name}");
            string folderGuid = AssetDatabase.CreateFolder(directory, Path.GetFileName(requestedPath));
            if (string.IsNullOrEmpty(folderGuid))
                throw new IOException($"Can't create an impostor output folder inside '{directory}'.");
            string folder = AssetDatabase.GUIDToAssetPath(folderGuid);

            Material material = null;
            Mesh mesh = null;
            GameObject temporary = null;
            Scene preview = default;
            bool complete = false;
            try
            {
                var albedo = SaveAtlas(atlases.Albedo, $"{folder}/{name}AlbedoMap.png", false);
                var normals = SaveAtlas(atlases.NormalDepth, $"{folder}/{name}NormalMap.png", true);

                material = new Material(runtimeShader) { name = $"{name}Material" };
                material.SetTexture("_ImpostorAlbedoMap", albedo);
                material.SetTexture("_ImpostorNormalMap", normals);
                if (atlases.Lighting == ImpostorLighting.Unlit)
                {
                    material.EnableKeyword("_IMPOSTOR_UNLIT");
                }
                else if (atlases.Lighting == ImpostorLighting.Mixed)
                {
                    var mask = SaveAtlas(atlases.LightingMask, $"{folder}/{name}LightingMask.png", true, singleChannel: true);
                    material.SetTexture("_ImpostorLightingMask", mask);
                    material.EnableKeyword("_IMPOSTOR_MIXED_LIGHTING");
                }

                material.SetFloat("_ImpostorIsHalfSphere", data.IsHemisphere ? 1f : 0f);
                material.SetKeyword(new UnityEngine.Rendering.LocalKeyword(runtimeShader, "_IMPOSTOR_USE_HEMI"),
                    data.IsHemisphere);
                material.SetFloat("_ImpostorFrames", data.FramesCount);
                material.SetFloat("_ImpostorSize", data.Radius);
                material.SetFloat("_DepthSize", data.Radius * 2f);
                material.SetVector("_ImpostorOffset", data.Center);
                AssetDatabase.CreateAsset(material, $"{folder}/{name}.mat");

                mesh = ImpostorMeshFactory.Create(data.Center, data.Radius);
                AssetDatabase.CreateAsset(mesh, $"{folder}/{name}Mesh.asset");

                preview = EditorSceneManager.NewPreviewScene();
                temporary = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
                SceneManager.MoveGameObjectToScene(temporary, preview);
                temporary.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = temporary.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                if (atlases.Lighting == ImpostorLighting.Unlit)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                var prefab = PrefabUtility.SaveAsPrefabAsset(temporary, $"{folder}/{name}.prefab", out bool success);
                if (!success || prefab == null)
                    throw new IOException($"Couldn't save prefab in '{folder}'.");

                complete = true;
                return prefab;
            }
            finally
            {
                if (temporary != null) Object.DestroyImmediate(temporary);
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
                if (mesh != null && !AssetDatabase.Contains(mesh)) Object.DestroyImmediate(mesh);
                if (material != null && !AssetDatabase.Contains(material)) Object.DestroyImmediate(material);
                if (!complete && !string.IsNullOrEmpty(folder) && !AssetDatabase.DeleteAsset(folder))
                    Debug.LogWarning($"[Impostor] Could not remove the incomplete bake at '{folder}'.");
            }
        }

        private static Texture2D SaveAtlas(RenderTexture source, string path, bool linear, bool singleChannel = false)
        {
            var oldTarget = RenderTexture.active;
            var format = singleChannel ? TextureFormat.R8 : TextureFormat.RGBA32;
            var image = new Texture2D(source.width, source.height, format, false, linear);
            try
            {
                RenderTexture.active = source;
                image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = oldTarget;
                Object.DestroyImmediate(image);
            }

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(path) is not TextureImporter settings)
                throw new IOException($"Can't import atlas at '{path}'.");
            settings.textureType = singleChannel ? TextureImporterType.SingleChannel : TextureImporterType.Default;
            if (singleChannel)
            {
                var channel = new TextureImporterSettings();
                settings.ReadTextureSettings(channel);
                channel.singleChannelComponent = TextureImporterSingleChannelComponent.Red;
                settings.SetTextureSettings(channel);
            }
            settings.maxTextureSize = source.width;
            settings.alphaSource = singleChannel ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
            settings.alphaIsTransparency = false;
            settings.sRGBTexture = !linear;
            settings.mipmapEnabled = false;
            settings.npotScale = TextureImporterNPOTScale.None;
            settings.filterMode = FilterMode.Bilinear;
            settings.wrapMode = TextureWrapMode.Clamp;
            settings.textureCompression = TextureImporterCompression.Uncompressed;
            settings.SaveAndReimport();

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null || texture.width != source.width || texture.height != source.height)
                throw new IOException($"Atlas '{path}' was not imported at the requested dimensions.");
            return texture;
        }
    }
}
