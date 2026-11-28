using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ImpostorPlugin.Tests
{
    internal sealed class ImpostorBakeTests
    {
        private string _folder;
        private GameObject _parent;
        private Impostor _source;

        [SetUp]
        public void SetUp()
        {
            _folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets",
                Path.GetFileName(AssetDatabase.GenerateUniqueAssetPath("Assets/__ImpostorTests"))));
            _parent = new GameObject("Transformed parent");
            _parent.transform.SetPositionAndRotation(new Vector3(11f, -4f, 7f), Quaternion.Euler(13f, 40f, 6f));
            _parent.transform.localScale = new Vector3(2f, 0.75f, 1.5f);
            _source = VerificationProp.Create(_folder, "Offset pivot lamp");
            _source.transform.SetParent(_parent.transform, false);
        }

        [TearDown]
        public void TearDown()
        {
            if (_parent != null) Object.DestroyImmediate(_parent);
            if (!string.IsNullOrEmpty(_folder)) AssetDatabase.DeleteAsset(_folder);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EveryCaptureFrustumContainsAllCornersInRootSpace(bool hemisphere)
        {
            VerificationProp.SetHemisphere(_source, hemisphere);
            var (data, meshes) = ImpostorBakeOrchestrator.Prepare(_source);
            Assert.That(data.Snapshots.Length, Is.EqualTo(64));
            Assert.That(data.Center.y, Is.GreaterThan(2f));
            foreach (var snapshot in data.Snapshots)
            {
                Assert.That(Vector3.Distance(snapshot.position, data.Center), Is.EqualTo(data.Radius).Within(0.0001));
                Assert.That(Vector3.Dot((data.Center - snapshot.position).normalized, snapshot.direction), Is.GreaterThan(0.9999));
                if (hemisphere) Assert.That(snapshot.position.y, Is.GreaterThanOrEqualTo(data.Center.y - 0.0001f));

                var view = ImpostorAtlasRenderer.CaptureView(snapshot);
                foreach (var draw in meshes)
                {
                    var b = draw.Mesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = b.center + Vector3.Scale(b.extents, new Vector3(
                            (i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var point = (view * draw.LocalToBake).MultiplyPoint3x4(corner);
                        float safeLimit = data.Radius * (1f - 2f * ImpostorData.ImageMargin / data.FrameResolution) + 0.0001f;
                        Assert.That(Mathf.Abs(point.x), Is.LessThanOrEqualTo(safeLimit));
                        Assert.That(Mathf.Abs(point.y), Is.LessThanOrEqualTo(safeLimit));
                        Assert.That(point.z, Is.InRange(-2f * data.Radius, 0f));
                    }
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LateralAtlasHasBothEndsAndThePrefabKeepsIndependentReferences(bool hemisphere)
        {
            RequireGraphics();
            VerificationProp.SetHemisphere(_source, hemisphere);
            Matrix4x4 before = _source.transform.localToWorldMatrix;
            var first = ImpostorBakeOrchestrator.Bake(_source, _folder);
            string path = AssetDatabase.GetAssetPath(first);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            first = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(first.GetComponent<Impostor>(), Is.Null);
            Assert.That(AssetDatabase.Contains(first.GetComponent<MeshFilter>().sharedMesh), Is.True);

            Material material = first.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.That(material.IsKeywordEnabled("_IMPOSTOR_USE_HEMI"), Is.EqualTo(hemisphere));
            var albedo = (Texture2D)material.GetTexture("_ImpostorAlbedoMap");
            var normal = (Texture2D)material.GetTexture("_ImpostorNormalMap");
            Assert.That(albedo.mipmapCount, Is.EqualTo(1));
            Assert.That(normal.mipmapCount, Is.EqualTo(1));
            var textureImporter = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(normal));
            Assert.That(textureImporter.sRGBTexture, Is.False);
            Assert.That(CountHeadPixels(albedo, _source, true), Is.GreaterThan(0));

            VerificationProp.SetHemisphere(_source, !hemisphere);
            var second = ImpostorBakeOrchestrator.Bake(_source, _folder);
            Assert.That(AssetDatabase.GetAssetPath(second), Is.Not.EqualTo(path));
            Assert.That(first.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(material));
            Assert.That(material.IsKeywordEnabled("_IMPOSTOR_USE_HEMI"), Is.EqualTo(hemisphere));
            Assert.That(_source.transform.localToWorldMatrix, Is.EqualTo(before));
        }

        [Test]
        public void AlphaClippingChangesCoverageInTheCapture()
        {
            RequireGraphics();
            var head = _source.transform.Find("Head").GetComponent<Renderer>().sharedMaterial;
            var clip = VerificationProp.CreateCutoutTexture(_folder);
            head.SetFloat("_AlphaClip", 1);
            head.SetFloat("_Cutoff", 0.5f);
            head.SetTexture("_BaseMap", clip);
            head.EnableKeyword("_ALPHATEST_ON");
            var clipped = ImpostorBakeOrchestrator.Bake(_source, _folder);
            var clippedMap = (Texture2D)clipped.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_ImpostorAlbedoMap");
            int clippedPixels = CountHeadPixels(clippedMap, _source, false);
            head.DisableKeyword("_ALPHATEST_ON");
            var opaque = ImpostorBakeOrchestrator.Bake(_source, _folder);
            var opaqueMap = (Texture2D)opaque.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_ImpostorAlbedoMap");
            Assert.That(clippedPixels, Is.GreaterThan(0));
            Assert.That(clippedPixels, Is.LessThan(CountHeadPixels(opaqueMap, _source, false)));
        }

        [Test]
        public void InvalidOrCancelledBakeDoesNotCreateAnOutputFolder()
        {
            var sourceRenderer = _source.transform.Find("Head").GetComponent<Renderer>();
            var material = sourceRenderer.sharedMaterial;
            string[] before = AssetDatabase.GetSubFolders(_folder);
            Assert.Throws<ArgumentException>(() => ImpostorBakeOrchestrator.Bake(_source, "Packages"));
            sourceRenderer.sharedMaterial = null;
            var error = Assert.Throws<ArgumentException>(() => ImpostorBakeOrchestrator.Prepare(_source));
            StringAssert.Contains("Head", error.Message);
            sourceRenderer.sharedMaterial = material;

            RequireGraphics();
            Assert.Throws<OperationCanceledException>(() => ImpostorBakeOrchestrator.Bake(_source, _folder,
                (frame, total) => frame == 1));
            CollectionAssert.AreEquivalent(before, AssetDatabase.GetSubFolders(_folder));
        }

        private static void RequireGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("A real graphics device is required; don't run the bake tests with -nographics.");
        }

        private static int CountHeadPixels(Texture2D atlas, Impostor source, bool checkFraming)
        {
            var (data, _) = ImpostorBakeOrchestrator.Prepare(source);
            int size = data.FrameResolution;
            var readable = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(readable, File.ReadAllBytes(AssetDatabase.GetAssetPath(atlas))), Is.True);
                var pixels = readable.GetPixels32();
                int views = 0, totalHead = 0, totalBase = 0;
                foreach (int i in Enumerable.Range(0, data.Snapshots.Length))
                {
                    if (Mathf.Abs(data.Snapshots[i].direction.y) > 0.25f) continue;
                    views++;
                    int startX = i % data.FramesCount * size;
                    int startY = i / data.FramesCount * size;
                    for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        var color = pixels[(startY + y) * atlas.width + startX + x];
                        if (color.a < 128) continue;
                        if (checkFraming)
                        {
                            Assert.That(x, Is.InRange(1, size - 2));
                            Assert.That(y, Is.InRange(1, size - 2));
                        }
                        if (color.r > 100 && color.b > 100 && color.g < 45) totalHead++;
                        if (color.g > 100 && color.b > 100 && color.r < 45) totalBase++;
                    }
                }
                Assert.That(views, Is.GreaterThan(0));
                if (checkFraming) Assert.That(totalBase, Is.GreaterThan(0));
                return totalHead;
            }
            finally
            {
                Object.DestroyImmediate(readable);
            }
        }
    }
}
