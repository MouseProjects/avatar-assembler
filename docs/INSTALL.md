# Installing Miffin's Avatar Mouseembler

This guide takes you from a fresh Windows PC to your first avatar uploaded to VRChat.
Setup takes about 10 minutes of your time, plus download time for Unity (several GB).

## What you need

- Windows 10 or 11, 64-bit.
- About 15 GB of free disk space for Unity, plus room for your projects (each avatar project is 2 to 10 GB).
- An internet connection for the first setup and for each new project (packages are downloaded and kept for reuse).
- A free **Unity account** (<https://id.unity.com>). Unity needs it for its free Personal licence.
- A **VRChat account** that can upload avatars. New accounts need to reach the "New User" trust rank first.
- Your avatar packages: the base avatar and its outfits as `.unitypackage` or `.zip` files, in one folder
  (subfolders are fine). Shader packages such as Poiyomi or lilToon if your avatar uses them.

You do **not** need ALCOM or the VRChat Creator Companion.

## 1. Install Mouseembler

1. Open [Releases](https://github.com/MouseProjects/avatar-assembler/releases) and download the newest
   `MouseemblerSetup-x.y.z.exe`.
2. Run it. Windows SmartScreen may say "Windows protected your PC", because the installer is not code-signed.
   Click **More info**, then **Run anyway**.
3. In the installer:
   - Tick **Add a shortcut to the desktop** if you want one.
   - Leave **Check for new versions automatically** ticked if you want to be told about updates.
4. Click **Install**. No administrator rights are needed. Mouseembler installs for your Windows user into
   `%LOCALAPPDATA%\Programs\Mouseembler`.

Afterwards you can find it by typing **Mouseembler** in the Windows search or Start menu.

## 2. First-start setup

The first time Mouseembler starts, a setup window walks you through five steps.

1. **Welcome.** What you need (see above).
2. **Platforms.** VRChat PC is always on. Tick **VRChat Quest / Android** if you also make Quest avatars: Unity's
   Android support (about 3 GB extra) is installed with Unity. ChilloutVR comes in a later version.
3. **Unity.** Mouseembler looks for Unity **2022.3.22f1**, the version VRChat uses.
   - **Found:** nothing to do.
   - **Not found but you have it:** click **Browse…** and pick its `Unity.exe`, usually in
     `C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe`.
   - **Not installed:** click **Install Unity automatically**. Mouseembler downloads Unity Hub if needed
     (Windows asks for permission once; click **Yes**) and then installs Unity 2022.3.22f1 through it.
     The status line shows progress. This can take 20 to 60 minutes.
   - Then do the **Unity licence** step below before your first build.
4. **Folders.** Where new Unity projects go (pick a drive with plenty of space), paid shader packages you own (Poiyomi Toon and lilToon are built in), the default shader for new projects, and whether to also add new projects to the VRChat Creator Companion / ALCOM project list
   (close the VCC / ALCOM while building so it picks the project up when it next opens). All can be changed later in Settings.
5. **Updates.** Whether to check for new versions when Mouseembler starts.

Click **Finish**. You can run the setup again any time from **Settings > Run setup again**.

### The Unity licence (needed once)

Unity will not run without a licence, and Mouseembler runs Unity in the background, so do this once before
your first build:

1. Click **Open Unity Hub to sign in** in the setup (or **Settings > Open Unity Hub**).
2. Sign in with your Unity account, or create one.
3. If Unity Hub asks about a licence, choose **Get a free Personal licence**. Otherwise open the cog
   (**Preferences**) > **Licenses** > **Add** > **Get a free personal license**.
4. Close Unity Hub. The Unity line in Mouseembler's setup or Settings now says **Licence found**.

If a build stops with "Unity has no active licence", repeat these steps. Unity sometimes asks you to sign in
again after a few months.

## 3. Build your first avatar

1. In the main window, click **Browse…** next to **Avatar assets folder** and pick the folder with your
   avatar's packages.
2. Check the **Project name** (it is made from the folder name).
3. Pick the **Shader**: Poiyomi Toon or lilToon (both free, downloaded for you), **Poiyomi Pro**, or another
   paid shader you added in Settings. Poiyomi Pro is paid and not included: Mouseembler asks for the folder with your
   own Poiyomi Pro .unitypackage (extract it first if it came in a .zip). Every material is converted to it. After the first build the shader is locked (red padlock); click the
   padlock to change it. Mouseembler warns that two shaders in one project can cause errors and offers to remove the old
   one first, which is recommended.
   **Look** puts one of the shader's own presets on the avatar, for example Anime for lilToon or QuickCel for Poiyomi.
   Leave it on **As the creators made it** to change nothing. You can pick another look on any later build.
   Outlines always show in the Full scene. Excellent and Good pack materials together, and so can Medium and Poor; packed
   scenes get the look's shading but no outlines. A material
   that is locked in Poiyomi keeps its own look, and so does one that a menu toggle swaps in.
4. Optional:
   - **Outfit for the Excellent and Good scenes**: the outfit those scenes wear, or **All outfits** for a folder
     per outfit with every rank.
   - **Marshmallow chest physics**: needs your own copy of [Marshmallow PB](https://booth.pm/ja/items/4511536) (paid).
     The first time you tick it, pick the file you downloaded or the folder it is in; pick the folder if you also have the
     additional preset packs. Goes in the Poor and Full scenes only, because it uses 18 PhysBones. Without a preset for
     your avatar it is fitted automatically, so try it in Play mode before uploading. The avatar needs left and right breast
     bones; one without them (Karin, for example) is built without it and the report says so. Marshmallow PB's licence does not
     allow selling or sharing an avatar with it inside.
   - **Set up face and eye tracking**: only does something if the avatar has face tracking blendshapes.
   - **Limit texture sizes** (on by default): main textures at most 1024, normal maps, masks and alpha maps at most 256.
4. **Performance ranks**: tick the ranks you want a scene for (Excellent, Good, Medium, Poor, Full). Ranked scenes
   drop whatever they need to reach that rank and hold the finished avatar, so the VRChat SDK panel shows the real rank.
   - **Combined outfits**: tick 2 or 3 outfits to put on one avatar, and the rank to aim for.
5. Click **Build avatar project**. The progress bar and the line under it show what is happening. A first
   build takes 10 to 40 minutes depending on the avatar; Unity runs hidden in the background.
6. When it finishes, the bar shows **Opening the project in Unity…** until Unity's window appears.

## 4. Upload to VRChat

1. In Unity, open a scene from the avatar's folder. The names end in the rank, for example `Karin_PC_Good`.
2. Open **VRChat SDK > Show Control Panel** and log in with your VRChat account (and its two-factor code
   if you use one).
3. On the **Builder** tab, select the avatar, give it a name and a thumbnail, tick the copyright box and click
   **Build and Publish**.

The report at `<project>\AvatarAssembler\report.txt` lists the rank each scene actually reached.

## VRM files (VSeeFace, AI companion app)

Tick **VSeeFace** and/or **AI companion app** in the **VRM export** section before you build. The build then also
makes one `.vrm` for the base in its own clothes and one for each outfit, in `<project>\VRM Exports\<avatar>\`,
for example `ChristmasCoat - VSeeFace.vrm`. Load that file in the app. VRM files can't switch outfits from a menu,
so pick the file of the outfit you want.

Each look also has a scene in `<avatar>/<outfit>/VRM/`. To change an expression, open that scene, edit the clips in
its `Expressions` folder, then export again from the **VRM0** menu (**Export VRM 0.x...**). VRM 1.0 apps read VRM 0.x files too.

The VRM's licence fields say the avatar is for your own use only, as Booth assets require. Don't share the files.

## Settings

Open **Settings** at the top right of the main window. Changes are saved as you make them.

- **Appearance**: Same as Windows, Light or Dark.
- **Updates**: tick to check for new versions automatically, or click **Check now**.
- **Unity**: the Unity.exe in use, **Browse…**, **Find again**, **Install Unity** and **Open Unity Hub**.
- **Projects folder**, and whether new projects are added to the **VRChat Creator Companion / ALCOM** project list.
- **Paid / extra shaders**: .unitypackage files of other shaders you bought (Poiyomi Pro has its own entry in the Shader box). They then appear in the Shader box on the main window.
- **Package versions**: leave on **Newest compatible** (recommended) or pick a specific VRChat SDK, Modular Avatar,
  AAO or Meshia version, for example to stay on one you know works.
- **Platforms**, and **Run setup again**.
- **Blender**: ranked scenes are reduced with Blender, in the background. Turn it off here, or pick a blender.exe. Left empty,
  the Blender on your PC is used (5.2 or newer); without one, the first build downloads it from blender.org (about 400 MB).
- **Marshmallow PB**: where your copy is.
- **VRM export**: the author name written into VRM files, and the VRM version the AI companion app reads
  (VRM 1.0 by default, or 0.x for older apps).

## Updates

With automatic checks on, Mouseembler looks at GitHub Releases when it starts. If there is a newer version it
shows what changed and asks: **Yes** downloads and installs it and restarts Mouseembler, **No** skips that
version, **Cancel** asks again next time. Projects you already made are not changed by an update, because each
project keeps its own copy of the Mouseembler Unity package.

## Uninstall

Windows **Settings > Apps > Installed apps > Miffin's Avatar Mouseembler > Uninstall**. Your projects, settings
(`%APPDATA%\Mouseembler`) and downloaded packages (`%LOCALAPPDATA%\Mouseembler`) are kept; delete those folders
by hand if you want them gone.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| "Unity 2022.3.22f1 was not found" | Settings > Unity: **Browse…** to its Unity.exe, or **Install Unity**. Other Unity versions do not work with VRChat. |
| Build stops with a licence message | Do the Unity licence steps above. |
| "Could not download the … package list" | Check your internet connection. After one successful build, the saved package lists are used when offline. |
| Install Unity seems stuck | Unity is several GB. The status line updates as Unity Hub reports progress. Its log is `%LOCALAPPDATA%\Mouseembler\unity-install.log`. |
| A scene did not reach the rank | VRChat counts every mesh and material, including hidden outfits. The report says what is over the limit. |
| "Blender could not reduce this scene" | The build carries on and Meshia reduces the scene inside Unity. The reason is in the same line and in `<project>\Logs\avatar-assembler-generate.log`. |
| Windows SmartScreen blocks the installer | Click **More info > Run anyway**. |
| Something else failed | The log in the main window says why. Unity's own logs are in `<project>\Logs`. |
