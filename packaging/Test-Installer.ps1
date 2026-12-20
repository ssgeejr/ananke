param(
    [Parameter(Mandatory)]
    [string] $Installer
)

$ErrorActionPreference = 'Stop'
$appDir = Join-Path $env:LOCALAPPDATA 'Ananke'
$configDir = Join-Path $env:USERPROFILE 'config\ananke'
$modelDir = Join-Path $configDir 'models'
$config = Join-Path $configDir 'config.toml'
$wrapper = Join-Path $appDir 'WinSW-x64.exe'
if ((Test-Path -LiteralPath $appDir) -or (Test-Path -LiteralPath $configDir)) {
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
if (Test-Path -LiteralPath (Join-Path $env:USERPROFILE 'AppData\Ananke\Ananke.exe')) { throw 'Controller was installed outside Local AppData.' }
if ((Get-FileHash $wrapper).Hash -ne $expectedWrapper) {
    throw 'Installed WinSW does not match the pinned release.'
}
if (!(Test-Path -LiteralPath $config) -or !(Test-Path -LiteralPath $modelDir)) { throw 'Profile configuration missing.' }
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
    if ($state.folder -ne $modelDir -or $state.configFile -ne $config) { throw 'Configuration locations are incorrect.' }
    if ($state.presets.PSObject.Properties.Value | Where-Object { $_.executable -or $_.workingDirectory }) { throw 'Unexpected engine paths in fresh install.' }
    if ($state.settings.engines.PSObject.Properties.Count -gt 0) { throw 'Fresh install contains configured engine entries.' }
    if ((Invoke-WebRequest -Uri "$url/app.js" -NoProxy).StatusCode -ne 200) { throw 'Embedded UI missing.' }
    $icon = Invoke-WebRequest -Uri "$url/ananke.ico" -NoProxy
    $sourceIcon = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Assets\Ananke.ico'
    $iconHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$icon.Content))
    if ($iconHash -ne (Get-FileHash -LiteralPath $sourceIcon).Hash) { throw 'UI icon differs from application icon.' }
    # Use a local executable and minimal GGUF header to exercise configuration without running inference.
    $fixture = New-Item -ItemType Directory -Path (Join-Path $configDir 'fixture')
    $engine = Join-Path $fixture.FullName 'llama-server.exe'
    $weights = Join-Path $fixture.FullName 'test.gguf'
    Copy-Item -LiteralPath $exe -Destination $engine
    [IO.File]::WriteAllBytes($weights, [byte[]](71,71,85,70,3,0,0,0))
    $profileName = 'InstallerTest-' + [guid]::NewGuid().ToString('N').Substring(0,10)
    $profile = @{
        name = $profileName; engine = 'llama.cpp'; pathMode = 'manual'
        executable = $engine; workingDirectory = $fixture.FullName; model = $weights
        alias = $profileName; port = 48661; label = 'Test'
    }
    $body = @{profile=$profile; rememberEngine=$true; description='Model configuration smoke test'} | ConvertTo-Json -Depth 5
    $saved = Invoke-RestMethod -Uri "$url/api/save" -Method Post -Headers $headers -ContentType 'application/json' -Body $body -NoProxy
    if (!$saved.success) { throw 'Model configuration failed.' }
    $pairExe = Join-Path $modelDir "$profileName.exe"
    $pairXml = Join-Path $modelDir "$profileName.xml"
    $xml = [xml](Get-Content -Raw -LiteralPath $pairXml)
    if ((Get-FileHash $pairExe).Hash -ne $expectedWrapper -or $xml.service.executable -ne $engine -or $xml.service.startmode -ne 'Automatic') {
        throw 'Service pair is incorrect.'
    }
    $state = Invoke-RestMethod -Uri "$url/api/state" -Headers $headers -NoProxy
    if ($state.items.Count -ne 1 -or !$state.items[0].entry.managed -or $state.presets.'llama.cpp'.executable -ne $engine) {
        throw 'Saved model or persisted engine defaults are unavailable.'
    }
    $target = @{name=$profileName; revision=$state.items[0].entry.revision}
    if ($state.settings.descriptions.$profileName -ne 'Model configuration smoke test') { throw 'Saved description is missing.' }
    $xmlHash = (Get-FileHash -LiteralPath $pairXml).Hash
    $editDescription = @{target=$target; description='Updated model description'} | ConvertTo-Json -Depth 5
    Invoke-RestMethod -Uri "$url/api/description" -Method Post -Headers $headers -ContentType 'application/json' -Body $editDescription -NoProxy | Out-Null
    $state = Invoke-RestMethod -Uri "$url/api/state" -Headers $headers -NoProxy
    if ($state.settings.descriptions.$profileName -ne 'Updated model description' -or (Get-FileHash -LiteralPath $pairXml).Hash -ne $xmlHash) {
        throw 'Description-only edit failed or modified the XML.'
    }
    # No LLM is launched. On a hosted Windows runner, verify registration and cleanup through Ananke.
    $serviceId = $xml.service.id
    try {
        $install = @{action='install'; target=$target} | ConvertTo-Json -Depth 5
        Invoke-RestMethod -Uri "$url/api/service" -Method Post -Headers $headers -ContentType 'application/json' -Body $install -NoProxy -TimeoutSec 150 | Out-Null
        $service = Get-CimInstance Win32_Service -Filter "Name='$serviceId'"
        if (!$service -or $service.StartMode -ne 'Auto' -or $service.State -ne 'Stopped' -or $service.StartName -ne 'NT AUTHORITY\LocalService') {
            throw 'Automatic service registration is incorrect.'
        }
    } finally {
        if (Get-Service -Name $serviceId -ErrorAction SilentlyContinue) {
            $uninstall = @{action='uninstall'; target=$target} | ConvertTo-Json -Depth 5
            Invoke-RestMethod -Uri "$url/api/service" -Method Post -Headers $headers -ContentType 'application/json' -Body $uninstall -NoProxy -TimeoutSec 150 | Out-Null
        }
    }
    if (Get-Service -Name $serviceId -ErrorAction SilentlyContinue) { throw 'Test service was not uninstalled.' }
    $result = Invoke-RestMethod -Uri "$url/api/shutdown" -Method Post -Headers $headers -ContentType 'application/json' -Body '{}' -NoProxy
    if (!$result.success -or !$controller.WaitForExit(30000)) { throw 'Controller shutdown failed.' }
} finally {
    if (!$controller.HasExited) { Stop-Process -Id $controller.Id -ErrorAction SilentlyContinue }
}

