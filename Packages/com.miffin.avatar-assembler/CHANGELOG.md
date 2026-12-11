# Changelog

## 0.1.0

- Package skeleton with Core, Modular Avatar and VRChat editor assemblies.
- Preferences page with configurable library root (default `\\192.168.50.240\vrchat`), output folder and base body list.
- Library scan of `.unitypackage` and `.zip` files with type and base guessing, editable and kept across rescans.
- On-demand import: copies from the library to a local cache, reads the package's prefab list, imports it.
- `AvatarRecipe` asset with JSON export and import.
- Avatar Assembler window: library browser, recipe editor with drag and drop, per-target Generate.
- PC VRChat target: builds `<Name>_PC_VRC.unity`, runs Modular Avatar Setup Outfit on outfits, shows a pre-upload checklist.
