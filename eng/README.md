# Engineering tools

These files support publishing and maintenance. Run the commands below from the repository root.

## Portable ZIP packages

`package.ps1` publishes clean x64 and ARM64 Native AOT output to a temporary directory and creates ZIPs in `dist`. Each ZIP has an `app` folder and per-user install and uninstall scripts. It requires packages to have been restored already and does not run restore.

```powershell
.\eng\package.ps1
```

Use `-Runtime win-x64` for one architecture, `-OutputRoot <path>` for another output folder, and `-Force` to replace existing archives. The temporary publish output is removed after packaging.

## Local installation

After extracting a package, run `.\install.ps1` to copy the app to `%LOCALAPPDATA%\Programs\ObverseMarkdown`, register its application name for the current user, and create a desktop shortcut. To install from a published folder in a checkout, use `.\eng\install.ps1 -SourceDirectory <published-folder>`.

Run `.\uninstall.ps1` from the extracted package or installed folder to restore the previous registration and shortcut and remove unchanged installer-managed files. Existing or modified files, settings, and recovery buffers are preserved. Neither script changes the default application for `.md` files.

## Testing

`test.ps1` runs the NUnit tests and verifies the vendored web assets. It requires restored dependencies and npm registry access. Both checks run even if one fails.

```powershell
.\eng\test.ps1
```

Use `-Configuration Release -NoBuild` to test an existing Release build. Without `-NoBuild`, the test project is built without restoring packages.

## Publishing folders

`publish.ps1` publishes portable Native AOT folders for Windows x64 and ARM64. The default output is `dist\win-x64` and `dist\win-arm64`.

```powershell
.\eng\publish.ps1 -NoRestore
```

Use this when preparing portable builds. `-NoRestore` requires the necessary packages to have been restored already. Without that switch, the script runs `dotnet restore` for each architecture, which can download packages. `-Runtime win-x64` publishes one architecture, and `-OutputRoot` chooses another output folder. For an ordinary development build without restoring packages, use `dotnet build ObverseMarkdown.slnx --no-restore`.

## Vendored npm assets

`support\web-assets.json` records npm package versions, adoption dates, registry integrity values, and hashes of the files vendored under `src\App\web\vendor`. It also records the source and hash of the gemoji data used by the emoji tool. The npm rules and owner approval requirements are in [AGENTS.md](../AGENTS.md).

`support\Test-WebAssets.ps1` checks the npm entries in the manifest against the registry and checks the recorded local files. Run it after changing vendored assets. CI also runs it through `test.ps1` for pull requests and pushes to `main`.

```powershell
.\eng\support\Test-WebAssets.ps1
```

The check needs access to the npm registry. It checks exact release versions, package age at adoption, recorded integrity, deprecation, dependency names, and the hashes of listed files. It does not check security advisories, verify dependency version constraints, or prove that every local asset is listed.

## Emoji shortcode data

`support\Update-EmojiData.ps1` regenerates `src\Markdown\resources\emoji.txt` from a gemoji `emoji.json` file. The app uses that table to render emoji shortcodes. Run the script only when updating the dataset, not for normal builds.

After obtaining owner approval for the data update, obtain the `emoji.json` file from the approved release and verify its source and SHA-256. Update the gemoji source, version, and SHA-256 in `support\web-assets.json`, then run:

```powershell
.\eng\support\Update-EmojiData.ps1 -Source 'C:\path\to\emoji.json'
```

The script checks the supplied file against the manifest hash before overwriting `emoji.txt`. It does not download the data or independently establish that a newly recorded hash is trustworthy. Review the generated changes and run the relevant tests.

## Icon artwork

`support\New-AppIcon.ps1` generates `src\App\assets\Obverse.ico` and `Obverse.png`. It is not part of a normal build and is only useful when regenerating the current artwork.

```powershell
.\eng\support\New-AppIcon.ps1
```

The script overwrites both generated files. The app uses the `.ico`; it does not need the generator at runtime.
