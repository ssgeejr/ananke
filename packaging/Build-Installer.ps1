param(
    [Parameter(Mandatory)]
    [string] $PublishDir,
    [Parameter(Mandatory)]
    [string] $OutputDir,
    [Parameter(Mandatory)]
    [string] $Compiler
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$project = [xml](Get-Content -Raw (Join-Path $repo 'src\Ananke.csproj'))
$version = $project.Project.PropertyGroup.Version
$publish = (Resolve-Path -LiteralPath $PublishDir).Path
$exe = Join-Path $publish 'Ananke.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Publish Ananke before building the installer.' }
if ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion.Split('+')[0] -ne $version) {
    throw 'The published executable version does not match the project.'
}
$output = (New-Item -ItemType Directory -Path $OutputDir -Force).FullName
$dependencies = (New-Item -ItemType Directory -Path (Join-Path $output 'dependencies') -Force).FullName
$wrapper = Join-Path $dependencies 'WinSW-x64.exe'
$license = Join-Path $dependencies 'WinSW-LICENSE.txt'
$expected = '05B82D46AD331CC16BDC00DE5C6332C1EF818DF8CEEFCD49C726553209B3A0DA'

if (!(Test-Path -LiteralPath $wrapper)) {
    Invoke-WebRequest -Uri 'https://github.com/winsw/winsw/releases/download/v2.12.0/WinSW-x64.exe' -OutFile $wrapper
}
if ((Get-FileHash -LiteralPath $wrapper).Hash -ne $expected) {
    throw 'WinSW v2.12.0 hash verification failed.'
}
Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/winsw/winsw/v2.12.0/LICENSE.txt' -OutFile $license

$script = Join-Path $PSScriptRoot 'Ananke.iss'
& $Compiler "/DAppVersion=$version" "/DPublishDir=$publish" "/DDependencyDir=$dependencies" "/DOutputDir=$output" $script
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
$setup = Join-Path $output "Ananke-Setup-$version-win-x64.exe"
if (!(Test-Path -LiteralPath $setup)) { throw 'Setup executable missing.' }
$digest = (Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
"$digest  $(Split-Path -Leaf $setup)" | Set-Content -LiteralPath "$setup.sha256" -Encoding ascii
Get-Item -LiteralPath $setup
