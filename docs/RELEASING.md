# Releasing a new version

Every version gets a GitHub Release with its own `MouseemblerSetup-x.y.z.exe`, so all versions stay listed.
The app's update check reads the newest (non-pre-release) release, so a release must always have the Setup .exe attached.

1. Set the new number in `VERSION` (for example `1.1.0`).
2. Add a `## [1.1.0] - YYYY-MM-DD` section at the top of `CHANGELOG.md`.
3. Commit, then tag and push: `git tag v1.1.0` and `git push origin v1.1.0`.

## Building the installer

With the GitHub Actions workflow in place (`.github/workflows/release.yml`, a copy of
`Installer/github-workflow/release.yml`), pushing the tag builds the installer and publishes the release by itself.
Pushing workflow files needs the `workflow` scope: `gh auth refresh -h github.com -s workflow`.

By hand on Windows (needs Inno Setup 6):

```powershell
powershell -ExecutionPolicy Bypass -File Installer\Prepare.ps1
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" /DAppVersion=1.1.0 Installer\Mouseembler.iss
gh release create v1.1.0 build\MouseemblerSetup-1.1.0.exe --title "Miffin's Avatar Mouseembler 1.1.0" --notes-file notes.md
```

## Auto-update requirements

- The repository (or at least its releases) must be **public**: the app checks
  `https://api.github.com/repos/MouseProjects/avatar-assembler/releases/latest` without signing in.
- The release asset name must contain `Setup` and end in `.exe`.
- The tag is `v` + the version; the app compares it with its own `VERSION` file.
