# Test scripts for a Mouseembler build in Unity
Checks from the UNITYVM runs (30-31 December 2026), adapted for another machine. No paid files, no secrets.
Changed since they last ran: paths are parameters, Poor is included, the look and one bent pose are new. Those changes are untested.

- run.ps1: starts Unity only through Unity's command line tool (`-UnityCli`). Checks that no other Unity runs, builds, takes the pictures, compares the creators' files. Logs once a minute what else is running.
- BlenderCheck*.cs: pictures of each scene. run.ps1 copies them into Assets\Editor and removes them afterwards.
- hash.py, cmp.py: fingerprint of the creators' files before and after.
- poke.py: skin, hair and underwear through cloth, before and after Blender. Edit "soft" and "und" to the mesh names in the job.
- see2.py: holes, compared with the full-detail avatar. Full must wear the same as the rank. A few single rays are normal.
- mag2.py: pink pixels in a folder of pictures.
