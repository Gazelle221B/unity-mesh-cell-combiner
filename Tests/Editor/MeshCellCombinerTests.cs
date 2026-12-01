using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Gazelle221B.MeshCellCombiner.Editor.Tests
{
    public sealed class MeshCellCombinerTests
    {
        const string TempRoot = "Assets/__MeshCellCombinerTestTemp";
        const float BoundsTolerance = 1e-3f;

        Scene m_SourceScene;
        Transform m_SourceRoot;
        Transform m_OutputParent;
        Material m_A;
        Material m_B;
        Material m_C;
        Mesh m_CustomMesh;
        string m_OutputFolder;
        string m_OutputPath;
        bool m_OwnsTempRoot;

        [SetUp]
        public void SetUp()
        {
            m_OwnsTempRoot = !AssetDatabase.IsValidFolder(TempRoot);
            m_OutputFolder = $"{TempRoot}/{Guid.NewGuid():N}";
            m_OutputPath = $"{m_OutputFolder}/Furniture.asset";
            // An unsaved Test Runner scene prevents creating another scene additively.
            // Put the source furniture and output under separate roots in one new scene.
            m_SourceScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SceneManager.SetActiveScene(m_SourceScene);
            m_SourceRoot = new GameObject("Furniture").transform;
            m_OutputParent = new GameObject("Combined").transform;
            m_OutputParent.position = new Vector3(2f, 1f, -3f);

            var shader = Shader.Find("Hidden/InternalErrorShader");
            m_A = new Material(shader) { name = "A" };
            m_B = new Material(shader) { name = "B" };
            m_C = new Material(shader) { name = "C" };
        }

        [TearDown]
        public void TearDown()
        {
            BakeMoveFailure.Destination = null;
            if (m_SourceRoot != null)
                Object.DestroyImmediate(m_SourceRoot.gameObject);
            if (m_OutputParent != null)
                Object.DestroyImmediate(m_OutputParent.gameObject);
            Object.DestroyImmediate(m_CustomMesh);
            Object.DestroyImmediate(m_A);
            Object.DestroyImmediate(m_B);
            Object.DestroyImmediate(m_C);
            var folder = m_OwnsTempRoot ? TempRoot : m_OutputFolder;
            if (AssetDatabase.IsValidFolder(folder))
                AssetDatabase.DeleteAsset(folder);
        }

        [Test]
        public void Bake_CreatesFourChildrenWithTheOriginalWorldBoundsAndRendererSettings()
        {
            var sources = new[]
            {
                Cube(m_A, new Vector3(1f, 1f, 1f)),
                Cube(m_A, new Vector3(4f, 2f, 2f)),
                Cube(m_B, new Vector3(3f, 2f, 1f)),
                Cube(m_A, new Vector3(8f, 0f, 1f)),
                Cube(m_B, new Vector3(9f, 3f, 2f)),
                Cube(m_B, new Vector3(10f, 0f, 3f))
            };
            var expectedBounds = UnionBounds(sources);
            var result = Bake("Furniture", "Furniture/Cube");
            var outputs = m_OutputParent.GetComponentsInChildren<MeshRenderer>();

            Assert.That(result.SourceRenderers, Is.EqualTo(sources.Length));
            Assert.That(result.CombinedRenderers, Is.EqualTo(4));
            Assert.That(m_OutputParent.childCount, Is.EqualTo(4));
            Assert.That(result.TotalVertices, Is.EqualTo(outputs.Sum(renderer =>
                renderer.GetComponent<MeshFilter>().sharedMesh.vertexCount)));
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(m_SourceScene));
            Assert.That(m_SourceRoot.GetComponentsInChildren<MeshRenderer>(), Is.EqualTo(sources));
            AssertBounds(UnionBounds(outputs), expectedBounds);

            foreach (var output in outputs)
            {
                var cellX = output.transform.position.x;
                var originals = sources.Where(source => source.sharedMaterial == output.sharedMaterial &&
                    Mathf.FloorToInt(source.bounds.center.x / 6f) * 6f == cellX).ToArray();
                Assert.That(originals, Is.Not.Empty);
                AssertBounds(output.bounds, UnionBounds(originals));
                Assert.That(output.gameObject.scene, Is.EqualTo(m_SourceScene));
                Assert.That(output.transform.position, Is.EqualTo(new Vector3(cellX, 0f, 0f)));
                Assert.That(output.name, Is.EqualTo($"{output.sharedMaterial.name} ({(int)(cellX / 6f)},0)"));
                Assert.That(output.gameObject.layer, Is.EqualTo(5));
                Assert.That(output.shadowCastingMode, Is.EqualTo(ShadowCastingMode.TwoSided));
                Assert.That(output.receiveShadows, Is.False);
                Assert.That(output.lightProbeUsage, Is.EqualTo(LightProbeUsage.BlendProbes));
                Assert.That(output.reflectionProbeUsage, Is.EqualTo(ReflectionProbeUsage.BlendProbes));
            }

            Assert.That(AssetDatabase.LoadMainAssetAtPath(m_OutputPath), Is.TypeOf<Mesh>());
            Assert.That(AssetDatabase.LoadAllAssetsAtPath(m_OutputPath).OfType<Mesh>().Count(), Is.EqualTo(4));
        }

        [Test]
        public void Bake_SkipsAndCountsUnsupportedRenderers()
        {
            var included = Cube(m_A, Vector3.one);
            Cube(m_A, Vector3.one).gameObject.SetActive(false);
            Cube(m_A, Vector3.one).enabled = false;
            var lightmapped = Cube(m_A, Vector3.one);
            lightmapped.lightmapIndex = 0;
            Assert.That(lightmapped.lightmapIndex, Is.Zero);
            Cube(m_A, Vector3.one).GetComponent<MeshFilter>().sharedMesh = null;
            var skinned = new GameObject("Skinned", typeof(SkinnedMeshRenderer));
            skinned.transform.SetParent(m_SourceRoot, false);

            var result = BakeRoots(SourceHandling.Keep, allowUnsupportedRenderers: true);

            Assert.That(result.SourceRenderers, Is.EqualTo(1));
            Assert.That(result.SkippedInactive, Is.EqualTo(1));
            Assert.That(result.SkippedDisabled, Is.EqualTo(1));
            Assert.That(result.SkippedLightmapped, Is.EqualTo(1));
            Assert.That(result.SkippedMissingMesh, Is.EqualTo(1));
            Assert.That(result.SkippedSkinned, Is.EqualTo(1));
            Assert.That(result.CombinedRenderers, Is.EqualTo(1));
            Assert.That(result.Messages, Has.Some.Contains("Furniture/Skinned"));
            var baked = m_OutputParent.GetChild(0).GetComponent<MeshFilter>().sharedMesh;
            Assert.That(baked.vertexCount, Is.EqualTo(included.GetComponent<MeshFilter>().sharedMesh.vertexCount));
        }

        [Test]
        public void Bake_ReplacesChildrenAndTheMeshAssetOnEachRun()
        {
            Cube(m_A, new Vector3(1f, 0f, 1f));
            Cube(m_B, new Vector3(8f, 0f, 1f));
            var first = Bake("Furniture");
            var oldChild = m_OutputParent.GetChild(0).gameObject;

            var second = Bake("Furniture");

            Assert.That(first.CombinedRenderers, Is.EqualTo(2));
            Assert.That(second.CombinedRenderers, Is.EqualTo(2));
            Assert.That(second.TotalVertices, Is.EqualTo(first.TotalVertices));
            Assert.That(m_OutputParent.childCount, Is.EqualTo(2));
            Assert.That(oldChild == null, Is.True);
            var meshes = AssetDatabase.LoadAllAssetsAtPath(m_OutputPath).OfType<Mesh>().ToArray();
            Assert.That(meshes.Length, Is.EqualTo(2));
            foreach (Transform child in m_OutputParent)
                Assert.That(meshes, Does.Contain(child.GetComponent<MeshFilter>().sharedMesh));
        }

        [Test]
        public void Bake_DisablesOnlyCombinedRenderersAndDoesNotDuplicateThemOnRebake()
        {
            var source = Cube(m_A, Vector3.one);
            var originalComponents = source.GetComponents<Component>();
            var disabled = Cube(m_A, Vector3.one);
            disabled.enabled = false;
            var lightmapped = Cube(m_A, Vector3.one);
            lightmapped.lightmapIndex = 0;

            var first = BakeRoots(SourceHandling.DisableRenderers);
            var marker = m_OutputParent.GetComponent<CombinedSourceMarker>();
            Assert.That(first.SourceRenderers, Is.EqualTo(1));
            Assert.That(first.Messages, Has.Some.Contains("uses a lightmap"));
            Assert.That(source.enabled, Is.False);
            Assert.That(source.GetComponents<Component>(), Is.EqualTo(originalComponents));
            Assert.That(lightmapped.enabled, Is.True);
            Assert.That(marker.Renderers, Is.EqualTo(new[] { source }));

            var second = BakeRoots(SourceHandling.DisableRenderers);
            Assert.That(second.SourceRenderers, Is.EqualTo(1));
            Assert.That(second.TotalVertices, Is.EqualTo(first.TotalVertices));
            Assert.That(m_OutputParent.childCount, Is.EqualTo(1));
            Assert.That(marker.Renderers, Is.EqualTo(new[] { source }));
            Assert.That(source.enabled, Is.False);
            Assert.That(disabled.enabled, Is.False);
        }

        [Test]
        public void Bake_KeepLeavesSourcesUnchanged()
        {
            var source = Cube(m_A, Vector3.one);
            var disabled = Cube(m_B, Vector3.one);
            disabled.enabled = false;

            BakeRoots(SourceHandling.Keep);
            BakeRoots(SourceHandling.Keep);

            Assert.That(source.enabled, Is.True);
            Assert.That(disabled.enabled, Is.False);
            Assert.That(m_OutputParent.GetComponent<CombinedSourceMarker>(), Is.Null);
            Assert.That(m_OutputParent.childCount, Is.EqualTo(1));
        }

        [Test]
        public void Bake_SwitchingToKeepRestoresPreviouslyDisabledRenderers()
        {
            var source = Cube(m_A, Vector3.one);
            BakeRoots(SourceHandling.DisableRenderers);

            var result = BakeRoots(SourceHandling.Keep);

            Assert.That(source.enabled, Is.True);
            Assert.That(result.SourceRenderers, Is.EqualTo(1));
            Assert.That(m_OutputParent.GetComponent<CombinedSourceMarker>().Renderers, Is.Empty);
        }

        [Test]
        public void Bake_KeepRejectsVisibleUnsupportedRenderersAndPreservesPreviousBake()
        {
            var source = Cube(m_A, Vector3.one);
            BakeRoots(SourceHandling.DisableRenderers);
            var oldChild = m_OutputParent.GetChild(0);
            var oldMesh = oldChild.GetComponent<MeshFilter>().sharedMesh;
            var line = new GameObject("Line", typeof(LineRenderer));
            line.transform.SetParent(m_SourceRoot, false);
            line.GetComponent<LineRenderer>().positionCount = 2;
            var lightmapped = Cube(m_A, Vector3.one);
            lightmapped.gameObject.name = "Lightmapped";
            lightmapped.lightmapIndex = 0;

            var error = Assert.Throws<InvalidOperationException>(() => BakeRoots(SourceHandling.Keep));

            Assert.That(error.Message, Does.Contain("Furniture/Line").And.Contain("Furniture/Lightmapped"));
            Assert.That(m_OutputParent.GetChild(0), Is.SameAs(oldChild));
            Assert.That(AssetDatabase.LoadMainAssetAtPath(m_OutputPath), Is.SameAs(oldMesh));
            Assert.That(source.enabled, Is.False);
        }

        [Test]
        public void Bake_FailedAssetMoveRestoresTheOldAssetChildrenAndSources()
        {
            var source = Cube(m_A, Vector3.one);
            BakeRoots(SourceHandling.DisableRenderers);
            var oldChild = m_OutputParent.GetChild(0);
            var oldMesh = oldChild.GetComponent<MeshFilter>().sharedMesh;
            var oldGuid = AssetDatabase.AssetPathToGUID(m_OutputPath);
            BakeMoveFailure.Destination = m_OutputPath;

            Assert.Throws<IOException>(() => BakeRoots(SourceHandling.Keep));

            // Backing up and restoring the asset can reload its C# instance. Check its GUID, path, and references.
            Assert.That(AssetDatabase.AssetPathToGUID(m_OutputPath), Is.EqualTo(oldGuid));
            Assert.That(m_OutputParent.childCount, Is.EqualTo(1));
            Assert.That(m_OutputParent.GetChild(0), Is.SameAs(oldChild));
            var childMesh = oldChild.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(childMesh != null, Is.True, "The child mesh reference is broken.");
            Assert.That(AssetDatabase.GetAssetPath(childMesh), Is.EqualTo(m_OutputPath));
            Assert.That(childMesh.name, Is.EqualTo(oldMesh.name));
            Assert.That(source.enabled, Is.False);
            Assert.That(m_OutputParent.GetComponent<CombinedSourceMarker>().Renderers, Is.EqualTo(new[] { source }));
            Assert.That(AssetDatabase.FindAssets("t:Mesh", new[] { m_OutputFolder }), Is.EqualTo(new[] { oldGuid }));
        }

        [Test]
        public void Bake_MirroredCubeKeepsWorldFacingNormalsAndReversesTangents()
        {
            var source = Cube(m_A, Vector3.one);
            var scale = source.transform.localScale;
            source.transform.localScale = new Vector3(-scale.x, scale.y, scale.z);
            var original = source.GetComponent<MeshFilter>().sharedMesh;
            var sourceTriangles = original.triangles;
            var sourceTangents = original.tangents;
            var center = source.bounds.center;

            BakeRoots(SourceHandling.Keep);

            // Mesh.CombineMeshes can reorder mirrored triangles. Check outward-facing normals
            // and flipped tangent w without relying on triangle order.
            var output = m_OutputParent.GetChild(0);
            var mesh = output.GetComponent<MeshFilter>().sharedMesh;
            var triangles = mesh.triangles;
            var vertices = mesh.vertices;
            var outputTangents = mesh.tangents;
            Assert.That(triangles.Length, Is.EqualTo(sourceTriangles.Length));
            Assert.That(outputTangents.Length, Is.EqualTo(vertices.Length));
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var a = output.TransformPoint(vertices[triangles[i]]);
                var b = output.TransformPoint(vertices[triangles[i + 1]]);
                var c = output.TransformPoint(vertices[triangles[i + 2]]);
                var faceNormal = Vector3.Cross(b - a, c - a);
                var outward = (a + b + c) / 3f - center;
                Assert.That(Vector3.Dot(faceNormal, outward), Is.GreaterThan(0f), $"Triangle {i / 3} faces inward.");
            }
            Assert.That(outputTangents.Select(t => t.w).Distinct(), Is.EquivalentTo(sourceTangents.Select(t => -t.w).Distinct()));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Bake_MapsExistingAndExcessMaterialSlotsToTheCorrectSubmesh(bool extraMaterials)
        {
            var source = Cube(m_A, Vector3.one);
            m_CustomMesh = new Mesh { subMeshCount = 2 };
            m_CustomMesh.vertices = new[]
            {
                Vector3.zero, Vector3.up, Vector3.forward,
                Vector3.right * 3f, Vector3.right * 3f + Vector3.up, Vector3.right * 3f + Vector3.forward
            };
            m_CustomMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            m_CustomMesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            source.GetComponent<MeshFilter>().sharedMesh = m_CustomMesh;
            source.sharedMaterials = extraMaterials ? new[] { m_A, m_B, m_C } : new[] { m_A };

            var result = BakeRoots(SourceHandling.Keep);

            Assert.That(result.CombinedRenderers, Is.EqualTo(extraMaterials ? 3 : 1));
            foreach (Transform child in m_OutputParent)
            {
                var mesh = child.GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices;
                var used = mesh.triangles.Select(i => source.transform.InverseTransformPoint(child.TransformPoint(vertices[i])));
                var expectedX = child.GetComponent<MeshRenderer>().sharedMaterial == m_A ? 0f : 3f;
                Assert.That(used.Count(), Is.EqualTo(3));
                foreach (var point in used)
                    Assert.That(point.x, Is.EqualTo(expectedX).Within(BoundsTolerance));
            }
        }

        [Test]
        public void Bake_PreservesProbeSettingsAndUsesVerticalCellOrigins()
        {
            var source = Cube(m_A, new Vector3(1f, -1f, 1f));
            var anchor = new GameObject("Probe Anchor");
            anchor.transform.SetParent(m_SourceRoot, false);
            source.lightProbeUsage = LightProbeUsage.Off;
            source.reflectionProbeUsage = ReflectionProbeUsage.Simple;
            source.probeAnchor = anchor.transform;
            Cube(m_A, Vector3.one);

            var result = BakeRoots(SourceHandling.Keep, cellHeight: 3f);

            Assert.That(result.CombinedRenderers, Is.EqualTo(2));
            var output = m_OutputParent.GetChild(0).GetComponent<MeshRenderer>();
            Assert.That(output.name, Is.EqualTo("A (0,-1,0)"));
            Assert.That(output.transform.position.y, Is.EqualTo(-3f));
            Assert.That(output.lightProbeUsage, Is.EqualTo(LightProbeUsage.Off));
            Assert.That(output.reflectionProbeUsage, Is.EqualTo(ReflectionProbeUsage.Simple));
            Assert.That(output.probeAnchor, Is.SameAs(anchor.transform));
        }

        MeshCellCombineResult Bake(params string[] paths) =>
            MeshCellCombiner.Bake(m_SourceScene, paths, 6f, m_OutputPath, m_OutputParent, SourceHandling.Keep);

        MeshCellCombineResult BakeRoots(SourceHandling mode, float cellHeight = 0f,
            bool allowUnsupportedRenderers = false) =>
            MeshCellCombiner.Bake(new[] { m_SourceRoot.gameObject }, 6f, m_OutputPath, m_OutputParent, mode,
                cellHeight, allowUnsupportedRenderers);

        MeshRenderer Cube(Material material, Vector3 position)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(m_SourceRoot, false);
            cube.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(0f, 25f, 0f));
            cube.transform.localScale = new Vector3(0.5f, 1.5f, 0.8f);
            cube.layer = 5;
            var renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.lightmapIndex = -1;
            renderer.realtimeLightmapIndex = -1;
            renderer.shadowCastingMode = ShadowCastingMode.TwoSided;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return renderer;
        }

        static Bounds UnionBounds(MeshRenderer[] renderers)
        {
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        static void AssertBounds(Bounds actual, Bounds expected)
        {
            Assert.That(Vector3.Distance(actual.min, expected.min), Is.LessThanOrEqualTo(BoundsTolerance));
            Assert.That(Vector3.Distance(actual.max, expected.max), Is.LessThanOrEqualTo(BoundsTolerance));
        }
    }

    sealed class BakeMoveFailure : AssetModificationProcessor
    {
        internal static string Destination;

        static AssetMoveResult OnWillMoveAsset(string source, string destination) =>
            destination == Destination && Path.GetFileName(source).StartsWith("__tmp_", StringComparison.Ordinal)
                ? AssetMoveResult.FailedMove
                : AssetMoveResult.DidNotMove;
    }
}
