using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ImpostorPlugin.Tests
{
    public static class ImpostorVerification
    {
        [MenuItem("Tools/Impostor/Create verification scene")]
        private static void CreateSceneFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                CreateScene();
        }

        // Batch mode: -executeMethod ImpostorPlugin.Tests.ImpostorVerification.BuildWindows
        public static void BuildWindows()
        {
            string scene = CreateScene();
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            var previousApis = PlayerSettings.GetGraphicsAPIs(target);
            bool automatic = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            try
            {
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.Direct3D11 });
                Directory.CreateDirectory("Build/ImpostorVerification");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scene },
                    locationPathName = "Build/ImpostorVerification/ImpostorVerification.exe",
                    target = target,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException($"Verification player: {report.summary.result} ({report.summary.totalErrors} errors).");
            }
            finally
            {
                PlayerSettings.SetGraphicsAPIs(target, previousApis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, automatic);
            }
        }

        private static string CreateScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets",
                Path.GetFileName(AssetDatabase.GenerateUniqueAssetPath("Assets/ImpostorVerification"))));

            var comparison = VerificationProp.Create(folder, "Original");
            comparison.transform.position = Vector3.left * 4.5f;
            var sphere = VerificationProp.Create(folder, "Sphere LOD");
            var hemisphere = VerificationProp.Create(folder, "Mixed hemisphere LOD",
                shaftShader: ImpostorBakeOrchestrator.SimpleLitShader,
                headShader: ImpostorBakeOrchestrator.UnlitShader);
            const string unlitShader = ImpostorBakeOrchestrator.UnlitShader;
            var unlit = VerificationProp.Create(folder, "Unlit LOD", unlitShader, unlitShader, unlitShader);
            sphere.transform.position = Vector3.left * 1.5f;
            hemisphere.transform.position = Vector3.right * 1.5f;
            unlit.transform.position = Vector3.right * 4.5f;
            VerificationProp.SetHemisphere(hemisphere, true);
            SetUpLOD(sphere, folder, scene);
            SetUpLOD(hemisphere, folder, scene);
            SetUpLOD(unlit, folder, scene);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground (shadow receiver)";
            ground.transform.localScale = new Vector3(7f, 1f, 7f);
            ground.GetComponent<Renderer>().sharedMaterial = VerificationProp.CreateMaterial(folder, "Ground",
                new Color(0.38f, 0.42f, 0.48f));

            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.intensity = 1.2f;
            light.transform.rotation = Quaternion.Euler(37f, -26f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.gray * 0.6f;

            var pivot = new GameObject("Camera orbit (near and far)");
            pivot.transform.position = new Vector3(0, 2.3f, 0);
            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.transform.SetParent(pivot.transform, false);
            camera.transform.localPosition = new Vector3(0f, 1f, -10f);
            camera.transform.localRotation = Quaternion.Euler(4f, 0f, 0f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.25f, 0.31f, 0.42f);

            var clip = new AnimationClip { legacy = true, name = "Orbit", wrapMode = WrapMode.Loop };
            clip.SetCurve("", typeof(Transform), "localEulerAnglesRaw.y", AnimationCurve.Linear(0, 0, 16, 360));
            clip.SetCurve("Camera", typeof(Transform), "localPosition.z",
                new AnimationCurve(new Keyframe(0f, -10f), new Keyframe(8f, -27f), new Keyframe(16f, -10f)));
            AssetDatabase.CreateAsset(clip, $"{folder}/Orbit.anim");
            var animation = pivot.AddComponent<Animation>();
            animation.AddClip(clip, "Orbit");
            animation.clip = clip;
            animation.playAutomatically = true;

            string path = $"{folder}/Verification.unity";
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new IOException($"Could not save {path}.");
            return path;
        }

        private static void SetUpLOD(Impostor source, string folder, Scene scene)
        {
            var original = source.GetComponentsInChildren<MeshRenderer>().Cast<Renderer>().ToArray();
            var prefab = ImpostorBakeOrchestrator.Bake(source, folder);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.SetParent(source.transform, false);
            var group = source.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[]
            {
                new LOD(0.35f, original),
                new LOD(0.02f, new Renderer[] { instance.GetComponent<MeshRenderer>() })
            });
            group.RecalculateBounds();
        }
    }
}
