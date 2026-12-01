using System;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Gazelle221B.MeshCellCombiner.Editor
{
    [CustomEditor(typeof(MeshCellCombineSettings))]
    sealed class MeshCellCombineSettingsEditor : UnityEditor.Editor
    {
        sealed class BakeStatus
        {
            public MeshCellCombineResult Result;
            public string Error;
        }

        static readonly ConditionalWeakTable<MeshCellCombineSettings, BakeStatus> s_Status =
            new ConditionalWeakTable<MeshCellCombineSettings, BakeStatus>();

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var settings = (MeshCellCombineSettings)target;
            if (GUILayout.Button("Bake"))
                BakeSettings(settings);

            if (!s_Status.TryGetValue(settings, out var status))
                return;
            if (status.Error != null)
                EditorGUILayout.HelpBox(status.Error, MessageType.Error);
            if (status.Result == null)
                return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Last Bake Result", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(status.Result.ToString(), MessageType.Info);
            foreach (var message in status.Result.Messages)
                EditorGUILayout.HelpBox(message, IsWarning(message) ? MessageType.Warning : MessageType.Info);
        }

        [MenuItem("Tools/Mesh Cell Combiner/Bake Selected Settings")]
        static void BakeSelected()
        {
            if (!(Selection.activeObject is MeshCellCombineSettings settings))
            {
                Debug.LogError("Select a Mesh Cell Combine Settings asset.");
                return;
            }
            BakeSettings(settings);
        }

        static void BakeSettings(MeshCellCombineSettings settings)
        {
            var status = new BakeStatus();
            s_Status.Remove(settings);
            s_Status.Add(settings, status);
            try
            {
                status.Result = RunBake(settings);
                var info = status.Result.Messages.Where(message => !IsWarning(message)).Prepend(status.Result.ToString());
                Debug.Log(string.Join("\n", info), settings);
                foreach (var warning in status.Result.Messages.Where(IsWarning))
                    Debug.LogWarning(warning, settings);
            }
            catch (Exception exception)
            {
                status.Error = exception.Message;
                Debug.LogException(exception, settings);
            }
        }

        static MeshCellCombineResult RunBake(MeshCellCombineSettings settings)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run the bake in Edit Mode.");
            if (settings.sourceScene == null)
                throw new InvalidOperationException("Assign a source scene.");
            if (string.IsNullOrWhiteSpace(settings.outputParentName))
                throw new InvalidOperationException("Enter a name for the output parent.");

            var source = OpenIfNeeded(settings.sourceScene);
            var output = settings.outputScene == null ? source : OpenIfNeeded(settings.outputScene);
            var matches = output.GetRootGameObjects().Where(root => root.name == settings.outputParentName).ToArray();
            if (matches.Length > 1)
                throw new InvalidOperationException($"The output scene has multiple roots named '{settings.outputParentName}'.");

            var parent = matches.FirstOrDefault();
            var createdParent = parent == null;
            try
            {
                if (createdParent)
                {
                    parent = new GameObject(settings.outputParentName);
                    if (parent.scene != output)
                        SceneManager.MoveGameObjectToScene(parent, output);
                }
                return MeshCellCombiner.Bake(source, settings.rootPaths, settings.cellSize, settings.outputAssetPath,
                    parent.transform, settings.sourceHandling, settings.cellHeight, settings.allowUnsupportedRenderers);
            }
            catch
            {
                if (createdParent && parent != null)
                    DestroyImmediate(parent);
                throw;
            }
        }

        static Scene OpenIfNeeded(SceneAsset asset)
        {
            var path = AssetDatabase.GetAssetPath(asset);
            var scene = SceneManager.GetSceneByPath(path);
            return scene.isLoaded ? scene : EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        static bool IsWarning(string message) => message.StartsWith(MeshCellCombiner.WarningPrefix, StringComparison.Ordinal);
    }
}
