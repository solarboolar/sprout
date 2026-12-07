<#
.SYNOPSIS
  Tries Sprout-Setup.exe out for real: installs it, starts Sprout, closes it, updates it and
  uninstalls it, checking each step.

.DESCRIPTION
  For a throwaway machine only (the GitHub Actions Windows runner). It installs and removes
  Sprout for the signed-in user and writes Sprout's settings file, so on a PC where Sprout
  is in use it would overwrite real settings. It refuses to run anywhere but GitHub Actions.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [string]$Version = '0.0.0'
)

$ErrorActionPreference = 'Stop'

if ($env:GITHUB_ACTIONS -ne 'true') {
    throw 'This script installs and uninstalls Sprout and overwrites its settings. It only runs on GitHub Actions.'
}

$Installer = (Resolve-Path $Installer).Path
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\Sprout'
$exe = Join-Path $installDir 'Sprout.exe'
$uninstaller = Join-Path $installDir 'unins000.exe'
$dataDir = Join-Path $env:LOCALAPPDATA 'Sprout'
$settingsFile = Join-Path $dataDir 'settings.json'
$startMenuLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'Sprout.lnk'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Sprout.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B948B9AE-D195-49A7-8C9E-6328360F9707}_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$logDir = Join-Path ([System.IO.Path]::GetTempPath()) 'sprout-installer-test'
$copyDir = Join-Path $logDir 'another-folder'
$copyExe = Join-Path $copyDir 'Sprout.exe'
$silent = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'

New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$script:failures = @()

function Step([string]$title) { Write-Host ''; Write-Host "== $title" }

function Check([bool]$ok, [string]$what) {
    if ($ok) {
        Write-Host "   ok    $what"
    }
    else {
        Write-Host "   FAIL  $what"
        $script:failures += $what
    }
}

# True as soon as the condition holds; false when it still doesn't after the wait.
function Wait-Until([scriptblock]$condition, [int]$seconds = 30) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return [bool](& $condition)
}

function Get-RunCommand {
    $entry = Get-ItemProperty -Path $runKey -Name 'Sprout' -ErrorAction SilentlyContinue
    if ($entry) { return $entry.Sprout }
    return $null
}

function Get-ShortcutTarget([string]$link) {
    if (-not (Test-Path $link)) { return $null }
    return (New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath
}

function Get-SproutProcesses {
    return @(Get-Process -Name 'Sprout' -ErrorAction SilentlyContinue)
}

# Runs a program without a window and waits for it, at most $seconds. Null when it took longer.
function Invoke-AndWait([string]$file, [string[]]$arguments, [int]$seconds = 300) {
    $process = Start-Process -FilePath $file -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit($seconds * 1000)) { return $null }
    return $process.ExitCode
}

