# Contributing

## Work on the package locally

1. Clone the repository and open a Unity 6 project.
2. In Package Manager, select **+ > Add package from disk** and choose this checkout's `package.json`.
3. Ensure **Unity Test Framework** (`com.unity.test-framework`) is installed in the project.
4. Add the following top-level property to the project's `Packages/manifest.json`. If `testables` already exists, append the package ID to the existing array.

   ```json
   "testables": ["com.gazelle221b.mesh-cell-combiner"]
   ```

5. Open **Window > General > Test Runner**, select **EditMode**, and run the package tests.

Use a small test scene to reproduce bake or rendering changes. Commit Unity `.meta` files alongside new or renamed package assets so their GUIDs travel with the source.

## Report a problem

Include the Unity version, render pipeline, bake settings, steps to reproduce, and what you expected to happen. Include a minimal reproduction using shareable assets if possible. Remove credentials, local user paths, and private project names from logs or screenshots before submitting them.
