using UnityEditor;
using UnityEngine;

namespace ImpostorPlugin.Tests
{
    internal static class VerificationProp
    {
        internal static Impostor Create(string folder, string name,
            string baseShader = ImpostorBakeOrchestrator.SourceShader,
            string shaftShader = ImpostorBakeOrchestrator.SourceShader,
            string headShader = ImpostorBakeOrchestrator.SourceShader)
        {
            var root = new GameObject(name);
            Part(root.transform, "Base", new Vector3(0, 0.16f, 0), new Vector3(0.86f, 0.32f, 0.7f),
                CreateMaterial(folder, name + "_Base", Color.cyan, baseShader));
            Part(root.transform, "Shaft", new Vector3(0, 2.1f, 0), new Vector3(0.22f, 3.68f, 0.22f),
                CreateMaterial(folder, name + "_Shaft", Color.yellow, shaftShader));
            Part(root.transform, "Head", new Vector3(0.10f, 4.28f, 0), new Vector3(0.75f, 0.72f, 0.58f),
                CreateMaterial(folder, name + "_Head", Color.magenta, headShader));
            return root.AddComponent<Impostor>();
        }

        internal static Material CreateMaterial(string folder, string name, Color color,
            string shader = ImpostorBakeOrchestrator.SourceShader)
        {
            var material = new Material(Shader.Find(shader)) { color = color };
            AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.mat"));
            return material;
        }

        internal static Texture2D CreateCutoutTexture(string folder)
        {
            var texture = new Texture2D(4, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            // Keep RGB identical so the test measures alpha coverage, not a color change.
            var transparentWhite = new Color(1f, 1f, 1f, 0f);
            texture.SetPixels(new[] { transparentWhite, Color.white, Color.white, transparentWhite });
            texture.Apply();
            AssetDatabase.CreateAsset(texture, AssetDatabase.GenerateUniqueAssetPath($"{folder}/Cutout.asset"));
            return texture;
        }

        internal static void SetHemisphere(Impostor source, bool hemisphere)
        {
            using var settings = new SerializedObject(source);
            settings.FindProperty("_isHemiSphere").boolValue = hemisphere;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Part(Transform root, string name, Vector3 center, Vector3 size, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(root, false);
            part.transform.localPosition = center;
            part.transform.localScale = size;
            part.GetComponent<Renderer>().sharedMaterial = material;
        }
    }
}
