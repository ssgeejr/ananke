param(
    [Parameter(Mandatory)]
    [string] $Installer
)

$ErrorActionPreference = 'Stop'
$appDir = 'C:\dev\ai\ananke'
if (Test-Path -LiteralPath $appDir) {
    throw 'Installer smoke test requires a fresh, disposable Windows machine.'
}
if (Get-NetTCPConnection -LocalPort 8090 -State Listen -ErrorAction SilentlyContinue) {
    throw 'Port 8090 is already in use.'
}

$setup = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -PassThru -Wait
if ($setup.ExitCode -ne 0) { throw "Setup exited with code $($setup.ExitCode)." }
$exe = Join-Path $appDir 'Ananke.exe'
$expectedWrapper = '05B82D46AD331CC16BDC00DE5C6332C1EF818DF8CEEFCD49C726553209B3A0DA'
if (!(Test-Path -LiteralPath $exe)) { throw 'Controller missing after installation.' }
if ((Get-FileHash 'C:\bin\WinSW-x64.exe').Hash -ne $expectedWrapper) {
    throw 'Installed WinSW does not match the pinned release.'
}
if (!(Test-Path (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Ananke.lnk'))) {
    throw 'Desktop shortcut missing.'
}

foreach ($option in '--version', '--help', '--status') {
    $output = Join-Path $env:TEMP ('ananke-' + $option.TrimStart('-') + '.txt')
    $process = Start-Process -FilePath $exe -ArgumentList $option -RedirectStandardOutput $output -PassThru -Wait -WindowStyle Hidden
    if ($process.ExitCode -ne 0 -or (Get-Item $output).Length -eq 0) {
        throw "Command $option failed."
    }
    Get-Content -LiteralPath $output
}

$controller = Start-Process -FilePath $exe -ArgumentList '--no-browser' -WorkingDirectory $appDir -PassThru -WindowStyle Hidden
try {
    $url = 'http://127.0.0.1:8090'
    $page = $null
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $page = Invoke-WebRequest -Uri "$url/" -NoProxy -TimeoutSec 2
            break
        } catch {
            if ($controller.HasExited) { throw 'Controller exited before readiness.' }
            Start-Sleep -Seconds 1
        }
    }
    if (!$page -or $page.StatusCode -ne 200) { throw 'Controller did not become ready.' }
    $token = [regex]::Match($page.Content, 'ananke-token" content="([^"]+)"').Groups[1].Value
    if (!$token) { throw 'Controller token missing.' }
    $headers = @{'X-Ananke' = $token; Origin = $url}
    $state = Invoke-RestMethod -Uri "$url/api/state" -Headers $headers -NoProxy
    if ($state.items.Count -ne 0) { throw 'Fresh installation contains unexpected model configurations.' }
    if ((Invoke-WebRequest -Uri "$url/app.js" -NoProxy).StatusCode -ne 200) { throw 'Embedded UI missing.' }
    $result = Invoke-RestMethod -Uri "$url/api/shutdown" -Method Post -Headers $headers -ContentType 'application/json' -Body '{}' -NoProxy
    if (!$result.success -or !$controller.WaitForExit(30000)) { throw 'Controller shutdown failed.' }
} finally {
    if (!$controller.HasExited) { Stop-Process -Id $controller.Id -ErrorAction SilentlyContinue }
}

# Use a disposable marker pair to confirm controller removal preserves user data.
$markerExe = Join-Path $appDir 'UserModel.exe'
$markerXml = Join-Path $appDir 'UserModel.xml'
Copy-Item -LiteralPath 'C:\bin\WinSW-x64.exe' -Destination $markerExe
Set-Content -LiteralPath $markerXml -Value '<service><id>UserModel</id></service>'
$markerHash = (Get-FileHash -LiteralPath $markerXml).Hash
$uninstaller = Get-ChildItem -LiteralPath $appDir -Filter 'unins*.exe' -File | Select-Object -First 1
if (!$uninstaller) { throw 'Setup uninstaller missing.' }
$process = Start-Process -FilePath $uninstaller.FullName -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -PassThru -Wait
if ($process.ExitCode -ne 0 -or (Test-Path -LiteralPath $exe)) { throw 'Uninstall failed.' }
if (!(Test-Path -LiteralPath $markerExe) -or (Get-FileHash -LiteralPath $markerXml).Hash -ne $markerHash) {
    throw 'Uninstall removed or modified model service files.'
}
if ((Get-FileHash 'C:\bin\WinSW-x64.exe').Hash -ne $expectedWrapper) { throw 'WinSW was altered during uninstall.' }
'PASS: setup, CLI, empty inventory, controller startup and uninstall preservation'
