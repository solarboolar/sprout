<#
.SYNOPSIS
  Builds Sprout-Setup.exe: the one file people download to install Sprout.

.DESCRIPTION
  1. Publishes Sprout.App as a self-contained Windows program (it brings its own .NET, so
     nothing has to be installed first).
  2. Checks the result is what the installer promises: a windowed program, with its art.
  3. Packs it into an installer with Inno Setup.

  Needs the .NET 10 SDK and Inno Setup 6.3 or newer (free, https://jrsoftware.org/isinfo.php,
  or: winget install JRSoftware.InnoSetup). Runs on Windows.

.EXAMPLE
  ./build.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    # The version people will see, such as 0.1.0 or 0.2.0-beta.1.
    [string]$Version = '0.0.0',

    # Where the installer goes. Default: work/artifacts (ignored by git).
    [string]$Output
)

$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') {
    throw "'$Version' is not a version like 0.1.0 or 0.2.0-beta.1."
}

$numericVersion = ($Version -split '-')[0]
$work = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $Output) { $Output = Join-Path $work 'artifacts' }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path
$publish = Join-Path $Output 'publish'

function Find-InnoSetup {
    $onPath = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }

    $folders = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs')) | Where-Object { $_ }
    foreach ($folder in $folders) {
        foreach ($name in 'Inno Setup 7', 'Inno Setup 6') {
            $candidate = Join-Path (Join-Path $folder $name) 'ISCC.exe'
            if (Test-Path $candidate) { return $candidate }
        }
    }

    throw 'Inno Setup was not found. Install it (free) from https://jrsoftware.org/isinfo.php or with: winget install JRSoftware.InnoSetup'
}

# Looked up first, so a missing tool is reported before the minutes of building.
$iscc = Find-InnoSetup
Write-Host "Inno Setup $((Get-Item $iscc).VersionInfo.ProductVersion) at $iscc"

# --- 1. publish -----------------------------------------------------------------------------
# The folder is this script's own output; start clean so no file of an older build ships.
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

# ContinuousIntegrationBuild keeps this machine's folder names out of the program.
dotnet publish (Join-Path $work 'src\Sprout.App\Sprout.App.csproj') `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $publish `
    -p:Version=$Version `
    -p:SatelliteResourceLanguages=en `
    -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

# --- 2. check -------------------------------------------------------------------------------
$exe = Join-Path $publish 'Sprout.exe'
foreach ($needed in 'Sprout.exe', 'coreclr.dll', 'hostfxr.dll', 'wpfgfx_cor3.dll', 'e_sqlite3.dll', 'sprites\pack.json') {
    if (-not (Test-Path (Join-Path $publish $needed))) {
        throw "The published app is missing $needed."
    }
}

# A windowed program opens no console window when it is double-clicked. Windows reads that
# from the "subsystem" field in the program's header: 2 is windowed, 3 is console.
$bytes = [System.IO.File]::ReadAllBytes($exe)
$header = [System.BitConverter]::ToInt32($bytes, 0x3C)
$subsystem = [System.BitConverter]::ToUInt16($bytes, $header + 4 + 20 + 68)
if ($subsystem -ne 2) {
    throw "Sprout.exe is not a windowed program (subsystem $subsystem): it would open a console window."
}

# --- 3. pack --------------------------------------------------------------------------------
& $iscc /Qp "/DAppVersion=$Version" "/DAppNumericVersion=$numericVersion" "/DPublishDir=$publish" "/DOutputDir=$Output" (Join-Path $PSScriptRoot 'Sprout.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)." }

$installer = Join-Path $Output 'Sprout-Setup.exe'
$hash = (Get-FileHash $installer -Algorithm SHA256).Hash.ToLowerInvariant()
# The usual checksum-file layout, so `sha256sum --check` and friends can read it.
[System.IO.File]::WriteAllText("$installer.sha256", "$hash  Sprout-Setup.exe`n")

$megabytes = [math]::Round((Get-Item $installer).Length / 1MB, 1)
Write-Host "Built $installer ($megabytes MB), version $Version"
Write-Host "SHA-256: $hash"
