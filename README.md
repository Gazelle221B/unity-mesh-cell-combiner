# Mesh Cell Combiner

Mesh Cell Combiner is a Unity 6 editor package that bakes static scene meshes into spatial cells. It groups compatible meshes by material and renderer settings to reduce draw calls. It can disable the original mesh renderers while keeping their colliders and other components active.

Use it for scenes with many small static props and a draw-call bottleneck. Spatial cells retain finer culling than a single scene-wide mesh. If triangle count is the bottleneck, consider LODs or impostors.

## Installation

In Unity 6 (6000.0 or later), open **Window > Package Manager**, click **+**, select **Add package from git URL**, and enter:

```text
https://github.com/Gazelle221B/unity-mesh-cell-combiner.git#v0.1.0
```

Install [Git](https://git-scm.com/downloads) and make it available on your PATH. The package has no additional dependencies for use.

## Bake meshes

1. In the Project window, choose **Create > Mesh Cell Combiner > Settings**.
2. Assign the source scene to `sourceScene` and add scene-relative object paths such as `Environment/StaticProps` to `rootPaths`. All matching roots and children are included. Renderers matched by multiple paths are processed once.
3. Set `cellSize` to the cell width on the XZ plane in Unity units. The default is 6. Set `cellHeight` to a positive value to subdivide the Y axis, or 0 to leave Y undivided. The world-space bounds center determines each renderer's cell.
4. Set `outputAssetPath` to a dedicated generated asset path such as `Assets/Generated/CombinedMeshes.asset`. Leave `outputScene` empty to use the source scene. Set `outputParentName` to a dedicated root whose children can be replaced. An existing root can be translated and must have zero world rotation and unit world scale.
5. Choose a source handling mode, then click **Bake** in the Inspector or use **Tools > Mesh Cell Combiner > Bake Selected Settings**. Unloaded scenes open additively. Review the Inspector and Console, then save the modified scenes.

### Source handling

| Mode | Behavior |
| --- | --- |
| `Keep` (default) | Leaves source renderers enabled. If both source and output are loaded at runtime, arrange for only the intended copy to render. The bake reports visible unsupported renderers and stops. Enable `allowUnsupportedRenderers` to proceed with a warning if you handle those renderers separately. |
| `DisableRenderers` | Disables the original `MeshRenderer` components included in the bake. Colliders and unsupported renderers remain active. Visible unsupported renderers are reported as warnings. Save the source scene before baking to a separate output scene so Unity can record cross-scene renderer IDs. |

### Rebake and restore

Rebake using the same output root and asset path. The tool temporarily re-enables renderers disabled by the previous bake and recorded on the output root's `CombinedSourceMarker`. Renderers that were already disabled stay excluded. To restore the previously disabled renderers, switch to `Keep` and rebake. If you change source scenes, open the previous source scene before you rebake.

The tool writes and verifies a temporary mesh asset before replacing the old asset and generated children. A successful bake with no eligible meshes clears the previous output.

**Bakes cannot be undone through Unity Undo.** To revert, rebake with the previous settings or restore the changed scenes and generated assets, including their `.meta` files, from version control.

## Rendering limitations

- Inactive or disabled renderers, renderers without meshes, lightmapped renderers, skinned meshes, and other renderer types are excluded.
- Each compatible group in a cell becomes one renderer. Forward rendering light limits and probe evaluation apply to the resulting renderer. Use smaller cells or exclude objects in areas with localized lighting.
- Different light probe usage, reflection probe usage, and probe anchors produce separate groups. For cross-scene anchors, the output stores their positions at bake time.
- Geometry is baked at its current transforms. Keep moving objects and objects that need independent visibility control outside the source roots.

### Large generated assets

If you commit generated meshes to a Unity project, you can track them with Git LFS. For example, for output under `Assets/Generated/MeshCellCombiner/`, add this rule to the project's `.gitattributes`:

```gitattributes
Assets/Generated/MeshCellCombiner/**/*.asset filter=lfs diff=lfs merge=lfs -text
```

## Editor API and tests

`Gazelle221B.MeshCellCombiner.Editor.MeshCellCombiner.Bake` accepts either a list of `GameObject` roots or a loaded `Scene` and a list of root paths. Both forms take `cellSize`, `outputAssetPath`, `outputParent`, and `sourceHandling`. The `cellHeight` and `allowUnsupportedRenderers` arguments are optional.

See [Contributing](.github/CONTRIBUTING.md) for local setup and Edit Mode tests.

## License

[MIT](LICENSE).
