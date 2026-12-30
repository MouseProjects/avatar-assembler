# Miffin's Avatar Mouseembler

> [!IMPORTANT]
> **This project is AI-made.** The code, installer and documentation in this repository were written by
> an AI (Anthropic's Claude), directed and tested by Miffin. Review it as you would any AI-generated software
> before relying on it, and please report problems in Issues.

Turns a folder of avatar packages (a base avatar from Booth and the outfits and accessories made for it)
into a finished Unity project for VRChat: one ready-to-upload scene for each VRChat performance rank
(Excellent, Good, Medium, Poor and the full avatar), optimised and measured with the VRChat SDK.

- **Download:** the newest `MouseemblerSetup-x.y.z.exe` from [Releases](https://github.com/MouseProjects/avatar-assembler/releases).
  Every version is listed there.
- **How to install and set up:** [docs/INSTALL.md](docs/INSTALL.md) (Unity, the Unity licence, VRChat login).
- **What changed in each version:** [CHANGELOG.md](CHANGELOG.md).

You do not need ALCOM or the VRChat Creator Companion. Mouseembler downloads the VRChat SDK, Modular Avatar,
AAO Avatar Optimizer and Meshia from their own package repositories, and can install Unity for you.

## What it does

1. Makes a new Unity project in your projects folder.
2. Adds the VRChat Avatars SDK, Modular Avatar, NDMF, AAO Avatar Optimizer and Meshia.
3. Imports your shaders (for example Poiyomi), the newest version of the base, and every outfit and accessory for it.
4. Builds one scene per performance rank, reduced to the rank's triangle limit by Blender (it runs by itself, without a window), plus optional extras:
   - a chosen outfit worn in the Excellent and Good scenes,
   - **All outfits**: a folder per outfit with a scene for every rank,
   - **Combined outfits**: 2 or 3 outfits on one avatar, switched in the menu,
   - **Extra parts**: ears, tails, hair and other add-ons from any folders, worn next to the avatar's own or replacing them,
   - **Marshmallow chest physics** from your own copy of Marshmallow PB (paid, sold on Booth; not included),
   - VRChat face and eye tracking set up from the SDK's built-in Face Tracking,
   - **VRM export**: a `.vrm` per outfit for VSeeFace (VRM 0.x) and the AI companion app (VRM 1.0), with MToon
     materials, expressions, visemes and spring bones (UniVRM).
5. Writes a report of the rank each scene reached and opens the project in Unity.

## Repository layout

| Path | What it is |
| --- | --- |
| `App/` | The Mouseembler window (`Mouseembler.ps1`), build logic (`Core.ps1`) and icon |
| `Packages/com.miffin.avatar-assembler/` | The Unity editor package that does the assembling inside Unity |
| `Packages/com.miffin.avatar-assembler/Blender~/` | The script Blender runs to reduce ranked scenes |
| `tests/blender/` | Tests for that script, on a made-up avatar |
| `Installer/` | Inno Setup script, launcher exe source and the release workflow |
| `docs/` | Install guide, releasing and testing notes |
| `tests/` | Checks that run without Unity |

## Branches

| Branch | Purpose |
| --- | --- |
| `vrchat` | VRChat (Unity 2022.3.22f1): PC VRChat now, Quest next |
| `chilloutvr` | ChilloutVR (CCK 4, newer Unity): same core, CVR target later |
| `main` | Merged, stable releases |

For maintainers: [docs/RELEASING.md](docs/RELEASING.md) explains how a new version is published,
and [docs/TESTING.md](docs/TESTING.md) how to try the Unity package by hand.
