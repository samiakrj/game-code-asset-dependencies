# Releasing

A version tag starts the `Release` workflow in `.github/workflows/release.yml`.
The workflow builds, tests, and publishes a GitHub release.

## Publish a release

1. In `CHANGELOG.md`, rename the `Unreleased` section to the new version, for example `## [0.2.0] - 2026-12-01`.
2. Add an empty `## [Unreleased]` section above it.
3. Merge the change into `main`.
4. Create and push the tag:

   ```powershell
   git tag v0.2.0
   git push upstream v0.2.0
   ```

5. Open the **Actions** tab and wait for the `Release` workflow to complete.

A tag with a hyphen, for example `v0.2.0-rc.1`, creates a pre-release.
The release notes are the `CHANGELOG.md` section of the version. If that section is absent, the workflow uses `Unreleased`.

## Release files

| File | Contents |
| --- | --- |
| `Refscope-win-Setup.exe` | The installer. It installs Refscope for the current user and adds a Start menu shortcut. |
| `Refscope-win-Portable.zip` | The same application. Extract it and run `Refscope.exe`. |
| `Refscope-<version>-full.nupkg` | The full update package. The application downloads it to update. |
| `Refscope-<version>-delta.nupkg` | The changes since the last release. The first release has no delta package. |
| `refscope-exporter-<version>.tgz` | The Unity exporter package. In Unity, use **Package Manager** > **+** > **Install package from tarball**. |

## Updates

Select **Help** > **Check for updates** in the application.
If a newer release is available, the application downloads it and restarts.
A stable version gets only stable releases. A pre-release version also gets pre-releases.
The update check reads the public GitHub releases, so it needs a public repository.

## Unsigned files

The release files have no code signature.
Windows SmartScreen shows a warning when you start the installer. Click **More info**, then click **Run anyway**.

## Test the installer on your computer

```powershell
dotnet tool restore
dotnet publish src/DependencyExplorer.Desktop -c Release -r win-x64 --self-contained -p:Version=0.1.0 -o publish
dotnet vpk pack --packId Refscope --packVersion 0.1.0 --packTitle Refscope --packDir publish --mainExe Refscope.exe --icon assets/refscope.ico -o releases
```

The `releases` folder then contains the installer and the portable archive.
