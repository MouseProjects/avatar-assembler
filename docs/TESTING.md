# Testing the Blender step

`python tests/blender/test_optimize_avatar.py` (with `pip install bpy numpy`), or with an installed Blender:
`blender --background --factory-startup --python-exit-code 1 --python tests/blender/test_optimize_avatar.py`.
It reduces a made-up avatar to three sizes and checks for holes, a lined-up neck, textures, weights and blend shapes.
Add `-- face layers` (or `untouched`, `fussy`, `mixed`, `mouth`, `blink`, `ribbing`, `streak`, `hair`, `70000`, `32000`, `14000`) to run only those.

# Testing milestone 1 in Unity

I can't run Unity from where the code was written. It was compiled against Unity editor
reference assemblies with stand-ins for the VRChat SDK and Modular Avatar, so it builds, but
nothing below has been clicked through in a real editor yet.

## 1. Set up a test project

1. In ALCOM, create a new **VRChat Avatars** project (Unity 2022.3.22f1).
2. Add **Modular Avatar** to it from ALCOM (and optionally AAO Avatar Optimizer).
3. Clone this repo, check out the `vrchat` branch, and copy the folder
   `Packages/com.miffin.avatar-assembler` into the project's `Packages` folder.
   (Or, in ALCOM, add that folder as a user package and add it to the project.)
4. Open the project. The Console should have **no red errors** mentioning `Miffin.AvatarAssembler`.

## 2. Settings and library scan

1. Open **Edit > Preferences > Avatar Assembler**. The library root should read
   `\\192.168.50.240\vrchat`. Change it with Browse, then change it back.
2. Open **Tools > Avatar Assembler > Open Assembler** and press **Scan library**.
   A progress bar should show; afterwards the left list shows your packages.
3. Check the guesses. Change the type of one item with its dropdown, scan again, and confirm
   your change stuck.

## 3. Recipe and PC VRChat scene

1. Press **New** on the right and save a recipe, e.g. `Assets/Avatars/Test/Test.asset`.
2. Select a base (for example a Manuka package) in the list and press **Use as base**,
   then **Import** on the base row. Pick the base's VRChat prefab in the Prefab field if the
   suggested one is wrong.
3. Select an outfit made for that base, press **Add to recipe**, then **Import**.
4. Leave **PC VRChat** ticked and press **Generate**.
5. Expected: a new scene `Assets/Avatars/Test/Test_PC_VRC.unity` opens with the avatar,
   the outfit has a **MA Merge Armature** component, and the window lists a checklist
   (descriptor found, triangle and material counts, next steps).
6. Open **VRChat SDK > Show Control Panel > Builder** and try **Build & Test**.

## What to send back

- Any red Console errors (copy the first one in full).
- Packages whose type or base was guessed wrong, with their file names, so the rules improve.
- Whether the suggested prefab was the right one.

## Skin under clothes

`dotnet run` in `tests/skin` checks, without Unity, which cut-off bits of skin are dropped (closed shoes) and which stay (open toes, sandals), and that skin is cut under tights but not around a bow or a gap. Needs the .NET 8 SDK.

## Builds started by an AI agent

Unity's terms let AI agents run the editor only through Unity's own command line tool. Set `MOUSEEMBLER_UNITY_CLI` to the
path of `unity.exe` before running `App\Mouseembler.ps1 -Run`, and both stages start through `unity run`. That tool always
closes Unity as soon as the called method returns, so the import then happens inside the call, in several runs: a package with
scripts ends a run, and the next one starts with those scripts loaded. Logs are `Logs\avatar-assembler-import.log`,
`-import-2.log` and so on, each with the tool's own text in a `.cli.txt` next to it. Unity writes the Hub sign-in token into
its log when it is started this way; Mouseembler takes it out after each run. Don't share a log of a run that was cut off.
