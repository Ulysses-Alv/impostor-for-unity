# Impostor for Unity

Keep the original mesh up close. **Bake a static prop into a camera-facing prefab for its last LOD** when it gets small on screen. The baker captures the prop from multiple angles, so the impostor can change its view as the camera moves instead of showing the same flat image from every side.

**0.1 · Unity 6.3 · URP 17.3 · Forward**

This is a Unity project you can open and try, not a UPM package yet.

![Bake flow: a static mesh becomes a set of view atlases and then a camera-facing last LOD prefab.](docs/bake-flow.svg)

[Try the demo](#try-it) · [Bake a prop](#bake-a-prop) · [Check compatibility](#compatibility) · [Read the roadmap](roadmap.md)

## Try it

1. Clone or download this repository and open the project root in Unity Hub with **Unity 6.3**. The project was verified with **6000.3.9f1**, **URP 17.3.0**, and **Windows x64 / Direct3D 11**.
2. In the editor, choose **Tools → Impostor → Create verification scene**. It builds a procedural test prop and its impostors; you don't need to import any models or textures.
3. Enter **Play Mode** and watch the camera orbit. Compare the original mesh, the Lit and Unlit variants, and how they transition to impostors at a distance.

Unity saves the generated scene and assets in a local `Assets/ImpostorVerification*` folder. These files are reproducible and ignored by Git.

## Bake a prop

1. Add the **Impostor** component to the prop's root. The baker uses active, enabled static `MeshRenderer`s. If the root already has an `LODGroup`, it captures only **LOD 0**.
2. Start with **1024** atlas resolution and **8 frames per axis** (64 views). Leave **Hemisphere** off for full-sphere coverage. Turn it on only if the camera won't need to see the prop from below.
3. Click **Bake Impostor** and pick a folder under `Assets`. Unity creates a new prefab, mesh and material, plus albedo/coverage and normal/depth atlases. Mixed Lit/Unlit props also get a lighting mask. The source prop and previous bakes stay unchanged.
4. Put the generated prefab under the same root with local position and rotation set to zero and scale set to one. Create an `LODGroup` if needed: keep the original renderers in the nearer levels and assign the impostor's **MeshRenderer** to the last one. Try a **20%** screen-height threshold for the impostor and **2%** for culling, then adjust the transition in Game view.

The tool bakes assets; **you choose where the LOD switches**. Judge the result at that distance, not with the camera pressed against the impostor.

## Compatibility

- **Renderer:** URP **Forward** only. Forward+, Deferred, HDRP, and the Built-in pipeline are not supported in 0.1. Baking needs a graphics device; don't use `-nographics`.
- **Meshes:** static `MeshRenderer` + `MeshFilter` only. No skinned meshes, nested `LODGroup`s, or `MaterialPropertyBlock` overrides.
- **Materials:** opaque **URP/Lit**, **URP/Simple Lit**, and **URP/Unlit** with depth writes enabled. Alpha clipping and mixed material slots are supported. Transparent materials are not.
- **Lighting:** Lit surfaces respond to scene lights, but the bake doesn't preserve per-pixel metallic, smoothness, AO, or emission. Simple Lit highlights can differ. Unlit regions stay unlit and don't cast shadows; a mixed impostor can't cast a shadow from Lit geometry hidden behind an Unlit surface in the sampled view.

Atlases use bilinear filtering without mipmaps. If you're coming from the original prototype, re-bake your props to get the current prefab and atlas format.

## Development

- Run `ImpostorBakeTests` and `ImpostorLightingTests` in the Unity Test Runner under **Edit Mode**, with a GPU. The 0.1 baseline passed **18 tests**, including capture bounds, alpha clipping, lighting, and prefab persistence.
- The [roadmap](roadmap.md) covers what's next: baking from a dedicated editor window, in-scene previews, and UPM packaging.

<details>
<summary>Build the demo player on Windows</summary>

Run the editor executable from your Unity installation (with Windows build support installed):

```text
Unity.exe -batchmode -force-d3d11 -projectPath "<project-folder>" -executeMethod ImpostorPlugin.Tests.ImpostorVerification.BuildWindows -quit
```

The Windows x64 player is generated under `Build/ImpostorVerification/`.

</details>

## Credits and license

Based on [Abdns/ImpostorSystem_Unity](https://github.com/Abdns/ImpostorSystem_Unity), starting from commit `6dc0089`. Its README declares MIT, but that revision does not contain the `LICENSE` file it references. The applicable license notice and redistribution terms still need to be confirmed.
