# Impostor for Unity

**Bake static props into camera-facing prefabs for their last LOD.** Keep the original mesh up close, then switch to an impostor at a distance. Unlike a single billboard, the impostor draws from multiple captured views as the camera moves.

**v1.0.0 · Unity 6.3 LTS · URP 17.3 · Forward**

## Installation

Install Impostor in your own Unity 6.3 URP project. Use the **Forward** rendering path and make sure Git is installed and available to the Unity Editor.

1. Open **Window → Package Management → Package Manager**.
2. Click **+ → Install package from git URL…**. Paste the full URL below, including the version tag, and click **Install**.

   ```text
   https://github.com/Ulysses-Alv/impostor-for-unity.git?path=/Packages/com.ulyssesalv.impostor#v1.0.0
   ```

3. Select a static prop in the Hierarchy and open **Tools → Impostor → Bake Impostor**. The baker should show its renderers. You don't need to clone the demo or add a component.

**Migrating from v0.2?** Back up your project and move your own assets out of the old plugin folder before removing the old plugin files. Don't keep both copies installed. The runtime assembly was renamed from `ImposterSystem` to `ImpostorSystem.Runtime`: update any assembly references that use the old name. GUID-based references are preserved.

[Try the demo](#try-it) · [Bake a prop](#bake-a-prop) · [Check compatibility](#compatibility) · [Read the roadmap](roadmap.md)

## Preview the capture

**Inspect the capture.** See where the virtual cameras are placed in Scene View. Highlight one to check its framing, albedo, and silhouette before baking.

![Unity Scene View showing virtual camera positions and the selected capture in the Impostor Baker](docs/capture-views.jpg)

**Preview the result.** Click **Generate Preview**, then drag to orbit and scroll to zoom. The temporary preview helps you spot clipping and jumps between views. When you're happy with the result, bake a prefab and assign it to the last level of your `LODGroup`.

![The temporary 3D impostor preview and bake controls in the Impostor Baker](docs/impostor-preview.jpg)

## Try it

To try the standalone demo instead of installing into your project:

1. Clone or download this repository and open the project root in Unity Hub with **Unity 6.3**. The project was verified with **6000.3.9f1**, **URP 17.3.0**, and **Windows x64 / Direct3D 11**.
2. In the editor, choose **Tools → Impostor → Create verification scene**. It builds a procedural test prop and its impostors; you don't need to import any models or textures.
3. Enter **Play Mode** and watch the camera orbit. Compare the original mesh, the Lit and Unlit variants, and how they transition to impostors at a distance.

Unity saves the generated scene and assets in a local `Assets/ImpostorVerification*` folder. These files are reproducible and ignored by Git.

## Bake a prop

![Bake flow: a static mesh becomes a set of view atlases and then a camera-facing last LOD prefab.](docs/bake-flow.svg)

1. Select the prop's root in the scene Hierarchy and open **Tools → Impostor → Bake Impostor**. No component is required. Check the renderer list: if the root has an `LODGroup`, the baker captures only **LOD0**.
2. Start with **Medium (balanced)**, a **1024 px** atlas and **8 views per axis** (64 captures). Use **Low Quality** to reduce texture memory, **High Quality** for more views and detail, or edit both settings directly. With Scene View **Gizmos** enabled, the dots show where capture happens. Use **View to highlight** to see one camera's direction and framing, and expand **Preview highlighted view** to see its captured albedo and coverage without writing any assets. Leave **Upper hemisphere only** off unless the object is never seen from below.
3. Click **Generate Preview**, then drag to orbit and scroll to zoom. The preview uses a temporary **512 px** atlas and separate lighting. Check the silhouette and transitions here, not final sharpness or scene shadows. More views at the same atlas size leave fewer texels per view.
4. Choose a folder under `Assets` and click **Bake Impostor**. Unity creates a new prefab, mesh and material, plus albedo/coverage and normal/depth atlases. Mixed Lit/Unlit props also get a lighting mask. Click **Show Prefab in Project** to locate the result without changing the source selection.

**Estimated atlas memory** covers the final textures, not the preview or bake buffers. After a bake, **Saved PNG size** shows the actual disk size of the atlas files for that result.

To use the result, put the prefab under the same root with identity local transform. Keep the original renderers in the nearer levels of the `LODGroup` and assign the impostor's **MeshRenderer** to the last one. Try a **20%** screen-height threshold for the impostor and **2%** for culling, then adjust in Game view. Existing objects with the `Impostor` component can still bake from their inspector.

The tool bakes assets; **you choose where the LOD switches**. Judge the result at that distance, not with the camera pressed against the impostor.

## Compatibility

- **Renderer:** URP **Forward** only. Forward+, Deferred, HDRP, and the Built-in pipeline are not supported. Baking needs a graphics device; don't use `-nographics`.
- **Meshes:** static `MeshRenderer` + `MeshFilter` only. No skinned meshes, nested `LODGroup`s, or `MaterialPropertyBlock` overrides.
- **Materials:** opaque **URP/Lit**, **URP/Simple Lit**, and **URP/Unlit** with depth writes enabled. Alpha clipping and mixed material slots are supported. Transparent materials are not.
- **Lighting:** Lit surfaces respond to scene lights, but the bake doesn't preserve per-pixel metallic, smoothness, AO, or emission. Simple Lit highlights can differ. Unlit regions stay unlit and don't cast shadows; a mixed impostor can't cast a shadow from Lit geometry hidden behind an Unlit surface in the sampled view.

Atlases use bilinear filtering without mipmaps. If you're coming from the original prototype, re-bake your props to get the current prefab and atlas format.

## Development

- Run `ImpostorBakeTests`, `ImpostorLightingTests`, and `ImpostorEditorWorkflowTests` in the Unity Test Runner under **Edit Mode**, with a GPU.
- To run the package tests in a Git consumer project, install **Test Framework** and add `"com.ulyssesalv.impostor"` to the project manifest's top-level `testables` array. Normal package use does not require this.
- The [roadmap](roadmap.md) covers follow-up work such as in-scene comparison and Prefab Mode.

<details>
<summary>Build the demo player on Windows</summary>

Run the editor executable from your Unity installation (with Windows build support installed):

```text
Unity.exe -batchmode -force-d3d11 -projectPath "<project-folder>" -executeMethod ImpostorPlugin.Tests.ImpostorVerification.BuildWindows -quit
```

The Windows x64 player is generated under `Build/ImpostorVerification/`.

</details>

## Credits

Based on [Abdns/ImpostorSystem_Unity](https://github.com/Abdns/ImpostorSystem_Unity), starting from commit `6dc0089`. Distributed under the [MIT License](Packages/com.ulyssesalv.impostor/LICENSE.md). See the [package changelog](Packages/com.ulyssesalv.impostor/CHANGELOG.md) for release notes.
