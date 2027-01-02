# Changelog

Every version of Miffin's Avatar Mouseembler. Each one is also listed under
[Releases](https://github.com/MouseProjects/avatar-assembler/releases) with its own Setup .exe.

## [Unreleased]

### Added
- **Extra parts** (new section under Outfits). Ears, tails, hair, horns, wings and other add-ons can come from any
  number of other folders or single files, not only the avatar folder. Mouseembler recognises what each package is from
  its name (English and Japanese); the type can be corrected in the list. For each one you tick, choose:
  - **Side by side**: worn next to what the avatar already has, with its own menu toggle.
  - **Replace the avatar's own**: the avatar's own ears, tail and so on are taken off in the generated scenes. Parts that
    are separate objects are left out, and parts modelled into another mesh are removed from a copy of it, only ever as
    whole pieces so no hole is left. If they are joined to the body they stay, and the report says so. The imported
    avatar is never changed.
  - **Full scene only**: a menu toggle in the Full scene, as accessories worked before.
- The first two go in every ticked rank. When a rank runs out of triangles, side by side parts count as props and are
  left out first; replacement parts count as the avatar itself.
- Ears, tails, wings and glasses without a full armature now follow the head, chest or hips. One not made for the avatar
  is fitted to it: standing ears go on top of its head, glasses in front of its eyes at the width of its face, and a tail starts
  at its back. The report says what was moved and asks you to check it.
- The report names an outfit's solid pieces that an extra part runs through, such as a stuffed toy on the back.
- From a set (ears with a tail and bows, for example) only what you picked is used.
- **Shader looks.** Next to the shader there is now a **Look**. The looks are the presets the shader's own authors ship
  with it: Anime, Illustration, Soft with outlines and Standard for lilToon; lilToon style, QuickToon, QuickCel and
  QuickFlat for Poiyomi Toon and Pro. The default is **As the creators made it**, which changes nothing.
  - A look goes on copies of each scene's materials (`Materials_Look`), never on the imported ones, so it can be
    changed on any later build without unlocking the shader.
  - A few preset effects that looked wrong on a whole avatar are left out: Poiyomi's received shadows, second rim light,
    clear coat, stylised highlight, back face tint and screen space AO.
  - Outlines show in the Full scene. Ranks that pack materials together (Excellent and Good, and often Medium and Poor)
    get the look's shading without them. Meshes that are scaled up in the scene, such as some ears and tails, get
    thinner lines to match.
  - Textures, tints, normal maps, emission and transparency are kept. Eyes, brows, lashes and the mouth are left alone.
- **Poiyomi Pro** has its own entry in the Shader list. It is a paid shader and is not included: picking it asks for the
  folder with your own copy, and the newest Poiyomi Pro .unitypackage in that folder is used. A Pro package that was
  already in Settings is moved over by itself.
- **Blender reduces the ranked scenes.** Build avatar now runs Blender by itself, in the background, to bring the avatar
  down to each rank's triangle limit. There is nothing to do in Blender. Seams are welded before reducing, faces and
  hands keep more detail, the neck and other places where two meshes meet stay lined up, and every mesh is checked for
  holes, vanished pieces and shifted trims against the original. Spots that go wrong are kept as they were. If the limit
  can't be reached without a hole, the scene stays over it and the report says so.
  Props are still cut first, and the imported avatar is still never changed.
- Feet and stockings are kept just under the shoes that cover them, so they don't poke through.
- Skin that clothes delete anyway, such as feet in shoes, is taken out before reducing, so its triangles go to visible parts.
- Bits of skin left behind inside closed shoes by that are removed too. Toes in open shoes stay.
- Small bows, straps and badges no longer leave holes in the skin around them: skin under clothes goes only where it can't be seen past their edge, and never on the face.
- Stockings, underwear and other tight clothes that the menu can switch sit a little further from the skin in ranked scenes, so it doesn't show through them.
- Parts made at another scale, such as 100 times larger, are measured at their real size when Blender reduces them.
- Hair strands no longer turn into dark streaks: large triangles in hair are also checked for how they catch the light.
- Thin lines and marks on a face, such as a drawn mouth line, are kept in every rank.
- The points that open the mouth and close the eyes furthest stay exactly where they were, at every rank.
- A Blender on the PC is used when it is 5.2 or newer. Without one, the build downloads Blender once from blender.org
  (about 400 MB, kept in `%LOCALAPPDATA%\Mouseembler`). If Blender can't be used, Meshia reduces the scene as before.
- **Settings > Blender**: turn it off, or pick a blender.exe.
- **Marshmallow chest physics** (tick box in the Outfits section), using your own copy of
  [Marshmallow PB](https://booth.pm/ja/items/4511536), a paid asset by wataameya. The first tick asks for the file or
  folder and remembers it (change it in Settings > Marshmallow PB); a button opens the Booth page if you don't have it.
  Nothing from Marshmallow PB is included in Mouseembler.
  It also finds the chest bones of a replaced body that keeps its own skeleton until upload (VRCFury Armature Link).
  - Build Avatar imports it with its additional preset packs and sets it up: with the avatar's own preset when there is
    one (Kaguya, for example), otherwise fitted to the breast bones and chest mesh. An avatar
    without breast bones (Karin, for example) can't use it; the build report says so.
  - It replaces the chest PhysBones of the avatar and its outfits in that scene only.
  - It uses 18 PhysBones, so it goes in the **Poor** and **Full** scenes. Excellent, Good and Medium scenes keep the
    avatar's own chest PhysBones. PC VRChat only; VRM files are not affected.

### Fixed
- Ranked scenes no longer keep a menu toggle for an accessory that was left out of them.
- **Magenta outfits.** When a creator ships an outfit's materials or textures as a separate package, that package is now
  found in the avatar folder (for an extra part from elsewhere: in that part's own folder) and imported with it. Packages with only PSD files are left out.
- The build report now warns when a mesh still has no material, and names it.
- **Files added to Extra parts keep their tick** after Mouseembler is closed and opened again.
- An added folder with no usable parts says why in the list, for example that a .7z has to be unpacked first. A zip and
  the package unpacked from it are listed once, also when their names differ.
- The window shows the Unity version, the VRM and the Blender texts in full, dark mode has dark scroll bars, and buttons
  that are switched off can be read but no longer look usable.
- **Extra parts left out without a word** when the avatar folder also holds a body add-on that looks like a second avatar.
  They now go on the real avatar, and the report names every extra part that could not be used, with the reason.
- **The avatar's own clothes showing under an outfit** when they sit in a group, like Kaguya's school outfit. They are
  now taken off, or switched in the Outfits menu, like single pieces were before. Its underwear (Bra, Pants)
  stays on as part of the body, except under an outfit that brings its own.
- Ears and tails whose file name says in Japanese which avatar they are made for are no longer mistaken for outfits.
- Plain-coloured clothes (black stockings, for example) in ranked scenes no longer turn see-through from a distance:
  tiny textures get a proper place in the texture atlas, with a border around every texture.
- Building only some ranks no longer makes the other ranks' textures blurry. Scenes that already look blurry are right
  again after building them once more.
- Props left out of a ranked scene no longer count towards its triangles, so the avatar isn't reduced more than needed.
- Rank measurements no longer count objects tagged EditorOnly, which the upload leaves out.

## [1.6.1] - 2026-12-16

### Changed
- **VRM export matched to the AI companion app** (three-vrm 3, which reads VRM 1.0 and 0.x). VRM files now also
  carry a **surprised** expression (the app plays it when a character is picked up or falls), and the calm
  "relaxed" expression is found from names like relax or calm too. Emotion shapes with a group prefix, such as
  `face_smile`, are recognised as well. VSeeFace shows Surprised as a custom expression.

## [1.6.0] - 2026-12-16

### Added
- **VRM export** (new section under Performance ranks). Tick **VSeeFace** and/or **AI companion app** and the build
  also makes a `.vrm` for the base in its own clothes and for each outfit. VRM apps have no menus, so each outfit is
  its own file, saved in `<project>\VRM Exports\<avatar>\`. Each look also gets its own Unity scene
  (`<avatar>/<outfit>/VRM/`) for checking or re-exporting with UniVRM.
  - VSeeFace gets VRM 0.x (the only version it reads), with perfect sync clips when the face has the ARKit shapes.
  - The AI companion app gets VRM 1.0 by default; switch it to 0.x in Settings > VRM export.
  - Materials are copied to MToon (VRM's toon shader) with their textures, colours, shadow tint, normal maps,
    emission, cutout or transparency and culling. The original Poiyomi / lilToon materials are not changed.
  - Visemes and blink come from the avatar's VRChat lip sync and eyelid settings; Joy, Angry, Sorrow and Fun are
    matched by blend shape name (English and Japanese). PhysBones become VRM spring bones, their colliders VRM
    colliders. Eyes follow with the eye bones; first person view comes from the VRChat view position.
  - The VRM's licence says personal use by the author only, no redistribution, as Booth assets require. The author
    name is set in Settings > VRM export.
  - UniVRM (newest release, from the VRM Consortium's GitHub) is added to the project only when a VRM box is ticked.

### Fixed
- Projects on a network drive: a brief network error while Mouseembler read Unity's log no longer stops the build
  (Unity used to carry on alone in the background).
- A package that fails to import (for example "Failed to copy package file" on a network drive) is tried up to two
  more times, so the avatar no longer ends up missing a material such as its body.

## [1.5.2] - 2026-12-15

### Changed
- **"Aim for rank" is gone.** Combined outfits now get a scene for each ticked performance rank. The note that hidden
  outfits still count (so a combined scene may fall a little short of its rank) now sits under the rank tick boxes and
  shows when 2 or more outfits are combined.
- **No Windows blue left.** Dropdown lists highlight in purple with a yellow marker, and tick boxes and option dots are
  purple with a yellow tick, in light and dark.
## [1.5.1] - 2026-12-14

### Changed
- **The avatar and its clothes always keep the best quality; props take the cut.** Props (bags, letters, stickers,
  pets, hand-held items and accessory packages) are reduced first. If that isn't enough, the biggest props are left
  out of that rank's scene. Only what is still over comes off the avatar and clothes, evenly, and they keep their
  shape (tails, hair and sleeves stay round). Ranked scenes only; Full keeps everything.
- Reduction aims a little under the limit, so ranks are reached even where edges are kept.
- Kaguya: Excellent scene 31,093 triangles (Excellent), Good scene 64,378 (Good).

## [1.5.0] - 2026-12-14

### Added
- **Performance ranks section** under Outfits: a tick box for each rank (Excellent, Good, Medium, Poor, Full). Only the
  ticked scenes are built. The choice is remembered.

### Changed
- **New look, from the icon.** Dark purple header and main buttons, a yellow highlight down each section and under its
  title, and the icon in a lavender frame. Light, dark and "Same as Windows" all use it. The installer images match.
- **No more skin showing through clothes.** The "holes" in reduced meshes were the body poking through tights once
  both were reduced. In ranked scenes the body is now fixed up on a copy: triangles under opaque clothes that are
  always worn are removed, and under clothes a menu can take off (or cutout clothes) the body is tucked a few
  millimetres inward, so nothing is missing when they come off. Hair, ears and tails never hide the body.
- **Safer polygon reduction.** The body, face and tight clothes keep their open edges and curves and at least half
  their triangles where the rank allows; collapses that would flip a face are refused. Hair, tails, props and loose
  clothes take the rest of the cut.
## [1.4.0] - 2026-12-14

### Changed
- **Ranked scenes now hold the finished avatar.** The VRChat SDK panel rates the scene as it is, before the upload
  build runs, so it showed Very Poor even when the upload would rate Excellent. Excellent, Good, Medium and Poor
  scenes now run the upload build once (Modular Avatar, AAO, Meshia) and keep the result, with its meshes and
  animators in a `Baked_<scene>` folder next to the scene. The SDK panel now shows the real rank. The Full scene
  is not baked and stays editable.
- **Ranks drop whatever it takes.** A third bone pass merges bones moved by PhysBones or constraints (tips first)
  when a scene is still over the limit, removing those PhysBones and constraints in that scene only. Single-outfit
  ranks leave out hidden toggle meshes when they would go over the skinned mesh limit.
- Kaguya now measures Excellent in the Excellent scene and Good in the Good scene, as the SDK sees them.

### Checked
- Every change is made on the scene's own copy of the avatar or written as new files in that rank's folders. A
  file-by-file comparison of all 5,324 imported files before and after a full rebuild found none changed.
## [1.3.2] - 2026-12-11

### Changed
- **Bone budget, two passes.** Pass 1 merges every bone nothing moves (no PhysBone, no animation), which looks
  exactly the same. If a ranked scene is still over its bone limit, pass 2 also merges bones that animations only
  pose (for example tails in facial expressions), furthest from the root first, and those poses are dropped in that
  scene only. Humanoid, PhysBone and toggled (scale or on/off) bones are never merged. Works for any avatar.
  Kaguya's Good scene now measures Good (143 bones), and Excellent drops from 148 to 79 bones.
## [1.3.1] - 2026-12-11

### Added
- **Bone budget per rank**: when a ranked scene has more bones than the rank allows, bones are merged into their
  parents at upload with AAO Merge Bone, which moves their weights onto the parent so the mesh still deforms.
  Only the ranked scenes; the Full scene keeps every bone. Never merged: humanoid bones (full body, finger and eye
  tracking) and their parents, bones PhysBones still move, bones animations move (expressions, toggles), bones that
  constraints, contacts or Modular Avatar point at, and outfit bones that Modular Avatar joins onto the body.
## [1.3.0] - 2026-12-11

### Added
- **Effects budget per rank**: particle systems (and the total particle count), lights, physics colliders, rigidbodies,
  audio sources, cloth, trail and line renderers are trimmed to each VRChat rank's limits. Kaguya's AFK fire particles
  alone made every rank Very Poor. The Full scene keeps everything.
- **Texture size limits** (tickbox on the main window, on by default): main colour textures at most 1024, normal maps,
  masks, alpha maps and every other texture at most 256. Only ever made smaller, through the import settings.
- Medium and Poor now merge meshes and atlas textures when the avatar has more meshes or material slots than the rank allows.
- The report now also lists any other VRChat stat (particles, lights, audio, colliders...) rated worse than Good.
## [1.2.1] - 2026-12-11

### Fixed
- Updating while Mouseembler was open could fail (the window kept its icon file open). The installer now closes
  Mouseembler first, and the window no longer holds its files open.

## [1.2.0] - 2026-12-11

### Added
- **One shader per project**, picked in a new Shader box on the main window (between Avatar and Outfits):
  Poiyomi Toon (free) or lilToon (free), both downloaded automatically, or a paid shader you added in Settings
  (such as Poiyomi Pro). Every material in the project, including the outfits' materials for other shaders, is
  converted to it. Shader packages found in the avatar folder are no longer imported alongside it.
- **Shader lock**: after a project's first build its shader is locked (red padlock). Clicking the padlock warns that
  more than one shader can cause errors and offers to remove the old shader first; if you do, the old shader is
  deleted from the project and every material is converted to the new one on the next build.
- Default shader for new projects in the first-start setup.
- Packages without a prefab now use their FBX model. A package that looked like a base but has no avatar in it
  (for example an add-on body part) is put on the avatar as a menu toggle instead of being skipped. Adult add-ons
  (R18 / NSFW) start switched off.
## [1.1.1] - 2026-12-11

### Fixed
- The Settings button at the top right of the main window was pushed off screen. It now shows in the header.

## [1.1.0] - 2026-12-11

### Added
- Settings > Package versions: pick a specific version of the VRChat SDK, Modular Avatar, AAO Avatar Optimizer
  or Meshia. The default stays "Newest compatible", which always takes the newest version that works with Unity 2022.3.
- Option (in the first-start setup and in Settings > Projects folder) to add every new project to the VRChat
  Creator Companion / ALCOM project list. Both share one list, so this covers both. The VCC's settings file is
  backed up first (`settings.json.mouseembler-backup`).
## [1.0.0] - 2026-12-11

The first installable version, renamed from "Avatar Assembler" to **Miffin's Avatar Mouseembler**.

### Added
- Windows installer (`MouseemblerSetup-1.0.0.exe`): installs for your user only (no admin), into
  `%LOCALAPPDATA%\Programs\Mouseembler`. Adds a Start menu entry, so it shows up in Windows search,
  and an optional desktop shortcut. Uninstall from Windows Settings > Apps.
- First-start setup: pick platforms (VRChat PC, VRChat Quest/Android), find Unity 2022.3.22f1 or pick
  Unity.exe yourself, or install Unity Hub and Unity (with Android support for Quest) automatically;
  a reminder to sign in to Unity Hub for the free Personal licence; projects folder, shaders and update opt-in.
- Settings window: theme (Same as Windows, Light, Dark), automatic update checks, Unity, projects
  folder, shaders and platforms. Changes save straight away.
- Update check against GitHub Releases on start (when turned on), with install / skip this version.
- "Opening Unity" indicator after a build, with a moving bar until the Unity window is ready.
- New flat, boxy look with the Mouseembler icon.

### Changed
- The VRChat SDK, Modular Avatar, NDMF, AAO Avatar Optimizer and Meshia are now downloaded from their
  own package repositories (the same ones ALCOM and the VCC use). ALCOM and the VCC are no longer needed.
- New projects no longer need the VCC's avatar template. VRChat's layers are set up automatically.
- The Mouseembler Unity package is copied into each project instead of linked, so updating the app
  never changes a project that is already made.
- Unity, the projects folder and shaders moved from the main window to Settings. The avatar folder stays
  on the main window.

## Earlier development (0.x, 2026-12-11, before installable releases)
- Fixed outfit body blendshapes (for example Karin's `kisekae_*` shapes) staying set for the base's own clothes.
- Unity opens reliably after a build.
- Pick the outfit for the Excellent and Good scenes, which now really reach those ranks (AAO merges the meshes).
- "All outfits": one folder per outfit with a scene for every rank. Combined outfits: 2 or 3 on one avatar, with a target rank.
- VRChat face and eye tracking from the SDK's built-in Face Tracking.
- Follows Windows dark mode; progress bar and live step text; already imported packages are skipped.
- One-click launcher: avatar folder to a finished Unity project, one scene per VRChat performance rank.
- Automatic outfit menu and optimisation; Poiyomi fallback for missing shaders; library scanner.