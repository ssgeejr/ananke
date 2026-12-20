# Build and deploy Ananke on Windows

This guide is for developers maintaining Ananke on Windows. The reference AMD Strix Halo server has 128 GiB of unified memory, configured as 32 GiB for Windows and 96 GiB for AI workloads. See the measured hardware configuration in [README.md](README.md).

## Paths

| Purpose | Path |
| --- | --- |
| Source repository | Local checkout of Ananke |
| Controller project | `src\Ananke.csproj` |
| Tests | `tests\Ananke.Tests.csproj` |
| Local .NET SDK | `AnankeBuild\dotnet\dotnet.exe` |
| Build staging and controller backups | Repository-local `AnankeBuild\` (Git-ignored) |
| Deployed controller | `%LOCALAPPDATA%\Ananke\Ananke.exe` |
| Settings | `%USERPROFILE%\config\ananke\config.toml` |
| Model service configurations and wrappers | `%USERPROFILE%\config\ananke\models` |
| Original WinSW executable | `%LOCALAPPDATA%\Ananke\WinSW-x64.exe` |

Ananke is a self-contained Windows x64 .NET 10 application. Its HTML, CSS and JavaScript are embedded in the executable. Publishing bundles the .NET runtime and includes the Windows application icon.

## 1. Resolve the SDK and restore dependencies

Run from the repository root using PowerShell. The server has a private SDK installation. Prefer it when available; otherwise use a system-installed Windows x64 [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). A runtime-only installation cannot build the project.

```powershell
$ErrorActionPreference = 'Stop'
$dotnet = Join-Path (Get-Location) 'AnankeBuild\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
}
& $dotnet --list-sdks
if ($LASTEXITCODE -ne 0) { throw 'SDK verification failed.' }
& $dotnet restore tests --source https://api.nuget.org/v3/index.json
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
```

Check that the SDK list includes a 10.x SDK. Restore the tests project to restore its controller project reference as well.

## 2. Run checks

```powershell
node --check src/Web/app.js
if ($LASTEXITCODE -ne 0) { throw 'JavaScript syntax check failed.' }
# If Ananke is not installed, set ANANKE_TEST_WRAPPER to the verified WinSW 2.12.0 binary.
& $dotnet run --project tests --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
git diff --check
if ($LASTEXITCODE -ne 0) { throw 'Git whitespace check failed.' }
```

The integration checks create isolated temporary configuration files and query the status of a copied WinSW wrapper. Use the original installed WinSW binary or a verified copy of [WinSW 2.12.0](https://github.com/winsw/winsw/releases/tag/v2.12.0) via `ANANKE_TEST_WRAPPER`. User acceptance tests and regular model operation go through Ananke. Developer diagnostics may use direct commands or API requests.

## 3. Publish a release build

Create a unique local staging directory under the Git-ignored `AnankeBuild` folder. Keep published binaries out of version control and retain model weights and live service files in their configured locations.

```powershell
$stage = Join-Path (Get-Location) (
    'AnankeBuild\release-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff')
)
$publish = Join-Path $stage 'publish'
& $dotnet publish src -c Release --no-restore -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$publishedExe = Join-Path $publish 'Ananke.exe'
Get-Item -LiteralPath $publishedExe
$expectedHash = (Get-FileHash -LiteralPath $publishedExe).Hash
```

The controller output is `Ananke.exe`. For a new installation, use the installer in step 7. For an existing per-user installation, the following developer procedure updates the executable only.

## 4. Deploy the controller

Before deployment, check the Ananke dashboard for pending service actions and unsaved user edits. Finish or preserve them first. Open **Settings → Shut down Ananke** and wait for the controller to exit. Independently installed model services continue running.

Use the same PowerShell session from the previous steps.

```powershell
$deploy = Join-Path $env:LOCALAPPDATA 'Ananke\Ananke.exe'
if (!(Test-Path -LiteralPath (Join-Path (Split-Path -Parent $deploy) 'WinSW-x64.exe'))) {
    throw 'Install Ananke first so the required WinSW source is present.'
}
if (Get-Process -Name Ananke -ErrorAction SilentlyContinue) {
    throw 'The previous Ananke controller is still running.'
}
if (Test-Path -LiteralPath $deploy) {
    $previous = Join-Path $stage 'Ananke.previous.exe'
    Copy-Item -LiteralPath $deploy -Destination $previous
    if ((Get-FileHash -LiteralPath $previous).Hash -ne
        (Get-FileHash -LiteralPath $deploy).Hash) {
        throw 'Controller backup verification failed.'
    }
}
$candidate = Join-Path $stage 'Ananke.new.exe'
Copy-Item -LiteralPath $publishedExe -Destination $candidate
[IO.File]::Move($candidate, $deploy, $true)
if ((Get-FileHash -LiteralPath $deploy).Hash -ne $expectedHash) {
    throw 'Deployed executable verification failed.'
}
```

Launch the controller using the Ananke desktop shortcut or open `%LOCALAPPDATA%\Ananke\Ananke.exe` in File Explorer. For unattended developer work, launch with `--no-browser` if needed. Existing model service pairs, weights, and Windows service registrations remain independent of the controller deployment.

## 5. Verify the running build

Open [Ananke](http://127.0.0.1:8090/) in desktop Chrome or the user's regular browser.

- Verify the new process started after deployment. Copying a new EXE over the old one leaves an existing process serving its previous embedded UI.
- Refresh the browser and verify the actual changed feature in the live UI.
- Confirm the inventory reflects the contents of `%USERPROFILE%\config\ananke\models`.
- Confirm that engine defaults persist in `%USERPROFILE%\config\ananke\config.toml` and are read when creating new models.
- Confirm model descriptions persist in TOML and appear in Running, Library and Manage. Editing a description must preserve the service pair and registration.
- Confirm any model service that was running before the controller update is still healthy.

A basic controller check is available from PowerShell.

```powershell
Get-Process -Name Ananke | Select-Object Id, StartTime, Path
Get-NetTCPConnection -State Listen -LocalPort 8090
(Invoke-WebRequest -NoProxy 'http://127.0.0.1:8090/' -TimeoutSec 5).StatusCode
```

If the new controller fails to launch, close that instance and restore the verified `Ananke.previous.exe` from the staging directory, then launch again.

## 6. Commit and push

Review intended source, tests, assets and documentation changes with Git before staging. Commit and push when requested. Keep local model/service settings, runtime logs, generated service pairs, build output and user reference files outside the commit.

## 7. Build the Windows installer and release

Install [Inno Setup 6.5.4](https://github.com/jrsoftware/issrc/releases/tag/is-6_5_4). After publishing the controller in step 3, run the packaging script with the actual `ISCC.exe` path.

```powershell
.\packaging\Build-Installer.ps1 -PublishDir $publish `
    -OutputDir (Join-Path $stage 'release') `
    -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

The script verifies the published controller version, obtains the pinned WinSW 2.12.0 executable and verifies its SHA-256 digest. It emits `Ananke-Setup-<version>-win-x64.exe` and a matching `.sha256` file. The installer creates the per-user application and configuration folders and preserves existing TOML and service pairs during upgrades.

The [Windows build and release workflow](.github/workflows/windows-release.yml) builds the application and installer, runs the isolated tests, and exercises installation, CLI output, the empty dashboard, model creation, automatic service registration and data preservation on uninstall on a disposable Windows runner. Run `packaging/Test-Installer.ps1` only on a fresh disposable Windows machine. It installs to the signed-in user's actual application path.

For a public release, update `Version` in `src/Ananke.csproj`, run the local checks in step 2, then commit and push. Create an annotated version tag such as `v1.2.0` matching the project version and push it. Only version tag pushes trigger the hosted Windows build. The workflow verifies the tag, builds, tests, packages and publishes the installer and checksum to [GitHub Releases](https://github.com/ssgeejr/ananke/releases) after success. Ordinary branch pushes and pull requests do not trigger builds.
