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

Pull requests, ordinary pushes and manual runs with a blank version validate the package and attach a ZIP. The first push that installs the workflow establishes the baseline. After that, pushing or merging a higher `version_number` to `main` publishes the validated ZIP to the Lethal Company community. The comparison uses the branch tip before the push, including for multi-commit pushes. Equal versions skip publishing and decreases fail the check.

To publish a previously validated version, first check that it is absent on Thunderstore. Open **Actions → Thunderstore → Run workflow**, select **main** and enter the exact `version_number` from `manifest.json`. A mismatched version fails before upload. If the job fails for a missing token, add the secret and rerun the failed job.
