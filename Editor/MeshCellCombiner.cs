using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Gazelle221B.MeshCellCombiner.Editor
{
    public enum SourceHandling
    {
        Keep,
        DisableRenderers
    }

    public sealed class MeshCellCombineResult
    {
        public int SourceRenderers { get; internal set; }
        public int SkippedLightmapped { get; internal set; }
        public int SkippedInactive { get; internal set; }
        public int SkippedDisabled { get; internal set; }
        public int SkippedMissingMesh { get; internal set; }
        public int SkippedSkinned { get; internal set; }
        public int SkippedOtherRenderers { get; internal set; }
        public int CombinedRenderers { get; internal set; }
        public long TotalVertices { get; internal set; }
        public List<string> Messages { get; } = new List<string>
        {
            "Baking cannot be undone. To revert, rebake with previous settings or restore the scenes and assets from version control."
        };

        public override string ToString() =>
            $"Combined {SourceRenderers} source renderers into {CombinedRenderers} renderers ({TotalVertices} vertices). " +
            $"Skipped: {SkippedInactive} inactive, {SkippedDisabled} disabled, {SkippedLightmapped} lightmapped, " +
            $"{SkippedMissingMesh} missing meshes, {SkippedSkinned} skinned, {SkippedOtherRenderers} other.";
    }

    public static class MeshCellCombiner
    {
        internal const string WarningPrefix = "Warning:";

        public static MeshCellCombineResult Bake(Scene sourceScene, IReadOnlyList<string> rootPaths, float cellSize,
            string outputAssetPath, Transform outputParent, SourceHandling sourceHandling) =>
            Bake(sourceScene, rootPaths, cellSize, outputAssetPath, outputParent, sourceHandling, cellHeight: 0f);

        public static MeshCellCombineResult Bake(Scene sourceScene, IReadOnlyList<string> rootPaths, float cellSize,
            string outputAssetPath, Transform outputParent, SourceHandling sourceHandling, float cellHeight = 0f,
            bool allowUnsupportedRenderers = false)
        {
            if (!sourceScene.IsValid() || !sourceScene.isLoaded)
                throw new ArgumentException("Load the source scene before baking.", nameof(sourceScene));
            if (rootPaths == null)
                throw new ArgumentNullException(nameof(rootPaths));

            var roots = new List<GameObject>();
            var missing = new List<string>();
            foreach (var path in rootPaths)
            {
                var matches = ScenePath.Resolve(sourceScene, path);
                if (matches.Count == 0)
                    missing.Add($"Source path not found: '{path}'.");
                roots.AddRange(matches);
            }

            var result = Bake(roots, cellSize, outputAssetPath, outputParent, sourceHandling, cellHeight,
                allowUnsupportedRenderers);
            result.Messages.AddRange(missing);
            return result;
        }

        public static MeshCellCombineResult Bake(IReadOnlyList<GameObject> roots, float cellSize, string outputAssetPath,
            Transform outputParent, SourceHandling sourceHandling) =>
            Bake(roots, cellSize, outputAssetPath, outputParent, sourceHandling, cellHeight: 0f);

        public static MeshCellCombineResult Bake(IReadOnlyList<GameObject> roots, float cellSize, string outputAssetPath,
            Transform outputParent, SourceHandling sourceHandling, float cellHeight = 0f,
            bool allowUnsupportedRenderers = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run the bake in Edit Mode.");
            if (roots == null)
                throw new ArgumentNullException(nameof(roots));
            if (sourceHandling != SourceHandling.Keep && sourceHandling != SourceHandling.DisableRenderers)
                throw new ArgumentOutOfRangeException(nameof(sourceHandling));
            MeshCombinePlanner.ValidateCellDimensions(cellSize, cellHeight);
            ValidateHierarchy(roots, outputParent);
            ValidateOutputPath(outputAssetPath, outputParent);

            var result = new MeshCellCombineResult();
            var candidates = new List<MeshCombinePlanner.Candidate>();
            var sources = new Dictionary<MeshCombinePlanner.Candidate, (Mesh Mesh, Matrix4x4 LocalToWorld)>();
            var combinedSources = new List<MeshRenderer>();
            var unsupported = new List<string>();
            var seen = new HashSet<Renderer>();
            var oldChildren = outputParent.Cast<Transform>().Select(child => child.gameObject).ToArray();
            var outputScene = outputParent.gameObject.scene;
            var marker = outputParent.GetComponent<CombinedSourceMarker>();
            var previousLocal = marker == null ? Array.Empty<MeshRenderer>() : marker.Renderers.ToArray();
            var previousExternal = marker == null ? Array.Empty<string>() : marker.ExternalRendererIds.ToArray();
            var previousStates = ResolveRecordedSources(previousLocal, previousExternal)
                .ToDictionary(renderer => renderer, renderer => renderer.enabled);
            var newChildren = new List<GameObject>();
            var meshes = new List<Mesh>();
            var assetFolder = outputAssetPath.Substring(0, outputAssetPath.LastIndexOf('/'));
            string temporaryPath = null;
            var markerChanged = false;
            var markerCreated = false;
            var committed = false;

            try
            {
                foreach (var renderer in previousStates.Keys)
                    renderer.enabled = true;

                foreach (var root in roots)
                {
                    foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (seen.Add(renderer))
                            Collect(renderer, candidates, sources, combinedSources, unsupported, result);
                    }
                }
                if (unsupported.Count > 0)
                {
                    var message = $"Found {unsupported.Count} visible renderers that cannot be combined.\n" +
                        string.Join("\n", unsupported);
                    if (sourceHandling == SourceHandling.Keep && !allowUnsupportedRenderers)
                        throw new InvalidOperationException(message);
                    result.Messages.Add($"{WarningPrefix} {message}");
                }

                var groups = MeshCombinePlanner.Plan(candidates, cellSize, cellHeight);
                if (groups.Count == 0)
                    result.Messages.Add("No eligible submeshes were found.");
                foreach (var group in groups)
                {
                    var mesh = new Mesh { name = GroupName(group, cellHeight) };
                    meshes.Add(mesh);
                    Combine(group, sources, mesh);
                    result.TotalVertices += mesh.vertexCount;
                }

                var local = new List<MeshRenderer>();
                var external = new List<string>();
                if (sourceHandling == SourceHandling.DisableRenderers)
                {
                    foreach (var renderer in combinedSources)
                    {
                        if (renderer.gameObject.scene == outputScene)
                            local.Add(renderer);
                        else
                            external.Add(GetExternalRendererId(renderer));
                        if (!previousStates.ContainsKey(renderer))
                            previousStates.Add(renderer, renderer.enabled);
                    }
                }

                if (meshes.Count > 0)
                {
                    EnsureFolder(assetFolder);
                    temporaryPath = $"{assetFolder}/__tmp_{Guid.NewGuid():N}.asset";
                    StoreTemporaryAsset(temporaryPath, meshes);
                    CreateChildren(outputParent, groups, meshes, cellHeight, newChildren, result);
                }

                if (marker != null || local.Count + external.Count > 0)
                {
                    if (marker == null)
                    {
                        marker = outputParent.gameObject.AddComponent<CombinedSourceMarker>();
                        markerCreated = true;
                    }
                    markerChanged = true;
                    marker.SetSources(local, external);
                }
                if (sourceHandling == SourceHandling.DisableRenderers)
                {
                    foreach (var renderer in combinedSources)
                        renderer.enabled = false;
                }

                CommitAsset(outputAssetPath, temporaryPath, assetFolder);
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    foreach (var child in newChildren)
                        Object.DestroyImmediate(child);
                    foreach (var entry in previousStates)
                    {
                        if (entry.Key != null)
                            entry.Key.enabled = entry.Value;
                    }
                    if (markerCreated)
                        Object.DestroyImmediate(marker);
                    else if (markerChanged)
                        marker.SetSources(previousLocal, previousExternal);
                    if (temporaryPath != null && AssetDatabase.AssetPathExists(temporaryPath) &&
                        !AssetDatabase.DeleteAsset(temporaryPath))
                        Debug.LogError($"Could not delete the temporary mesh asset: '{temporaryPath}'.");
                }
                foreach (var mesh in meshes)
                {
                    if (mesh != null && !EditorUtility.IsPersistent(mesh))
                        Object.DestroyImmediate(mesh);
                }
            }

            foreach (var child in oldChildren)
                Object.DestroyImmediate(child);
            foreach (var child in newChildren)
                child.SetActive(true);
            foreach (var entry in previousStates)
            {
                if (entry.Key != null && entry.Key.enabled != entry.Value)
                    MarkSceneObjectChanged(entry.Key);
            }
            if (markerChanged)
                MarkSceneObjectChanged(marker);
            EditorSceneManager.MarkSceneDirty(outputScene);
            result.CombinedRenderers = newChildren.Count;
            return result;
        }

        static void ValidateHierarchy(IReadOnlyList<GameObject> roots, Transform outputParent)
        {
            if (outputParent == null || !outputParent.gameObject.scene.isLoaded)
                throw new ArgumentException("The output parent must belong to a loaded scene.", nameof(outputParent));

            // Meshes are built along the world axes, so the output parent can only be translated.
            var matrix = outputParent.localToWorldMatrix;
            if (matrix.MultiplyVector(Vector3.right) != Vector3.right ||
                matrix.MultiplyVector(Vector3.up) != Vector3.up ||
                matrix.MultiplyVector(Vector3.forward) != Vector3.forward)
                throw new ArgumentException("The output parent must have zero world rotation and unit world scale.", nameof(outputParent));

            foreach (var root in roots)
            {
                if (root == null || !root.scene.isLoaded)
                    throw new ArgumentException("Each source root must belong to a loaded scene.", nameof(roots));
                if (root.transform == outputParent || outputParent.IsChildOf(root.transform) ||
                    root.transform.IsChildOf(outputParent))
                    throw new ArgumentException("The source and output parent hierarchies overlap.", nameof(outputParent));
            }
        }

        static IEnumerable<MeshRenderer> ResolveRecordedSources(IEnumerable<MeshRenderer> local,
            IEnumerable<string> external)
        {
            var sources = new HashSet<MeshRenderer>(local.Where(renderer => renderer != null));
            foreach (var value in external)
            {
                if (!GlobalObjectId.TryParse(value, out var id))
                    throw new InvalidOperationException($"Could not read the recorded renderer identifier: '{value}'.");
                var path = AssetDatabase.GUIDToAssetPath(id.assetGUID.ToString());
                if (string.IsNullOrEmpty(path))
                    continue;
                if (!SceneManager.GetSceneByPath(path).isLoaded)
                    throw new InvalidOperationException($"Load the scene used by the previous bake: '{path}'.");
                if (GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is MeshRenderer renderer)
                    sources.Add(renderer);
            }
            return sources;
        }

        static string GetExternalRendererId(MeshRenderer renderer)
        {
            var id = GlobalObjectId.GetGlobalObjectIdSlow(renderer);
            if (string.IsNullOrEmpty(renderer.gameObject.scene.path) || id.targetObjectId == 0 ||
                GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) != renderer)
                throw new InvalidOperationException(
                    $"Save the source scene before recording a renderer across scenes: '{ScenePath.Describe(renderer.transform)}'.");
            return id.ToString();
        }

        static void Collect(Renderer renderer, List<MeshCombinePlanner.Candidate> candidates,
            Dictionary<MeshCombinePlanner.Candidate, (Mesh Mesh, Matrix4x4 LocalToWorld)> sources,
            List<MeshRenderer> combinedSources, List<string> unsupported, MeshCellCombineResult result)
        {
            if (!renderer.gameObject.activeInHierarchy)
            {
                result.SkippedInactive++;
                return;
            }
            if (!renderer.enabled || renderer.forceRenderingOff)
            {
                result.SkippedDisabled++;
                return;
            }
            if (!(renderer is MeshRenderer meshRenderer))
            {
                if (renderer is SkinnedMeshRenderer)
                    result.SkippedSkinned++;
                else
                    result.SkippedOtherRenderers++;
                unsupported.Add($"{ScenePath.Describe(renderer.transform)} ({renderer.GetType().Name})");
                return;
            }
            if (!renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null)
            {
                result.SkippedMissingMesh++;
                return;
            }
            if (UsesLightmap(renderer.lightmapIndex) || UsesLightmap(renderer.realtimeLightmapIndex))
            {
                result.SkippedLightmapped++;
                unsupported.Add($"{ScenePath.Describe(renderer.transform)} (uses a lightmap)");
                return;
            }

            var mesh = filter.sharedMesh;
            var materials = renderer.sharedMaterials;
            if (mesh.subMeshCount == 0 || materials.Length == 0)
                return;

            result.SourceRenderers++;
            combinedSources.Add(meshRenderer);
            var center = renderer.bounds.center;
            var localToWorld = renderer.localToWorldMatrix;
            for (var i = 0; i < materials.Length; i++)
            {
                // Extra material slots redraw the last submesh.
                var candidate = new MeshCombinePlanner.Candidate(center, materials[i], Math.Min(i, mesh.subMeshCount - 1),
                    renderer.shadowCastingMode, renderer.receiveShadows, renderer.gameObject.layer,
                    renderer.lightProbeUsage, renderer.reflectionProbeUsage, renderer.probeAnchor);
                candidates.Add(candidate);
                sources.Add(candidate, (mesh, localToWorld));
            }
        }

        static bool UsesLightmap(int index) => index >= 0 && index <= 65533;

        static void Combine(MeshCombinePlanner.Group group,
            Dictionary<MeshCombinePlanner.Candidate, (Mesh Mesh, Matrix4x4 LocalToWorld)> sources, Mesh output)
        {
            var instances = new CombineInstance[group.Candidates.Count];
            var worldToCell = Matrix4x4.Translate(-group.CellOrigin);
            long vertexCount = 0;
            long indexCount = 0;
            for (var i = 0; i < instances.Length; i++)
            {
                var candidate = group.Candidates[i];
                var source = sources[candidate];
                // Mesh.CombineMeshes flips triangle winding and tangent w for mirrored transforms.
                var mesh = source.Mesh;
                instances[i] = new CombineInstance
                {
                    mesh = mesh,
                    subMeshIndex = candidate.SubMeshIndex,
                    transform = worldToCell * source.LocalToWorld
                };
                vertexCount += mesh.vertexCount;
                indexCount += mesh.GetIndexCount(candidate.SubMeshIndex);
            }

            if (vertexCount > ushort.MaxValue)
                output.indexFormat = IndexFormat.UInt32;
            output.CombineMeshes(instances, mergeSubMeshes: true, useMatrices: true);
            if (output.subMeshCount != 1 || output.GetIndexCount(0) != indexCount)
                throw new InvalidOperationException($"Could not combine meshes for group '{output.name}'.");
            output.RecalculateBounds();
        }

        static void ValidateOutputPath(string path, Transform outputParent)
        {
            if (path == null || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase) ||
                path.Split('/').Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains('\\') || part.Contains(':')))
                throw new ArgumentException("The output must be an .asset path under Assets.", nameof(path));

            if (!AssetDatabase.AssetPathExists(path))
            {
                if (File.Exists(path) || File.Exists(path + ".meta"))
                    throw new ArgumentException($"An unimported file already uses the output path: '{path}'.", nameof(path));
                return;
            }
            var assets = AssetDatabase.LoadAllAssetsAtPath(path);
            if (!(AssetDatabase.LoadMainAssetAtPath(path) is Mesh) || assets.Any(asset => !(asset is Mesh)))
                throw new ArgumentException($"The output asset must contain only meshes: '{path}'.", nameof(path));

            // Ignore references from children that will be replaced so the same scene can be rebaked.
            var meshes = new HashSet<Mesh>(assets.OfType<Mesh>());
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                    continue;
                if (scene != outputParent.gameObject.scene && !string.IsNullOrEmpty(scene.path) &&
                    AssetDatabase.GetDependencies(scene.path).Contains(path, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException($"The output mesh is used in another scene: '{path}'.", nameof(path));
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.GetComponentsInChildren<MeshFilter>(true).Any(filter =>
                            IsExternalReference(filter, filter.sharedMesh)) ||
                        root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(renderer =>
                            IsExternalReference(renderer, renderer.sharedMesh)))
                        throw new ArgumentException($"The output mesh is used outside the output hierarchy: '{path}'.", nameof(path));
                }
            }

            bool IsExternalReference(Component owner, Mesh mesh) =>
                meshes.Contains(mesh) && (owner.transform == outputParent || !owner.transform.IsChildOf(outputParent));
        }

        static void StoreTemporaryAsset(string path, IReadOnlyList<Mesh> meshes)
        {
            var mainMesh = meshes[0];
            AssetDatabase.CreateAsset(mainMesh, path);
            if (!AssetDatabase.IsMainAsset(mainMesh))
                throw new IOException($"Could not create the temporary mesh asset: '{path}'.");

            for (var i = 1; i < meshes.Count; i++)
                AssetDatabase.AddObjectToAsset(meshes[i], mainMesh);
            EditorUtility.SetDirty(mainMesh);
            AssetDatabase.SaveAssetIfDirty(mainMesh);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            // Sub-assets are registered after the asset is saved and imported.
            var stored = new HashSet<Mesh>(AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>());
            if (stored.Count != meshes.Count || meshes.Any(mesh => !stored.Contains(mesh)))
                throw new IOException($"Could not verify the meshes in the temporary asset: '{path}' ({stored.Count}/{meshes.Count}).");
        }

        static void CommitAsset(string path, string temporaryPath, string folder)
        {
            var backupPath = $"{folder}/__backup_{Guid.NewGuid():N}.asset";
            var oldMoved = false;
            var newMoved = false;
            try
            {
                // Preserve the old asset's GUID in the backup until the new asset is in place.
                if (AssetDatabase.AssetPathExists(path))
                {
                    MoveAsset(path, backupPath);
                    oldMoved = true;
                }
                if (temporaryPath != null)
                {
                    MoveAsset(temporaryPath, path);
                    newMoved = true;
                }
                if (oldMoved && !AssetDatabase.DeleteAsset(backupPath))
                    throw new IOException($"Could not delete the backup mesh asset: '{backupPath}'.");
            }
            catch (Exception exception)
            {
                try
                {
                    if (newMoved)
                        MoveAsset(path, temporaryPath);
                    if (oldMoved)
                        MoveAsset(backupPath, path);
                }
                catch (Exception rollback)
                {
                    throw new AggregateException($"Could not restore the old mesh asset to its original path. Backup: '{backupPath}'.",
                        exception, rollback);
                }
                throw;
            }
        }

        static void MoveAsset(string from, string to)
        {
            var error = AssetDatabase.MoveAsset(from, to);
            if (!string.IsNullOrEmpty(error))
                throw new IOException($"Could not move the mesh asset from '{from}' to '{to}'. {error}");
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

            var separator = folder.LastIndexOf('/');
            var parent = folder.Substring(0, separator);
            EnsureFolder(parent);
            var guid = AssetDatabase.CreateFolder(parent, folder.Substring(separator + 1));
            if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsValidFolder(folder))
                throw new IOException($"Could not create the output folder: '{folder}'.");
        }

        static void CreateChildren(Transform parent, IReadOnlyList<MeshCombinePlanner.Group> groups,
            IReadOnlyList<Mesh> meshes, float cellHeight, List<GameObject> children, MeshCellCombineResult result)
        {
            var copiedAnchor = false;
            for (var i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                // Use the group name for the child because CreateAsset renames the first mesh to match the file.
                var child = new GameObject(GroupName(group, cellHeight), typeof(MeshFilter), typeof(MeshRenderer));
                children.Add(child);
                child.SetActive(false);
                if (child.scene != parent.gameObject.scene)
                    SceneManager.MoveGameObjectToScene(child, parent.gameObject.scene);
                child.transform.SetParent(parent, false);
                child.transform.SetPositionAndRotation(group.CellOrigin, Quaternion.identity);
                child.layer = group.Layer;
                child.GetComponent<MeshFilter>().sharedMesh = meshes[i];
                var renderer = child.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = group.Material;
                renderer.shadowCastingMode = group.ShadowCastingMode;
                renderer.receiveShadows = group.ReceiveShadows;
                renderer.lightProbeUsage = group.LightProbeUsage;
                renderer.reflectionProbeUsage = group.ReflectionProbeUsage;

                var anchor = group.ProbeAnchor;
                if (anchor != null && (anchor.gameObject.scene != child.scene ||
                    (anchor != parent && anchor.IsChildOf(parent))))
                {
                    // Create a proxy at the bake-time position for anchors in other scenes or in children being replaced.
                    var proxy = new GameObject("Probe Anchor");
                    children.Add(proxy);
                    if (proxy.scene != child.scene)
                        SceneManager.MoveGameObjectToScene(proxy, child.scene);
                    proxy.transform.SetParent(child.transform, false);
                    children.RemoveAt(children.Count - 1);
                    proxy.transform.position = anchor.position;
                    anchor = proxy.transform;
                    copiedAnchor = true;
                }
                renderer.probeAnchor = anchor;
            }
            if (copiedAnchor)
                result.Messages.Add("Probe anchors in other scenes or in children being replaced were copied to the output at their bake-time positions.");
        }

        static string GroupName(MeshCombinePlanner.Group group, float cellHeight) => cellHeight > 0f
            ? $"{group.MaterialName} ({group.Cell.x},{group.Cell.y},{group.Cell.z})"
            : $"{group.MaterialName} ({group.Cell.x},{group.Cell.z})";

        static void MarkSceneObjectChanged(Component component)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(component))
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        }
    }
}
