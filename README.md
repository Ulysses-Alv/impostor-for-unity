# ImpostorSystem 0.1

Bake a static URP prop into a camera-facing impostor prefab and use it as the last LOD. This version runs inside this Unity project; it is not a UPM package.

## Quick start

1. Open the project in **Unity 6.3 with URP 17.3**, using the **Forward** Universal Renderer. The editor needs a graphics device; don't use `-nographics` for baking.
2. Add **Impostor** to the prop's root. The baker reads active, enabled `MeshRenderer`s on the root and its children. If the root has an `LODGroup`, it reads only **LOD 0**. Use opaque **URP/Lit**, **URP/Simple Lit**, or **URP/Unlit** materials with depth writes on. You can mix them on a mesh; Alpha Clipping is supported.
3. Start with **1024**, **8 frames per axis (64 views)**, and **Hemisphere off**. Full sphere captures the underside as well. Use Hemisphere only when the camera won't need views from below.
4. Click **Bake Impostor** and choose a folder under `Assets`. The output is a **prefab**, a mesh `.asset`, a `.mat`, and two PNGs (albedo + coverage, normals + depth). If you mixed illuminated and Unlit materials, the folder also includes a grayscale lighting mask. Unity selects the prefab when the bake finishes. The source and previous bakes stay unchanged.
5. Add the prefab under the source LOD root with local position and rotation zero and scale one. Assign its **MeshRenderer** to the last level of the `LODGroup` and keep the original renderers in the higher levels. Try a **20%** screen-height transition and **2%** culling, then adjust for your prop. Check the swap in Game view while moving the camera.

## Verification

- **Tools → Impostor → Create verification scene** makes a local scene with an original lamp plus Lit, mixed, and Unlit impostor LODs. Enter Play Mode to see the camera orbit, LOD transitions, and directional shadows. The generated files live in a new `Assets/ImpostorVerification*` folder.
- Run **ImpostorBakeTests** and **ImpostorLightingTests** in Edit Mode with a real GPU. They cover bounds, alpha clipping, submesh occlusion, dynamic lighting, prefab references, rebaking, and cancellation.
- For a Windows x64 D3D11 smoke build, use Unity with `-batchmode -force-d3d11 -projectPath <project> -executeMethod ImpostorPlugin.Tests.ImpostorVerification.BuildWindows -quit`. The player is written to `Build/ImpostorVerification/`.

## Limits of 0.1

- No Forward+, Deferred, skinned meshes, transparent materials, nested LOD groups, or per-renderer material overrides.
- Simple Lit uses the impostor's PBR lighting, so its highlights may differ. Unlit regions stay unlit and don't cast shadows. Mixed impostors store only the frontmost visible surface, so they can't cast shadows from Lit geometry hidden behind Unlit in the sampled view.
- The prefab does not preserve per-pixel metallic, smoothness, AO, or emission. The atlases use bilinear filtering without mipmaps to avoid mixing frames at tile boundaries.
- Re-bake old prototype output rather than reusing its material or textures. It did not save a standalone mesh or prefab and can contain clipped frames.

## Upstream and license

This project builds on [Abdns/ImpostorSystem_Unity](https://github.com/Abdns/ImpostorSystem_Unity) (baseline `6dc0089`). The upstream README declares MIT licensing, but the `LICENSE` file it links to is not present at that baseline. Confirm the applicable license notice and redistribution rights before publishing.
