using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ImpostorPlugin.Editor
{
    // Editor notifications can also be raised by our own hidden preview scene. Compare the actual
    // capture inputs before discarding a preview, rather than reacting to every notification.
    internal sealed class ImpostorPreviewInputs
    {
        private readonly GameObject _source;
        private readonly ImpostorData _data;
        private readonly IReadOnlyList<BakeMesh> _meshes;
        private readonly Dictionary<Object, int> _assetVersions = new();
        private readonly Dictionary<string, Hash128> _dependencyHashes = new();

        internal ImpostorPreviewInputs(GameObject source, ImpostorData data, IReadOnlyList<BakeMesh> meshes)
        {
            _source = source;
            _data = data;
            _meshes = meshes;
            foreach (var mesh in meshes)
            {
                Remember(mesh.Mesh);
                foreach (var material in mesh.Materials)
                {
                    Remember(material);
                    foreach (var property in material.GetTexturePropertyNameIDs())
                        Remember(material.GetTexture(property));
                }
            }
        }

        internal bool Matches(GameObject source, ImpostorData data, IReadOnlyList<BakeMesh> meshes)
        {
            if (source == null || source != _source || data == null || data.AtlasResolution != _data.AtlasResolution ||
                data.FramesCount != _data.FramesCount || data.IsHemisphere != _data.IsHemisphere ||
                !data.Center.Equals(_data.Center) || !data.Radius.Equals(_data.Radius) || meshes.Count != _meshes.Count)
                return false;

            for (int i = 0; i < meshes.Count; i++)
            {
                var previous = _meshes[i];
                var current = meshes[i];
                if (previous.Mesh != current.Mesh || !previous.LocalToBake.Equals(current.LocalToBake) ||
                    previous.Materials.Length != current.Materials.Length)
                    return false;
                for (int slot = 0; slot < current.Materials.Length; slot++)
                    if (previous.Materials[slot] != current.Materials[slot] || previous.UnlitSlots[slot] != current.UnlitSlots[slot])
                        return false;
            }
            foreach (var asset in _assetVersions)
                if (asset.Key == null || EditorUtility.GetDirtyCount(asset.Key.GetEntityId()) != asset.Value) return false;
            return true;
        }

        internal bool AssetsReimported()
        {
            foreach (var dependency in _dependencyHashes)
                if (AssetDatabase.GetAssetDependencyHash(dependency.Key) != dependency.Value) return true;
            return false;
        }

        private void Remember(Object asset)
        {
            if (asset == null || _assetVersions.ContainsKey(asset)) return;
            _assetVersions.Add(asset, EditorUtility.GetDirtyCount(asset.GetEntityId()));
            string path = AssetDatabase.GetAssetPath(asset);
            if (!string.IsNullOrEmpty(path) &&
                (path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal)) &&
                !_dependencyHashes.ContainsKey(path))
                _dependencyHashes.Add(path, AssetDatabase.GetAssetDependencyHash(path));
        }
    }
}
