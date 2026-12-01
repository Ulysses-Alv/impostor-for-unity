using System;
using System.Collections;
using System.IO;
using ImpostorPlugin.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace ImpostorPlugin.Tests
{
    internal sealed class ImpostorEditorWorkflowTests
    {
        private GameObject _root;
        private Scene _scene;
        private Scene _previousScene;
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/__ImpostorWindowTests");
            _folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", Path.GetFileName(path)));
            _previousScene = SceneManager.GetActiveScene();
            // A saved scene can be opened additively without saving the user's untitled scene.
            var scenePath = $"{_folder}/Source.unity";
            File.WriteAllText(scenePath, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1660057539 &9223372036854775807\nSceneRoots:\n  m_Roots: []\n");
            AssetDatabase.ImportAsset(scenePath, ImportAssetOptions.ForceSynchronousImport);
            _scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(_scene);
            var component = VerificationProp.Create(_folder, "Transformed prop", shaftShader: ImpostorBakeOrchestrator.UnlitShader);
            _root = component.gameObject;
            Object.DestroyImmediate(component);
            _root.transform.SetPositionAndRotation(new Vector3(-4f, 2f, 9f), Quaternion.Euler(27f, 42f, -10f));
            _root.transform.localScale = new Vector3(1.35f, 0.7f, 2f);
        }

        [TearDown]
        public void TearDown()
        {
            if (_previousScene.IsValid()) SceneManager.SetActiveScene(_previousScene);
            if (_scene.IsValid()) EditorSceneManager.CloseScene(_scene, true);
            if (!string.IsNullOrEmpty(_folder)) AssetDatabase.DeleteAsset(_folder);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SceneOverlayUsesBakerFramingWithTransformedRoot(bool hemisphere)
        {
            var (data, _) = ImpostorBakeOrchestrator.Prepare(_root, new ImpostorBakeSettings(4096, 16, hemisphere));
            Assert.That(data.Snapshots.Length, Is.EqualTo(256));
            var rootMatrix = _root.transform.localToWorldMatrix;
            for (int i = 0; i < data.Snapshots.Length; i++)
            {
                var overlay = ImpostorCaptureHandles.ClipToWorld(data, i, rootMatrix);
                var snapshot = data.Snapshots[i];
                var position = rootMatrix.MultiplyPoint3x4(snapshot.position);
                Assert.That(Vector3.Distance(overlay.MultiplyPoint3x4(new Vector3(0f, 0f, -1f)), position), Is.LessThan(0.0001f));
                var throughCenter = overlay.MultiplyPoint3x4(Vector3.zero);
                Assert.That(Vector3.Distance(throughCenter, rootMatrix.MultiplyPoint3x4(data.Center)), Is.LessThan(0.0001f));

                var sample = new Vector3(1f, -1f, 1f);
                var rootPoint = rootMatrix.inverse.MultiplyPoint3x4(overlay.MultiplyPoint3x4(sample));
                var clip = ImpostorAtlasRenderer.CaptureProjection(data) * ImpostorAtlasRenderer.CaptureView(snapshot);
                Assert.That(Vector3.Distance(clip.MultiplyPoint3x4(rootPoint), sample), Is.LessThan(0.0001f));
            }
        }

        [UnityTest]
        public IEnumerator WindowListsLod0AndExplainsTheBlockingMaterialSlot()
        {
            var previousSelection = Selection.objects;
            var window = ScriptableObject.CreateInstance<ImpostorBakeWindow>();
            try
            {
                Selection.objects = Array.Empty<Object>();
                window.Show();
                yield return null;
                window.CreateGUI();
                var view = window.rootVisualElement;
                Assert.That(view.panel, Is.Not.Null, "Value-change events require a live editor panel.");
                Assert.That(view.Q<Button>("bake").enabledSelf, Is.False);

                var lod0 = _root.transform.Find("Head").GetComponent<Renderer>();
                var lod1 = _root.transform.Find("Base").GetComponent<Renderer>();
                _root.AddComponent<LODGroup>().SetLODs(new[] { new LOD(0.5f, new[] { lod0 }), new LOD(0.2f, new[] { lod1 }) });
                Selection.activeGameObject = _root;
                window.CreateGUI();
                StringAssert.Contains("LOD0 · 1 renderer", view.Q<Label>("renderer-list").text);
                StringAssert.Contains("/Head", view.Q<Label>("renderer-list").text);
                StringAssert.DoesNotContain("/Base", view.Q<Label>("renderer-list").text);
                StringAssert.Contains("64 captures · 120 usable texels", view.Q<Label>("stats").text);
                view.Q<DropdownField>("density").value = "16";
                view.Q<Toggle>("hemisphere").value = true;
                StringAssert.Contains("256 captures · 56 usable texels", view.Q<Label>("stats").text);
                Assert.That(view.Q<SliderInt>("capture-view").highValue, Is.EqualTo(256));
                view.Q<Toggle>("show-views").value = false;
                Assert.That(view.Q<SliderInt>("capture-view").enabledSelf, Is.False);

                lod0.sharedMaterial.SetFloat("_Surface", 1f);
                window.CreateGUI();
                StringAssert.Contains("Head, material slot 1", view.Q<HelpBox>("source-issue").text);
                StringAssert.Contains("Opaque", view.Q<HelpBox>("source-issue").text);
                Assert.That(view.Q<Label>("estimated-memory").text, Is.EqualTo("Estimated atlas memory: 8–9 MiB"));
                Assert.That(view.Q<Button>("generate-preview").enabledSelf, Is.False);
                Assert.That(view.Q<Button>("bake").enabledSelf, Is.False);
            }
            finally
            {
                window.Close();
                Selection.objects = previousSelection;
            }
        }

        [UnityTest]
        public IEnumerator QualityPresetsUpdateCaptureAndMemoryWithoutChangingHemisphere()
        {
            var previousSelection = Selection.objects;
            var window = ScriptableObject.CreateInstance<ImpostorBakeWindow>();
            try
            {
                Selection.objects = Array.Empty<Object>();
                window.Show();
                yield return null;
                var view = window.rootVisualElement;
                Assert.That(view.Q<DropdownField>("quality-preset").value, Is.EqualTo("Medium (balanced)"));
                Assert.That(view.Q<Label>("estimated-memory").text, Is.EqualTo("Estimated atlas memory: 8–9 MiB"));
                Assert.That(view.Q<Label>("saved-png-size").style.display.value, Is.EqualTo(DisplayStyle.None));

                Selection.activeGameObject = _root;
                window.CreateGUI();
                var preset = view.Q<DropdownField>("quality-preset");
                var atlas = view.Q<DropdownField>("atlas");
                var density = view.Q<DropdownField>("density");
                var hemisphere = view.Q<Toggle>("hemisphere");
                hemisphere.value = true;

                void CheckPreset(string label, string resolution, string views, int captures, string memory)
                {
                    preset.value = label;
                    Assert.That(atlas.value, Is.EqualTo(resolution));
                    Assert.That(density.value, Is.EqualTo(views));
                    Assert.That(view.Q<SliderInt>("capture-view").highValue, Is.EqualTo(captures));
                    Assert.That(view.Q<Label>("stats").text, Does.StartWith($"{captures} captures"));
                    Assert.That(view.Q<Label>("estimated-memory").text, Is.EqualTo($"Estimated atlas memory: {memory}"));
                    Assert.That(hemisphere.value, Is.True);
                }

                CheckPreset("Low Quality", "512", "6", 36, "2.25 MiB");
                CheckPreset("Medium (balanced)", "1024", "8", 64, "9 MiB");
                CheckPreset("High Quality", "2048", "12", 144, "36 MiB");
                density.value = "8";
                Assert.That(preset.value, Is.EqualTo("Custom"));
                atlas.value = "1024";
                Assert.That(preset.value, Is.EqualTo("Medium (balanced)"));

                // Exclude the other lighting type via LOD0; the estimate must use the exact bake set.
                var lodGroup = _root.AddComponent<LODGroup>();
                foreach (string part in new[] { "Head", "Shaft" })
                {
                    lodGroup.SetLODs(new[] { new LOD(0.25f, new[] { _root.transform.Find(part).GetComponent<Renderer>() }) });
                    window.CreateGUI();
                    Assert.That(view.Q<Label>("estimated-memory").text, Is.EqualTo("Estimated atlas memory: 8 MiB"), part);
                }
            }
            finally
            {
                window.Close();
                Selection.objects = previousSelection;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PreviewKeepsFinalGeometryAndNeverWritesAssetsOrDirtiesScene(bool hemisphere)
        {
            RequireGraphics();
            var settings = new ImpostorBakeSettings(1024, 4, hemisphere);
            var (data, meshes) = ImpostorBakeOrchestrator.Prepare(_root, settings);
            Assert.That(EditorSceneManager.SaveScene(_scene, $"{_folder}/Source.unity"), Is.True);
            int scenes = EditorSceneManager.previewSceneCount;
            var before = AssetDatabase.FindAssets(string.Empty, new[] { _folder });
            var active = RenderTexture.active;
            var matrix = _root.transform.localToWorldMatrix;

            Assert.Throws<OperationCanceledException>(() => ImpostorBakeOrchestrator.Preview(data, meshes, (index, _) => index == 1));
            using (var content = ImpostorBakeOrchestrator.Preview(data, meshes))
            {
                Assert.That(content.Data, Is.SameAs(data));
                Texture albedo = content.Material.GetTexture("_ImpostorAlbedoMap");
                Assert.That(albedo.width, Is.EqualTo(512));
                Assert.That(data.AtlasResolution, Is.EqualTo(1024));
                Assert.That(albedo.filterMode, Is.EqualTo(FilterMode.Bilinear));
                Assert.That(content.Material.GetFloat("_ImpostorSize"), Is.EqualTo(data.Radius));
                Assert.That(content.Material.IsKeywordEnabled("_IMPOSTOR_USE_HEMI"), Is.EqualTo(hemisphere));
                Assert.That(content.Material.IsKeywordEnabled("_IMPOSTOR_MIXED_LIGHTING"), Is.True);
                Assert.That(content.Material.GetTexture("_ImpostorLightingMask"), Is.Not.Null);
                Assert.That(AssetDatabase.Contains(content.Material), Is.False);
                Assert.That(AssetDatabase.Contains(albedo), Is.False);
                using (var viewport = new ImpostorPreviewViewport(content))
                {
                    Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(scenes + 1));
                    AssertViewportShowsImpostor(viewport);
                    Assert.That(_scene.rootCount, Is.EqualTo(1));
                    Assert.That(_scene.isDirty, Is.False);
                }
                Assert.That(albedo == null, Is.True, "Disposing the viewport frees the transient atlas.");
            }

            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(scenes));
            Assert.That(RenderTexture.active, Is.EqualTo(active));
            Assert.That(_scene.isDirty, Is.False);
            Assert.That(_root.transform.localToWorldMatrix, Is.EqualTo(matrix));
            CollectionAssert.AreEquivalent(before, AssetDatabase.FindAssets(string.Empty, new[] { _folder }));
        }

        [Test]
        public void PreviewInputsDetectDirtyMaterialWithoutReplacingIt()
        {
            var (data, meshes) = ImpostorBakeOrchestrator.Prepare(_root, new ImpostorBakeSettings(512, 4, false));
            var inputs = new ImpostorPreviewInputs(_root, data, meshes);
            Assert.That(inputs.Matches(_root, data, meshes), Is.True);

            EditorUtility.SetDirty(meshes[0].Materials[0]);

            Assert.That(inputs.Matches(_root, data, meshes), Is.False);
        }

        [UnityTest]
        public IEnumerator GeneratedWindowPreviewStaysAvailableUntilCaptureInputsChange()
        {
            RequireGraphics();
            var previousSelection = Selection.objects;
            var window = ScriptableObject.CreateInstance<ImpostorBakeWindow>();
            int scenes = EditorSceneManager.previewSceneCount;
            try
            {
                Selection.activeGameObject = _root;
                window.Show();
                yield return null;
                var view = window.rootVisualElement;
                var previewButton = view.Q<Button>("generate-preview");
                var viewport = view.Q<IMGUIContainer>("preview-viewport");
                Assert.That(previewButton.enabledSelf, Is.True);
                using (var submit = NavigationSubmitEvent.GetPooled())
                {
                    submit.target = previewButton;
                    previewButton.SendEvent(submit);
                }
                Assert.That(viewport.style.display.value, Is.EqualTo(DisplayStyle.Flex), view.Q<HelpBox>("preview-status").text);
                yield return null;
                Assert.That(viewport.style.display.value, Is.EqualTo(DisplayStyle.Flex),
                    $"Its own temporary scene must not invalidate the preview. Status: {view.Q<HelpBox>("preview-status").text}");
                Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(scenes + 1));

                view.Q<Toggle>("show-views").value = false;
                Assert.That(viewport.style.display.value, Is.EqualTo(DisplayStyle.Flex), "Hiding the overlay does not change the capture.");

                view.Q<DropdownField>("quality-preset").value = "High Quality";
                Assert.That(viewport.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(scenes));
                StringAssert.Contains("Generate a new preview", view.Q<Label>("preview-hint").text);
            }
            finally
            {
                window.Close();
                Selection.objects = previousSelection;
            }
        }

        [UnityTest]
        public IEnumerator WindowReportsOnlySavedPngBytesAndRetainsTheLastSuccessfulResultOnCancellation()
        {
            RequireGraphics();
            var previousSelection = Selection.objects;
            var window = ScriptableObject.CreateInstance<ImpostorBakeWindow>();
            try
            {
                using (var settings = new SerializedObject(window))
                {
                    settings.FindProperty("_folder").stringValue = _folder;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                Selection.activeGameObject = _root;
                window.Show();
                yield return null;
                var view = window.rootVisualElement;
                var metric = view.Q<Label>("saved-png-size");
                var preset = view.Q<DropdownField>("quality-preset");
                preset.value = "Low Quality";
                window.RunCapture(preview: false, (_, _) => false);
                var status = view.Q<HelpBox>("bake-status");
                Assert.That(status.text, Does.StartWith("Bake complete"));
                var savedPath = view.Q<Label>("result-path").text;
                var pngPaths = Directory.GetFiles(Path.GetDirectoryName(savedPath), "*.png");
                Assert.That(pngPaths.Length, Is.EqualTo(3));
                long expectedBytes = 0;
                foreach (var png in pngPaths) expectedBytes += new FileInfo(png).Length;
                Assert.That(metric.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(metric.tooltip, Does.StartWith($"{expectedBytes} bytes "));
                string savedSize = metric.text;

                var before = AssetDatabase.GetSubFolders(_folder);
                preset.value = "Medium (balanced)";
                window.RunCapture(preview: false, (index, _) => index == 1);
                Assert.That(status.text, Does.StartWith("Bake cancelled"));
                Assert.That(view.Q<Label>("result-path").text, Is.EqualTo(savedPath));
                Assert.That(metric.text, Is.EqualTo(savedSize));
                CollectionAssert.AreEquivalent(before, AssetDatabase.GetSubFolders(_folder));

                Assert.That(AssetDatabase.DeleteAsset(pngPaths[0].Replace('\\', '/')), Is.True);
                window.CreateGUI();
                Assert.That(view.Q<Label>("result-path").text, Is.EqualTo(savedPath));
                Assert.That(view.Q<Label>("saved-png-size").text, Is.EqualTo("Saved PNG size: unavailable"));
            }
            finally
            {
                window.Close();
                Selection.objects = previousSelection;
            }
        }

        [Test]
        public void HighlightedCaptureMatchesTheCorrespondingBakedAtlasTile()
        {
            RequireGraphics();
            var settings = new ImpostorBakeSettings(512, 4, true);
            var (data, meshes) = ImpostorBakeOrchestrator.Prepare(_root, settings);
            const int index = 6;
            var before = AssetDatabase.GetSubFolders(_folder);
            var active = RenderTexture.active;
            var capture = ImpostorBakeOrchestrator.PreviewCaptureView(data, meshes, index);
            var savedAtlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(capture.width, Is.EqualTo(data.FrameResolution));
                Assert.That(AssetDatabase.Contains(capture), Is.False);
                Assert.That(RenderTexture.active, Is.EqualTo(active));
                CollectionAssert.AreEquivalent(before, AssetDatabase.GetSubFolders(_folder));

                var prefab = ImpostorBakeOrchestrator.Bake(_root, settings, _folder);
                var albedo = prefab.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_ImpostorAlbedoMap");
                Assert.That(ImageConversion.LoadImage(savedAtlas, File.ReadAllBytes(AssetDatabase.GetAssetPath(albedo))), Is.True);
                var actual = capture.GetPixels32();
                var atlasPixels = savedAtlas.GetPixels32();
                int size = data.FrameResolution;
                int startX = index % data.FramesCount * size;
                int startY = index / data.FramesCount * size;
                var expected = new Color32[actual.Length];
                for (int y = 0; y < size; y++)
                    Array.Copy(atlasPixels, (startY + y) * savedAtlas.width + startX, expected, y * size, size);

                Assert.That(Array.Exists(actual, pixel => pixel.a > 0), Is.True);
                Assert.That(actual, Is.EqualTo(expected));
            }
            finally
            {
                Object.DestroyImmediate(capture);
                Object.DestroyImmediate(savedAtlas);
            }
        }

        [UnityTest]
        public IEnumerator HighlightedCaptureFollowsSliderWithSceneGizmosHidden()
        {
            RequireGraphics();
            var previousSelection = Selection.objects;
            var window = ScriptableObject.CreateInstance<ImpostorBakeWindow>();
            try
            {
                Selection.activeGameObject = _root;
                window.Show();
                yield return null;
                var ui = window.rootVisualElement;
                var foldout = ui.Q<Foldout>("highlighted-view-preview");
                var slider = ui.Q<SliderInt>("capture-view");
                var image = ui.Q<Image>("highlighted-view-image");
                var caption = ui.Q<Label>("highlighted-view-caption");
                var issue = ui.Q<HelpBox>("highlighted-view-issue");
                Assert.That(foldout.value, Is.False);
                Assert.That(image.image, Is.Null);

                ui.Q<Toggle>("show-views").value = false;
                foldout.value = true;
                Assert.That(slider.enabledSelf, Is.True);
                slider.value = 2;
                slider.value = 7;
                for (int attempt = 0; attempt < 10 && image.image == null; attempt++) yield return null;
                var first = image.image;
                Assert.That(first, Is.Not.Null, $"Expanded: {foldout.value}; slider: {slider.value}; {caption.text} {issue.text}");
                Assert.That(caption.text, Does.StartWith("View 7 of 64"));

                slider.value = 8;
                for (int attempt = 0; attempt < 10 && image.image == first; attempt++) yield return null;
                Assert.That(first == null, Is.True, "Replacing an image must release its texture.");
                Assert.That(image.image, Is.Not.Null, issue.text);
                Assert.That(caption.text, Does.StartWith("View 8 of 64"));
                var last = image.image;
                foldout.value = false;
                Assert.That(last == null, Is.True, "Closing the preview must release its texture.");
                Assert.That(image.image, Is.Null);
            }
            finally
            {
                window.Close();
                Selection.objects = previousSelection;
            }
        }

        [Test]
        public void BakeFromAPlainGameObjectValidatesDestinationAndPersistsAnIndependentPrefab()
        {
            RequireGraphics();
            var settings = new ImpostorBakeSettings(512, 4, false);
            Assert.That(EditorSceneManager.SaveScene(_scene, $"{_folder}/Source.unity"), Is.True);
            var before = AssetDatabase.GetSubFolders(_folder);
            Assert.That(_root.GetComponent<Impostor>(), Is.Null);
            Assert.Throws<ArgumentException>(() => ImpostorBakeOrchestrator.Bake(_root, settings, "Packages"));
            Assert.Throws<OperationCanceledException>(() => ImpostorBakeOrchestrator.Bake(_root, settings, _folder,
                (index, _) => index == 1));
            CollectionAssert.AreEquivalent(before, AssetDatabase.GetSubFolders(_folder));

            var prefab = ImpostorBakeOrchestrator.Bake(_root, settings, _folder);
            Assert.That(_root.GetComponent<Impostor>(), Is.Null);
            Assert.That(_scene.isDirty, Is.False, "Baking must not dirty the source scene.");
            string path = AssetDatabase.GetAssetPath(prefab);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(prefab.GetComponent<Impostor>(), Is.Null);
            Assert.That(AssetDatabase.Contains(prefab.GetComponent<MeshFilter>().sharedMesh), Is.True);
            Material material = prefab.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.That(material.GetTexture("_ImpostorAlbedoMap").width, Is.EqualTo(512));
            Assert.That(AssetDatabase.Contains(material.GetTexture("_ImpostorLightingMask")), Is.True);
        }

        private static void RequireGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Run with a graphics device to test the capture and preview.");
        }

        private static void AssertViewportShowsImpostor(ImpostorPreviewViewport viewport)
        {
            var frame = viewport.RenderFrame(new Rect(0f, 0f, 160f, 140f));
            var readable = ImpostorAssetCreator.ReadAtlas(frame, linear: true);
            try
            {
                var colors = readable.GetPixels32();
                var background = colors[0];
                int visiblePixels = 0;
                foreach (var color in colors)
                    if (Math.Abs(color.r - background.r) + Math.Abs(color.g - background.g) +
                        Math.Abs(color.b - background.b) > 30) visiblePixels++;
                Assert.That(visiblePixels, Is.GreaterThan(40), "The preview must render more than its clear color.");
            }
            finally
            {
                Object.DestroyImmediate(readable);
            }
        }
    }
}
