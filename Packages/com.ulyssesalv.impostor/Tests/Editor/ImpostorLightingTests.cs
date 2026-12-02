using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ImpostorPlugin.Tests
{
    internal sealed class ImpostorLightingTests
    {
        private const string MaskProperty = "_ImpostorLightingMask";
        private const string UnlitKeyword = "_IMPOSTOR_UNLIT";
        private const string MixedKeyword = "_IMPOSTOR_MIXED_LIGHTING";
        private const string SpecularKeyword = "_SPECULAR_SETUP";
        private string _folder;
        private Scene _scene;

        [SetUp]
        public void SetUp()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("The lighting bake tests require a graphics device.");

            string name = Path.GetFileName(AssetDatabase.GenerateUniqueAssetPath("Assets/__ImpostorLightingTests"));
            _folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", name));
            _scene = EditorSceneManager.NewPreviewScene();
        }

        [TearDown]
        public void TearDown()
        {
            if (_scene.IsValid()) EditorSceneManager.ClosePreviewScene(_scene);
            if (!string.IsNullOrEmpty(_folder)) AssetDatabase.DeleteAsset(_folder);
        }

        [TestCase(ImpostorBakeOrchestrator.SourceShader, false)]
        [TestCase(ImpostorBakeOrchestrator.SourceShader, true)]
        [TestCase(ImpostorBakeOrchestrator.SimpleLitShader, false)]
        [TestCase(ImpostorBakeOrchestrator.SimpleLitShader, true)]
        [TestCase(ImpostorBakeOrchestrator.UnlitShader, false)]
        [TestCase(ImpostorBakeOrchestrator.UnlitShader, true)]
        public void SingleFamilyCapturesCoverageAndUsesTheCorrectLighting(string sourceShader, bool alphaClip)
        {
            var material = Material(sourceShader, Color.green, alphaClip);
            var source = CreateSource(new[] { material }, new[] { new Vector3(0, 0, 0) });
            var prefab = ImpostorBakeOrchestrator.Bake(source, _folder);
            var renderer = prefab.GetComponent<MeshRenderer>();
            var baked = renderer.sharedMaterial;
            bool unlit = sourceShader == ImpostorBakeOrchestrator.UnlitShader;
            Assert.That(baked.IsKeywordEnabled(UnlitKeyword), Is.EqualTo(unlit));
            Assert.That(baked.IsKeywordEnabled(MixedKeyword), Is.False);
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(unlit ? ShadowCastingMode.Off : ShadowCastingMode.On));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(AssetDatabase.GetAssetPath(prefab)), "*.png").Length,
                Is.EqualTo(2));

            var (data, _) = ImpostorBakeOrchestrator.Prepare(source);
            int frame = FindView(data, Vector3.forward);
            using var albedo = new ReadableAtlas(baked.GetTexture("_ImpostorAlbedoMap"));
            Color32 center = albedo.Sample(data, frame, Vector3.zero);
            Color32 edge = albedo.Sample(data, frame, new Vector3(-0.75f, 0, 0));
            Assert.That(center.a, Is.GreaterThan(240));
            Assert.That(center.g, Is.GreaterThan(230));
            Assert.That(edge.a, alphaClip ? Is.LessThan(15) : Is.GreaterThan(240));

            source.gameObject.SetActive(false);
            PrefabUtility.InstantiatePrefab(prefab, _scene);
            var (camera, sun) = CameraAndSun();
            Color32 dark = Render(camera, sun, 0)[64 * 128 + 64];
            Color32 bright = Render(camera, sun, 1.3f)[64 * 128 + 64];
            if (unlit)
            {
                Assert.That(Mathf.Abs(bright.g - dark.g), Is.LessThanOrEqualTo(2));
                Assert.That(dark.g, Is.GreaterThan(220));
            }
            else
            {
                Assert.That(bright.g - dark.g, Is.GreaterThan(15));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MixedSubmeshesShareDepthAndPersistTheWinningClass(bool coplanar)
        {
            const float litDepth = 0;
            float unlitDepth = coplanar ? 0 : 0.25f;
            var source = CreateSource(
                new[] { Material(ImpostorBakeOrchestrator.UnlitShader, Color.magenta, true),
                        Material(ImpostorBakeOrchestrator.SourceShader, Color.green, false) },
                new[] { new Vector3(0, 0, unlitDepth), new Vector3(0, 0, litDepth) });
            var prefab = ImpostorBakeOrchestrator.Bake(source, _folder);
            string path = AssetDatabase.GetAssetPath(prefab);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var material = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<MeshRenderer>().sharedMaterial;

            Assert.That(material.IsKeywordEnabled(MixedKeyword), Is.True);
            Assert.That(material.IsKeywordEnabled(UnlitKeyword), Is.False);
            var maskTexture = material.GetTexture(MaskProperty);
            string maskPath = AssetDatabase.GetAssetPath(maskTexture);
            Assert.That(maskPath, Does.EndWith("LightingMask.png"));
            var importer = (TextureImporter)AssetImporter.GetAtPath(maskPath);
            Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.SingleChannel));
            Assert.That(importer.sRGBTexture, Is.False);
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(path), "*.png").Length, Is.EqualTo(3));

            var (data, _) = ImpostorBakeOrchestrator.Prepare(source);
            int frontView = FindView(data, Vector3.forward);
            int rearView = FindView(data, Vector3.back);
            var center = new Vector3(0, 0, unlitDepth);
            var hole = new Vector3(-0.75f, 0, 0);
            using var albedo = new ReadableAtlas(material.GetTexture("_ImpostorAlbedoMap"));
            using var mask = new ReadableAtlas(maskTexture);

            Assert.That(mask.Sample(data, frontView, center).r, Is.GreaterThan(240));
            Assert.That(albedo.Sample(data, frontView, center).r, Is.GreaterThan(230));
            Assert.That(mask.Sample(data, frontView, hole).r, Is.LessThan(15));
            Assert.That(albedo.Sample(data, frontView, hole).g, Is.GreaterThan(230));
            Assert.That(albedo.Sample(data, frontView, hole).a, Is.GreaterThan(240));
            Assert.That(mask.Sample(data, rearView, Vector3.zero).r, coplanar ? Is.GreaterThan(240) : Is.LessThan(15));
            Assert.That(albedo.Sample(data, rearView, Vector3.zero).g, coplanar ? Is.LessThan(25) : Is.GreaterThan(230));
        }

        [Test]
        public void MixedRuntimeLightsOnlyTheLitRegion()
        {
            var lit = Material(ImpostorBakeOrchestrator.SourceShader, Color.green, false);
            var unlit = Material(ImpostorBakeOrchestrator.UnlitShader, Color.magenta, false);
            var source = CreateSource(new[] { lit, unlit },
                new[] { new Vector3(-1.25f, 0, 0), new Vector3(1.25f, 0, 0) });
            var prefab = ImpostorBakeOrchestrator.Bake(source, _folder);
            source.gameObject.SetActive(false);
            PrefabUtility.InstantiatePrefab(prefab, _scene);
            var (camera, sun) = CameraAndSun();

            var dark = Render(camera, sun, 0);
            var bright = Render(camera, sun, 1.3f);
            int litIndex = PixelAt(camera, new Vector3(-1.25f, 0, 0));
            int unlitIndex = PixelAt(camera, new Vector3(1.25f, 0, 0));
            Assert.That(bright[litIndex].g - dark[litIndex].g, Is.GreaterThan(15));
            Assert.That(dark[unlitIndex].r, Is.GreaterThan(220));
            Assert.That(Mathf.Abs(bright[unlitIndex].r - dark[unlitIndex].r), Is.LessThanOrEqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SpecularWorkflowChangesTheLitResponseOnlyWhenEnabled(bool mixed)
        {
            // Keep both responses below the sRGB render target's clipping point.
            var lit = Material(ImpostorBakeOrchestrator.SourceShader, new Color(0.15f, 0.4f, 0.15f), false);
            var source = mixed
                ? CreateSource(new[] { lit, Material(ImpostorBakeOrchestrator.UnlitShader, Color.magenta, false) },
                    new[] { new Vector3(-1.25f, 0, 0), new Vector3(1.25f, 0, 0) })
                : CreateSource(new[] { lit }, new[] { Vector3.zero });
            var prefab = ImpostorBakeOrchestrator.Bake(source, _folder);
            source.gameObject.SetActive(false);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
            var material = instance.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.That(material.HasProperty("_SpecColor"), Is.True);
            Assert.That(material.GetFloat("_SpecularWorkflow"), Is.Zero);
            Assert.That(material.IsKeywordEnabled(SpecularKeyword), Is.False);

            var (camera, sun) = CameraAndSun();
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.7f, 0f, -1f));
            int litIndex = PixelAt(camera, mixed ? new Vector3(-1.25f, 0, 0) : Vector3.zero);
            material.SetFloat("_Smoothness", 0f);
            Color32[] metallic = Render(camera, sun, 0.7f);

            material.SetColor("_SpecColor", new Color(0.5f, 0.5f, 0.5f, 1f));
            Color32[] metallicWithSpecColor = Render(camera, sun, 0.7f);
            Assert.That(metallicWithSpecColor[litIndex], Is.EqualTo(metallic[litIndex]));

            material.SetFloat("_SpecularWorkflow", 1f);
            MaterialEditor.ApplyMaterialPropertyDrawers(material);
            Assert.That(material.IsKeywordEnabled(SpecularKeyword), Is.True);
            Color32[] specular = Render(camera, sun, 0.7f);
            Assert.That(Mathf.Abs(metallic[litIndex].g - specular[litIndex].g), Is.GreaterThanOrEqualTo(5));
            if (mixed)
            {
                int unlitIndex = PixelAt(camera, new Vector3(1.25f, 0, 0));
                Assert.That(specular[unlitIndex], Is.EqualTo(metallic[unlitIndex]));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MixedShadowCasterDoesNotProjectTheUnlitRegion(bool disableParallax)
        {
            var lit = Material(ImpostorBakeOrchestrator.SourceShader, Color.green, false);
            var unlit = Material(ImpostorBakeOrchestrator.UnlitShader, Color.magenta, false);
            var source = CreateSource(new[] { lit, unlit },
                new[] { new Vector3(-1.25f, 0, 0), new Vector3(1.25f, 0, 0) });
            var authoring = new SerializedObject(source);
            authoring.FindProperty("_disableParallax").boolValue = disableParallax;
            authoring.ApplyModifiedPropertiesWithoutUndo();
            var prefab = ImpostorBakeOrchestrator.Bake(source, _folder);
            source.gameObject.SetActive(false);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
            var renderer = instance.GetComponent<MeshRenderer>();
            var material = renderer.sharedMaterial;
            Assert.That(material.IsKeywordEnabled("_IMPOSTOR_NO_PARALLAX"), Is.EqualTo(disableParallax));
            Assert.That(material.GetFloat("_ImpostorNoParallax"), Is.EqualTo(disableParallax ? 1f : 0f));
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            SceneManager.MoveGameObjectToScene(floor, _scene);
            floor.transform.position = new Vector3(0f, -1.25f, 0f);
            floor.GetComponent<MeshRenderer>().sharedMaterial =
                Material(ImpostorBakeOrchestrator.SourceShader, Color.white, false);
            floor.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

            var (camera, sun) = CameraAndSun();
            Vector3 eye = new Vector3(0, 5, -6);
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(Vector3.down * 0.5f - eye));
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(0f, -1f, -0.7f));
            sun.shadows = LightShadows.Hard;
            sun.shadowBias = 0.05f;
            sun.shadowNormalBias = 0.05f;

            var shadow = Render(camera, sun, 1.3f);
            if (disableParallax)
            {
                material.SetFloat("_Parallax", 0f);
                ImpostorAssetCreator.SetParallaxMode(material, false);
                Assert.That(material.IsKeywordEnabled("_IMPOSTOR_NO_PARALLAX"), Is.False);
                Assert.That(material.GetFloat("_ImpostorNoParallax"), Is.Zero);
                var reference = Render(camera, sun, 1.3f);
                int maxDifference = 0;
                for (int i = 0; i < reference.Length; i++)
                {
                    maxDifference = Mathf.Max(maxDifference, Mathf.Abs(reference[i].r - shadow[i].r));
                    maxDifference = Mathf.Max(maxDifference, Mathf.Abs(reference[i].g - shadow[i].g));
                    maxDifference = Mathf.Max(maxDifference, Mathf.Abs(reference[i].b - shadow[i].b));
                }
                Assert.That(maxDifference, Is.LessThanOrEqualTo(2),
                    "The optimized Mixed path should match zero parallax, including the shadow receiver.");
                ImpostorAssetCreator.SetParallaxMode(material, true);
            }
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var noShadow = Render(camera, sun, 1.3f);
            int litChanges = 0;
            int unlitChanges = 0;
            // Stay on the receiver behind the panels, not on the panels themselves.
            for (int i = 0; i < 6; i++)
            {
                float z = -0.52f - 0.12f * i;
                int litProbe = PixelAt(camera, new Vector3(-1.25f, -1.249f, z));
                int unlitProbe = PixelAt(camera, new Vector3(1.25f, -1.249f, z));
                if (noShadow[litProbe].r - shadow[litProbe].r > 8) litChanges++;
                if (Mathf.Abs(noShadow[unlitProbe].r - shadow[unlitProbe].r) > 8) unlitChanges++;
            }

            Assert.That(litChanges, Is.GreaterThan(0), "The lit submesh should cast a shadow on the receiver.");
            Assert.That(unlitChanges, Is.Zero, "The unlit submesh should not cast a shadow on the receiver.");
        }

        [TestCase("_Surface", 1f, "Opaque")]
        [TestCase("_ZWrite", 0f, "depth writing")]
        public void UnsupportedSurfaceIdentifiesTheSlot(string property, float value, string reason)
        {
            var first = Material(ImpostorBakeOrchestrator.SourceShader, Color.white, false);
            var second = Material(ImpostorBakeOrchestrator.UnlitShader, Color.white, false);
            second.SetFloat(property, value);
            var source = CreateSource(new[] { first, second }, new[] { Vector3.zero, Vector3.right });
            var error = Assert.Throws<ArgumentException>(() => ImpostorBakeOrchestrator.Prepare(source));
            StringAssert.Contains("Lighting test mesh, material slot 2", error.Message);
            StringAssert.Contains(reason, error.Message);
        }

        private Material Material(string shader, Color color, bool alphaClip)
        {
            var material = new Material(Shader.Find(shader));
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Cull", (float)CullMode.Off);
            if (alphaClip)
            {
                material.SetFloat("_AlphaClip", 1);
                material.SetFloat("_Cutoff", 0.5f);
                material.SetTexture("_BaseMap", VerificationProp.CreateCutoutTexture(_folder));
                material.EnableKeyword("_ALPHATEST_ON");
            }

            AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath($"{_folder}/Source.mat"));
            return material;
        }

        private Impostor CreateSource(Material[] materials, Vector3[] centers)
        {
            var root = new GameObject("Lighting test mesh", typeof(MeshFilter), typeof(MeshRenderer));
            SceneManager.MoveGameObjectToScene(root, _scene);
            var mesh = new Mesh { name = "Slotted quads", subMeshCount = centers.Length };
            var vertices = new Vector3[centers.Length * 4];
            var uv = new Vector2[vertices.Length];
            var normals = new Vector3[vertices.Length];
            for (int i = 0; i < centers.Length; i++)
            {
                int p = i * 4;
                vertices[p] = centers[i] + new Vector3(-1, -1, 0);
                vertices[p + 1] = centers[i] + new Vector3(1, -1, 0);
                vertices[p + 2] = centers[i] + new Vector3(1, 1, 0);
                vertices[p + 3] = centers[i] + new Vector3(-1, 1, 0);
                uv[p] = Vector2.zero;
                uv[p + 1] = Vector2.right;
                uv[p + 2] = Vector2.one;
                uv[p + 3] = Vector2.up;
                for (int v = p; v < p + 4; v++) normals[v] = Vector3.forward;
            }

            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.normals = normals;
            for (int i = 0; i < centers.Length; i++)
            {
                int p = i * 4;
                mesh.SetTriangles(new[] { p, p + 1, p + 2, p, p + 2, p + 3 }, i);
            }

            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{_folder}/SourceMesh.asset"));
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            root.GetComponent<MeshRenderer>().sharedMaterials = materials;
            return root.AddComponent<Impostor>();
        }

        private (Camera camera, Light sun) CameraAndSun()
        {
            var camera = new GameObject("Lighting test camera").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(camera.gameObject, _scene);
            camera.scene = _scene;
            camera.transform.SetPositionAndRotation(new Vector3(0, 0, 6), Quaternion.LookRotation(Vector3.back));
            camera.orthographic = true;
            camera.orthographicSize = 3;
            camera.aspect = 1;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;

            var sun = new GameObject("Lighting test sun").AddComponent<Light>();
            SceneManager.MoveGameObjectToScene(sun.gameObject, _scene);
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.LookRotation(Vector3.back);
            return (camera, sun);
        }

        private static int PixelAt(Camera camera, Vector3 point)
        {
            Vector3 uv = camera.WorldToViewportPoint(point);
            return Mathf.FloorToInt(uv.y * 128) * 128 + Mathf.FloorToInt(uv.x * 128);
        }

        private static Color32[] Render(Camera camera, Light sun, float intensity)
        {
            sun.intensity = intensity;
            var oldTarget = RenderTexture.active;
            var target = RenderTexture.GetTemporary(128, 128, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var pixels = new Texture2D(128, 128, TextureFormat.RGBA32, false);
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 128, 128), 0, 0, false);
                return pixels.GetPixels32();
            }
            finally
            {
                RenderTexture.active = oldTarget;
                Object.DestroyImmediate(pixels);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static int FindView(ImpostorData data, Vector3 towardCamera)
        {
            int best = 0;
            for (int i = 1; i < data.Snapshots.Length; i++)
                if (Vector3.Dot(-data.Snapshots[i].direction, towardCamera) >
                    Vector3.Dot(-data.Snapshots[best].direction, towardCamera))
                    best = i;
            return best;
        }

        private sealed class ReadableAtlas : IDisposable
        {
            private readonly Texture2D _image = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            private readonly Color32[] _pixels;

            internal ReadableAtlas(Texture texture)
            {
                try
                {
                    Assert.That(ImageConversion.LoadImage(_image, File.ReadAllBytes(AssetDatabase.GetAssetPath(texture))), Is.True);
                    _pixels = _image.GetPixels32();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal Color32 Sample(ImpostorData data, int frame, Vector3 position)
            {
                Vector3 view = ImpostorAtlasRenderer.CaptureView(data.Snapshots[frame]).MultiplyPoint3x4(position);
                int size = data.FrameResolution;
                int x = frame % data.FramesCount * size + Mathf.FloorToInt((view.x / (2 * data.Radius) + 0.5f) * size);
                int y = frame / data.FramesCount * size + Mathf.FloorToInt((view.y / (2 * data.Radius) + 0.5f) * size);
                return _pixels[y * _image.width + x];
            }

            public void Dispose() => Object.DestroyImmediate(_image);
        }
    }
}
