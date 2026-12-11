# avatar-assembler

Unity editor tool that assembles avatar bases, outfits and accessories (mostly from Booth)
into finished avatars for VRChat and ChilloutVR, with a separate scene per target
(PC VRChat, Quest VRChat, VRM, ChilloutVR).

The package lives in [`Packages/com.miffin.avatar-assembler`](Packages/com.miffin.avatar-assembler).

## Branches

| Branch | Purpose |
| --- | --- |
| `vrchat` | VRChat project (Unity 2022.3.22f1): PC VRChat now, Quest and VRM next |
| `chilloutvr` | ChilloutVR project (CCK 4, newer Unity): same core, CVR target in milestone 4 |
| `main` | Merged, stable releases |

Both branches share the SDK-free Core assembly, so they can be merged later.
See [docs/TESTING.md](docs/TESTING.md) for how to try it in Unity.
