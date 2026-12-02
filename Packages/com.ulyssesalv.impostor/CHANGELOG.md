# Changelog

## 1.1.0

- Add an opt-in **Disable Parallax** mode for generated impostor materials.
  It skips three atlas reads while preserving three-view blending and
  reconstructed depth. Existing bakes can toggle it without rebuilding atlases.

## 1.0.1

- Fix baker compilation on Unity 6.3 patches that lack the newer EntityId APIs.

## 1.0.0

- Install Impostor directly into a Unity 6.3 project through Package Manager.
  The package requires URP 17.3.0 and targets the Forward rendering path.
- The demo and Git installation now use the same baker, shaders and runtime.
  Baked assets stay in the consuming project's `Assets` folder.
- Runtime, editor tooling and editor tests compile into three separate
  assemblies. The runtime assembly was renamed from `ImposterSystem` to
  `ImpostorSystem.Runtime`. Consumers referencing the old assembly by name
  must update that reference. Existing asset and assembly GUIDs are preserved.