# Use a disposable marker pair to confirm controller removal preserves user data.
$markerExe = Join-Path $modelDir 'UserModel.exe'
$markerXml = Join-Path $modelDir 'UserModel.xml'
Copy-Item -LiteralPath $wrapper -Destination $markerExe
Set-Content -LiteralPath $markerXml -Value '<service><id>UserModel</id></service>'
$markerHash = (Get-FileHash -LiteralPath $markerXml).Hash
$configHash = (Get-FileHash -LiteralPath $config).Hash
$uninstaller = Get-ChildItem -LiteralPath $appDir -Filter 'unins*.exe' -File | Select-Object -First 1
if (!$uninstaller) { throw 'Setup uninstaller missing.' }
$process = Start-Process -FilePath $uninstaller.FullName -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -PassThru -Wait
if ($process.ExitCode -ne 0 -or (Test-Path -LiteralPath $exe)) { throw 'Uninstall failed.' }
if (!(Test-Path -LiteralPath $markerExe) -or (Get-FileHash -LiteralPath $markerXml).Hash -ne $markerHash) {
    throw 'Uninstall removed or modified model service files.'
}
if ((Get-FileHash -LiteralPath $markerExe).Hash -ne $expectedWrapper -or (Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw 'User configuration was altered during uninstall.' }
'PASS: setup, CLI, empty inventory, controller startup and uninstall preservation'
