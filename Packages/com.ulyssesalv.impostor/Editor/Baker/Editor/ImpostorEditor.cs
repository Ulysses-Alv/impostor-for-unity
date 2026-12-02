using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ImpostorPlugin.Editor
{
    [CustomEditor(typeof(Impostor))]
    internal sealed class ImpostorEditor : UnityEditor.Editor
    {
        private static readonly int[] AtlasSizes = { 512, 1024, 2048, 4096 };
        private static readonly string[] AtlasLabels = { "512", "1024", "2048", "4096" };
        private string _error;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var atlas = serializedObject.FindProperty("_atlasResolution");
            var frames = serializedObject.FindProperty("_framesCount");
            int resolution = EditorGUILayout.IntPopup("Atlas Resolution", atlas.intValue, AtlasLabels, AtlasSizes);
            if (resolution != atlas.intValue)
                atlas.intValue = resolution;

            EditorGUILayout.PropertyField(frames, new GUIContent("Frames Count", "Views per atlas axis. Enter an even number from 4 to 16."));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_isHemiSphere"), new GUIContent("Hemisphere"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_disableParallax"),
                new GUIContent("Disable Parallax", "Skip parallax correction while retaining reconstructed depth."));
            serializedObject.ApplyModifiedProperties();

            if (!string.IsNullOrEmpty(_error))
                EditorGUILayout.HelpBox(_error, MessageType.Error);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("Bake Impostor"))
                    Bake((Impostor)target);
            }
        }

        private void Bake(Impostor source)
        {
            _error = null;
            string path = EditorUtility.OpenFolderPanel("Select impostor output folder inside Assets", Application.dataPath, "");
            if (string.IsNullOrEmpty(path))
                return;

            try
            {
                string directory = Path.GetFullPath(path).Equals(Path.GetFullPath(Application.dataPath), StringComparison.OrdinalIgnoreCase)
                    ? "Assets"
                    : FileUtil.GetProjectRelativePath(path)?.Replace('\\', '/');
                GameObject prefab = ImpostorBakeOrchestrator.Bake(source, directory, (frame, total) =>
                    EditorUtility.DisplayCancelableProgressBar("Baking impostor", $"View {frame + 1} of {total}", (float)frame / total));

                Selection.activeObject = prefab;
                EditorGUIUtility.PingObject(prefab);
                Debug.Log($"[Impostor] Created {AssetDatabase.GetAssetPath(prefab)}", prefab);
            }
            catch (OperationCanceledException)
            {
                Debug.Log("[Impostor] Bake cancelled. No output was written.", source);
            }
            catch (Exception exception)
            {
                _error = exception.Message;
                Debug.LogError($"[Impostor] {_error}", source);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
