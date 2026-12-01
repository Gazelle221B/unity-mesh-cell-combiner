using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Candidate = Gazelle221B.MeshCellCombiner.Editor.MeshCombinePlanner.Candidate;

namespace Gazelle221B.MeshCellCombiner.Editor.Tests
{
    public sealed class MeshCombinePlannerTests
    {
        Material m_A;
        Material m_B;

        [SetUp]
        public void SetUp()
        {
            var shader = Shader.Find("Hidden/InternalErrorShader");
            m_A = new Material(shader) { name = "A" };
            m_B = new Material(shader) { name = "B" };
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_A);
            Object.DestroyImmediate(m_B);
        }

        [Test]
        public void Plan_SplitsByMaterialCellShadowSettingsAndLayer()
        {
            // Different materials can share a display name.
            m_B.name = m_A.name;
            var candidates = new[]
            {
                Input(m_A),
                Input(m_B),
                Input(m_A, x: 6f),
                Input(m_A, shadows: ShadowCastingMode.Off),
                Input(m_A, receiveShadows: false),
                Input(m_A, layer: 5)
            };

            var groups = MeshCombinePlanner.Plan(candidates, 6f);

            Assert.That(groups.Count, Is.EqualTo(candidates.Length));
            Assert.That(groups, Has.All.Matches<MeshCombinePlanner.Group>(group => group.Candidates.Count == 1));
        }

        [Test]
        public void Plan_GroupsAcrossHeightAndSubmeshNumberUsingFloorForNegativeCells()
        {
            var first = Input(m_A, x: -0.1f, z: -6f, y: 2f, submesh: 1);
            var second = Input(m_A, x: -5f, z: -0.1f, y: 20f, submesh: 0);

            var groups = MeshCombinePlanner.Plan(new[] { first, second }, 6f);

            Assert.That(groups.Count, Is.EqualTo(1));
            Assert.That(groups[0].Cell, Is.EqualTo(new Vector3Int(-1, 0, -1)));
            Assert.That(groups[0].CellOrigin, Is.EqualTo(new Vector3(-6f, 0f, -6f)));
            Assert.That(groups[0].Candidates, Is.EqualTo(new[] { first, second }));
        }

        [Test]
        public void Plan_OrdersByMaterialThenCellThenFirstOccurrence()
        {
            var b = Input(m_B, x: -8f);
            var laterX = Input(m_A, x: 6f, z: -7f);
            var laterZ = Input(m_A, x: -6f, z: 6f);
            var firstAtSameCell = Input(m_A, x: -6f, z: -6f, shadows: ShadowCastingMode.Off);
            var secondAtSameCell = Input(m_A, x: -6f, z: -6f);
            var candidates = new[] { b, laterX, laterZ, firstAtSameCell, secondAtSameCell };
            var expected = new[] { firstAtSameCell, secondAtSameCell, laterZ, laterX, b };

            for (var run = 0; run < 2; run++)
            {
                var groups = MeshCombinePlanner.Plan(candidates, 6f);
                Assert.That(groups.Count, Is.EqualTo(expected.Length));
                for (var i = 0; i < expected.Length; i++)
                    Assert.That(groups[i].Candidates[0], Is.SameAs(expected[i]));
            }
        }

        [Test]
        public void Plan_SplitsByHeightUsingFloorForNegativeCells()
        {
            var negative = Input(m_A, y: -0.01f);
            var positive = Input(m_A, y: 3.1f);

            var groups = MeshCombinePlanner.Plan(new[] { positive, negative }, 6f, cellHeight: 3f);

            Assert.That(groups.Select(group => group.Cell.y), Is.EqualTo(new[] { -1, 1 }));
            Assert.That(groups[0].CellOrigin, Is.EqualTo(new Vector3(0f, -3f, 0f)));
            Assert.That(groups[1].CellOrigin, Is.EqualTo(new Vector3(0f, 3f, 0f)));
        }

        [Test]
        public void Plan_SplitsByProbeUsageAndAnchor()
        {
            var anchor = new GameObject("Anchor");
            try
            {
                var candidates = new[]
                {
                    Input(m_A),
                    Input(m_A, lightProbes: LightProbeUsage.Off),
                    Input(m_A, reflectionProbes: ReflectionProbeUsage.Off),
                    Input(m_A, anchor: anchor.transform)
                };

                var groups = MeshCombinePlanner.Plan(candidates, 6f);

                Assert.That(groups.Count, Is.EqualTo(candidates.Length));
                Assert.That(groups.Select(group => group.Candidates[0]), Is.EqualTo(candidates));
            }
            finally
            {
                Object.DestroyImmediate(anchor);
            }
        }

        static Candidate Input(Material material, float x = 0f, float z = 0f, float y = 0f, int submesh = 0,
            ShadowCastingMode shadows = ShadowCastingMode.On, bool receiveShadows = true, int layer = 0,
            LightProbeUsage lightProbes = LightProbeUsage.BlendProbes,
            ReflectionProbeUsage reflectionProbes = ReflectionProbeUsage.BlendProbes, Transform anchor = null) =>
            new Candidate(new Vector3(x, y, z), material, submesh, shadows, receiveShadows, layer,
                lightProbes, reflectionProbes, anchor);
    }
}
