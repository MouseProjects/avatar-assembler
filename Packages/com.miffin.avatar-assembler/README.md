# Avatar Assembler (com.miffin.avatar-assembler)

Unity editor tool that turns Booth packages into finished avatars.

1. **Library**: point it at the folder or network share that holds your downloads
   (default `\\192.168.50.240\vrchat`) and press **Scan library**. Every `.unitypackage`
   and `.zip` is listed with a guessed type (base, outfit, hair, accessory, texture, shader,
   tool) and the base bodies it seems made for. Fix any wrong guess from the list; your fixes
   survive rescans.
2. **Recipe**: an `AvatarRecipe` asset holds one base plus outfits and accessories and the
   targets you want. Packages are copied from the share and imported only when you use them.
3. **Targets**: each ticked target is generated into its own scene next to the recipe,
   e.g. `Assets/Avatars/Manuka/Manuka_PC_VRC.unity`.

| Target | Status |
| --- | --- |
| PC VRChat | Milestone 1 (this version) |
| Quest / Android VRChat | Milestone 2: VRCQuestTools + AAO Avatar Optimizer |
| VRM | Milestone 3: UniVRM |
| ChilloutVR | Milestone 4: separate ChilloutVR project, same recipe file |

Open it from **Tools > Avatar Assembler > Open Assembler**. Settings are under
**Edit > Preferences > Avatar Assembler** and are stored per user, so every Unity project on the
machine uses the same library and the same type corrections.

## Assemblies

| Assembly | Compiles when |
| --- | --- |
| `Miffin.AvatarAssembler.Editor` (Core) | Always. No SDK dependencies. |
| `Miffin.AvatarAssembler.ModularAvatar.Editor` | Modular Avatar 1.12+ is installed |
| `Miffin.AvatarAssembler.VRChat.Editor` | VRChat Avatars SDK 3.7+ is installed |

New targets implement `IAvatarTarget`; new ways of attaching parts implement `IPartAttacher`.
Both are discovered automatically.
