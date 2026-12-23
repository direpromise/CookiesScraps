# Building CookiesScraps

Use a .NET SDK with .NET Framework 4.8 targeting support, an installed copy of Lethal Company, the BepInEx 5 core libraries and LethalConfig. Each checkout includes its shared source files. The game libraries stay on your computer.

From the repository root, adjust these paths to your installation.

```powershell
dotnet build .\CookiesScraps.csproj -c Release `
  "-p:LethalCompanyDir=C:\Games\Steam\steamapps\common\Lethal Company" `
  "-p:BepInExCore=C:\Games\LethalProfile\BepInEx\core" `
  "-p:LethalConfigDll=C:\Games\LethalProfile\BepInEx\plugins\LethalConfig\LethalConfig.dll"
```

## Preparing a release

1. Update the three-part version in `manifest.json`, `CookiesScraps.csproj` and `CookiesScrapsBase.cs`. Update the README and check the dependency versions.
2. Build the mod, test it with the runtime assets and copy the tested DLL from `bin\Release\CookiesScraps.dll` to the repository root.
3. Run `pwsh -File ./Package.ps1` with PowerShell 7. Inspect the ZIP in `dist`. It contains the mod files and the Thunderstore metadata. Test this ZIP in a clean profile.
4. Commit the source, updated assets, manifest, README and tested DLL together. GitHub Actions packages the checked-in binary and validates version consistency. Compiling the mod requires local game libraries.

## Publishing

Set the repository Actions secret `TS_KEY` to a [Thunderstore service account token](https://github.com/thunderstore-io/thunderstore-cli/wiki#authentication) for the `ChocolateCookies` team. Keep the token out of the checkout.

Every push to `main` validates the ZIP and checks the latest live version on Thunderstore. A higher `version_number` publishes automatically to the Lethal Company community. If an upload failed, a later push at that same unpublished version can retry it. Versions that are already live are skipped. Decreasing the version on main fails the check. Pull requests and manual runs with an empty version only validate the ZIP.

To retry a release manually, open **Actions → Thunderstore → Run workflow**, select **main** and enter the exact `version_number` from `manifest.json`. If the token or Thunderstore lookup fails, fix the reported problem and rerun the job.
