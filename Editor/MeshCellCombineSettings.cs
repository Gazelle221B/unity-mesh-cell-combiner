using System;
using UnityEditor;
using UnityEngine;

namespace Gazelle221B.MeshCellCombiner.Editor
{
    [CreateAssetMenu(menuName = "Mesh Cell Combiner/Settings", fileName = "MeshCellCombineSettings")]
    public sealed class MeshCellCombineSettings : ScriptableObject
    {
        public SceneAsset sourceScene;
        public string[] rootPaths = Array.Empty<string>();
        public float cellSize = 6f;
        public float cellHeight = 0f;
        public string outputAssetPath = "Assets/Generated/CombinedMeshes.asset";
        public SceneAsset outputScene;
        public string outputParentName = "Combined Meshes";
        public SourceHandling sourceHandling = SourceHandling.Keep;
        public bool allowUnsupportedRenderers = false;
    }
}