try {
    # ----------------------------------------------------------------------------------------
    Step 'Install'
    $code = Invoke-AndWait $Installer ($silent + "/LOG=$logDir\install.log")
    Check ($code -eq 0) "the installer finished without an error (exit code $code)"
    Check (Test-Path $exe) 'Sprout.exe is in the user''s own programs folder'
    Check (Test-Path (Join-Path $installDir 'coreclr.dll')) 'it brought its own .NET'
    Check (Test-Path (Join-Path $installDir 'sprites\pack.json')) 'its art is beside it'
    Check ((Get-ShortcutTarget $startMenuLink) -eq $exe) 'the Start menu shortcut starts it'
    Check ((Get-ShortcutTarget $desktopLink) -eq $exe) 'the desktop shortcut starts it'
    Check (Test-Path $uninstaller) 'the uninstaller is there'
    $entry = Get-ItemProperty -Path $uninstallKey -ErrorAction SilentlyContinue
    Check ($null -ne $entry -and $entry.DisplayName -eq 'Sprout') 'it is listed in Installed apps as Sprout'
    Check ($null -ne $entry -and $entry.DisplayVersion -eq $Version) "the listed version is $Version"
    if (Test-Path $exe) {
        Check ((Get-Item $exe).VersionInfo.ProductVersion -like "$Version*") "Sprout.exe says it is version $Version"
    }
    Check ($null -eq (Get-RunCommand)) 'installing alone does not make it start with Windows'
    Check ((Get-SproutProcesses).Count -eq 0) 'a silent install starts nothing'

    # A second copy of the program in another folder, for the take-over steps further down:
    # it stands in for an older Sprout that was never installed.
    if (Test-Path $copyDir) { Remove-Item $copyDir -Recurse -Force }
    Copy-Item -Path $installDir -Destination $copyDir -Recurse

    # ----------------------------------------------------------------------------------------
    Step 'Start (as someone who chose "start with Windows" in the welcome)'
    New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
    [System.IO.File]::WriteAllText($settingsFile, '{ "startWithWindows": true, "onboardingDone": true }')
    $sprout = Start-Process -FilePath $exe -PassThru
    Start-Sleep -Seconds 20
    Check (-not $sprout.HasExited) 'Sprout is still running after 20 seconds'
    Check (Wait-Until { (Get-RunCommand) -eq "`"$exe`"" } 30) 'it registered the installed Sprout.exe to start with Windows'

    $second = Start-Process -FilePath $exe -PassThru
    Check ($second.WaitForExit(20000)) 'a second double-click does not start a second Sprout'
    Check (-not $sprout.HasExited) 'and the first one keeps running'

    # ----------------------------------------------------------------------------------------
    Step 'Quit on request'
    $code = Invoke-AndWait $exe @('--quit') 30
    Check ($code -eq 0) "Sprout.exe --quit reported that Sprout has gone (exit code $code)"
    Check ($sprout.WaitForExit(5000)) 'the running Sprout has ended'
    Check (Test-Path (Join-Path $dataDir 'plant.json')) 'it saved the plant on the way out'

    # ----------------------------------------------------------------------------------------
    Step 'Update while Sprout is running'
    $sprout = Start-Process -FilePath $exe -PassThru
    Start-Sleep -Seconds 10
    Check (-not $sprout.HasExited) 'Sprout is running again'
    $code = Invoke-AndWait $Installer ($silent + "/LOG=$logDir\update.log")
    Check ($code -eq 0) "installing over it finished without an error (exit code $code)"
    Check ($sprout.HasExited) 'the installer closed the running Sprout first'
    Check (Test-Path $exe) 'Sprout.exe is still there'
    Check ((Get-RunCommand) -eq "`"$exe`"") 'start with Windows is still set'

    # ----------------------------------------------------------------------------------------
    Step 'Uninstall while Sprout is running'
    $sprout = Start-Process -FilePath $exe -PassThru
    Start-Sleep -Seconds 10
    Check (-not $sprout.HasExited) 'Sprout is running again'
    $code = Invoke-AndWait $uninstaller ($silent + "/LOG=$logDir\uninstall.log")
    Check ($code -eq 0) "the uninstaller finished without an error (exit code $code)"
    # The uninstaller hands over to a copy of itself, so its work can outlast it by a moment.
    Check (Wait-Until { -not (Test-Path $installDir) } 60) 'the program folder is gone'
    Check ($sprout.HasExited) 'the uninstaller closed the running Sprout first'
    Check (-not (Test-Path $startMenuLink)) 'the Start menu shortcut is gone'
    Check (-not (Test-Path $desktopLink)) 'the desktop shortcut is gone'
    Check (-not (Test-Path $uninstallKey)) 'it is no longer listed in Installed apps'
    Check ($null -eq (Get-RunCommand)) 'it no longer starts with Windows'
    Check (Test-Path $settingsFile) 'what Sprout saved was kept (a silent uninstall never deletes it)'

    # ----------------------------------------------------------------------------------------
    Step 'First install while a Sprout from another folder is running'
    $other = Start-Process -FilePath $copyExe -PassThru
    Check (Wait-Until { (Get-RunCommand) -eq "`"$copyExe`"" } 40) 'that other Sprout is what Windows would start (the situation to recover from)'
    $code = Invoke-AndWait $Installer ($silent + "/LOG=$logDir\takeover.log")
    Check ($code -eq 0) "the installer finished without an error (exit code $code)"
    Check ($other.WaitForExit(5000)) 'the installer closed the Sprout from the other folder'
    Check ((Get-RunCommand) -eq "`"$exe`"") 'and Windows now starts the installed Sprout'

    # ----------------------------------------------------------------------------------------
    Step 'Starting the installed Sprout while another copy holds the stage'
    $other = Start-Process -FilePath $copyExe -PassThru
    Check (Wait-Until { (Get-RunCommand) -eq "`"$copyExe`"" } 40) 'the other Sprout runs and took the startup entry back'
    $second = Start-Process -FilePath $exe -PassThru
    Check ($second.WaitForExit(20000)) 'the installed Sprout hands over to the one that is running'
    Check (-not $other.HasExited) 'which keeps running'
    Check ((Get-RunCommand) -eq "`"$exe`"") 'but Windows will start the installed Sprout from now on'
    $code = Invoke-AndWait $exe @('--quit') 30
    Check ($code -eq 0 -and $other.WaitForExit(5000)) 'and the other copy closes when asked'

    # ----------------------------------------------------------------------------------------
    Step 'Uninstall again'
    $code = Invoke-AndWait $uninstaller ($silent + "/LOG=$logDir\uninstall-2.log")
    Check ($code -eq 0) "the uninstaller finished without an error (exit code $code)"
    Check (Wait-Until { -not (Test-Path $installDir) } 60) 'the program folder is gone'
    Check ($null -eq (Get-RunCommand)) 'it no longer starts with Windows'
}
catch {
    Write-Host "   FAIL  $($_.Exception.Message)"
    $script:failures += $_.Exception.Message
}
finally {
    Get-SproutProcesses | Stop-Process -Force -ErrorAction SilentlyContinue
}

Write-Host ''
if ($script:failures.Count -gt 0) {
    Write-Host "$($script:failures.Count) check(s) failed:"
    $script:failures | ForEach-Object { Write-Host "  - $_" }

    # Sprout's own log and the installer's logs, to see why.
    $sproutLog = Join-Path $dataDir 'sprout.log'
    foreach ($log in @($sproutLog) + @(Get-ChildItem $logDir -Filter '*.log' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })) {
        if (Test-Path $log) {
            Write-Host ''
            Write-Host "----- $log (last 60 lines)"
            Get-Content $log -Tail 60
        }
    }

    exit 1
}

Write-Host 'Every check passed.'
