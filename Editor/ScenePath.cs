using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Gazelle221B.MeshCellCombiner.Editor
{
    public static class ScenePath
    {
        /// <summary>Resolves a path from the scene roots, including all matching roots and siblings.</summary>
        public static List<GameObject> Resolve(Scene scene, string path)
        {
            var matches = new List<GameObject>();
            if (string.IsNullOrEmpty(path))
                return matches;

            var names = path.Split('/');
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == names[0])
                    matches.Add(root);
            }
            for (var depth = 1; depth < names.Length; depth++)
            {
                var children = new List<GameObject>();
                foreach (var parent in matches)
                {
                    foreach (Transform child in parent.transform)
                    {
                        if (child.name == names[depth])
                            children.Add(child.gameObject);
                    }
                }
                matches = children;
            }
            return matches;
        }

        internal static string Describe(Transform transform)
        {
            var names = new Stack<string>();
            for (var current = transform; current != null; current = current.parent)
                names.Push(current.name);
            var scene = transform.gameObject.scene;
            return $"{scene.name}/{string.Join("/", names)}";
        }
    }
}
