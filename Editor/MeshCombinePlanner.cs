using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gazelle221B.MeshCellCombiner.Editor
{
    public static class MeshCombinePlanner
    {
        public sealed class Candidate
        {
            public Vector3 BoundsCenter { get; }
            public Material Material { get; }
            public int SubMeshIndex { get; }
            public ShadowCastingMode ShadowCastingMode { get; }
            public bool ReceiveShadows { get; }
            public int Layer { get; }
            public LightProbeUsage LightProbeUsage { get; }
            public ReflectionProbeUsage ReflectionProbeUsage { get; }
            public Transform ProbeAnchor { get; }

            public Candidate(Vector3 boundsCenter, Material material, int subMeshIndex,
                ShadowCastingMode shadowCastingMode, bool receiveShadows, int layer,
                LightProbeUsage lightProbeUsage = LightProbeUsage.BlendProbes,
                ReflectionProbeUsage reflectionProbeUsage = ReflectionProbeUsage.BlendProbes,
                Transform probeAnchor = null)
            {
                BoundsCenter = boundsCenter;
                Material = material;
                SubMeshIndex = subMeshIndex;
                ShadowCastingMode = shadowCastingMode;
                ReceiveShadows = receiveShadows;
                Layer = layer;
                LightProbeUsage = lightProbeUsage;
                ReflectionProbeUsage = reflectionProbeUsage;
                ProbeAnchor = probeAnchor;
            }
        }

        public sealed class Group
        {
            public IReadOnlyList<Candidate> Candidates { get; }
            public Vector3Int Cell { get; }
            public Vector3 CellOrigin { get; }
            public Material Material => Candidates[0].Material;
            public ShadowCastingMode ShadowCastingMode => Candidates[0].ShadowCastingMode;
            public bool ReceiveShadows => Candidates[0].ReceiveShadows;
            public int Layer => Candidates[0].Layer;
            public LightProbeUsage LightProbeUsage => Candidates[0].LightProbeUsage;
            public ReflectionProbeUsage ReflectionProbeUsage => Candidates[0].ReflectionProbeUsage;
            public Transform ProbeAnchor => Candidates[0].ProbeAnchor;
            public string MaterialName => Material != null ? Material.name : "(no material)";

            internal Group(IReadOnlyList<Candidate> candidates, Vector3Int cell, float cellSize, float cellHeight)
            {
                Candidates = candidates;
                Cell = cell;
                CellOrigin = new Vector3(cell.x * cellSize, cell.y * cellHeight, cell.z * cellSize);
            }
        }

        public static IReadOnlyList<Group> Plan(IReadOnlyList<Candidate> candidates, float cellSize, float cellHeight = 0f)
        {
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));
            ValidateCellDimensions(cellSize, cellHeight);

            // Keep input order for groups with equal sort keys and for candidates within each group.
            return candidates
                .GroupBy(candidate => (
                    candidate.Material, candidate.ShadowCastingMode, candidate.ReceiveShadows, candidate.Layer,
                    candidate.LightProbeUsage, candidate.ReflectionProbeUsage, candidate.ProbeAnchor,
                    Cell: new Vector3Int(Mathf.FloorToInt(candidate.BoundsCenter.x / cellSize),
                        cellHeight > 0f ? Mathf.FloorToInt(candidate.BoundsCenter.y / cellHeight) : 0,
                        Mathf.FloorToInt(candidate.BoundsCenter.z / cellSize))))
                .Select(group => new Group(group.ToArray(), group.Key.Cell, cellSize, cellHeight))
                .OrderBy(group => group.MaterialName, StringComparer.Ordinal)
                .ThenBy(group => group.Cell.x)
                .ThenBy(group => group.Cell.z)
                .ThenBy(group => group.Cell.y)
                .ToArray();
        }

        internal static void ValidateCellDimensions(float cellSize, float cellHeight)
        {
            if (cellSize <= 0f || float.IsNaN(cellSize) || float.IsInfinity(cellSize))
                throw new ArgumentOutOfRangeException(nameof(cellSize), "Cell size must be finite and positive.");
            if (cellHeight < 0f || float.IsNaN(cellHeight) || float.IsInfinity(cellHeight))
                throw new ArgumentOutOfRangeException(nameof(cellHeight), "Cell height must be finite and nonnegative.");
        }
    }
}
