<#
.SYNOPSIS
  Takes pictures of what a person sees when they install Sprout: the installer's window,
  its last page, and Sprout's first start.

.DESCRIPTION
  For a throwaway machine only (the GitHub Actions Windows runner): it clears Sprout's saved
  data to get a true first run, clicks through the installer, then removes Sprout again.
  It refuses to run anywhere but GitHub Actions. Pictures are a help for reviewing a change,
  not a test: when one can't be taken, the script says so and carries on.

  Written for Windows PowerShell 5.1, which has the screen and UI Automation libraries built in.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'

if ($env:GITHUB_ACTIONS -ne 'true') {
    throw 'This script installs and uninstalls Sprout and deletes its saved data. It only runs on GitHub Actions.'
}

Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class SproutShots
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[SproutShots]::SetProcessDPIAware() | Out-Null

$Installer = (Resolve-Path $Installer).Path
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\Sprout'
$exe = Join-Path $installDir 'Sprout.exe'
$dataDir = Join-Path $env:LOCALAPPDATA 'Sprout'

function Wait-Until([scriptblock]$condition, [int]$seconds = 30) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $found = & $condition
        if ($found) { return $found }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

# The window (of any process) whose title starts with the given text.
function Find-Window([string]$titleStart) {
    $process = Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -like "$titleStart*" } | Select-Object -First 1
    if ($process) { return $process.MainWindowHandle }
    return $null
}

function Save-Picture([string]$name, [IntPtr]$window = [IntPtr]::Zero) {
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $area = $screen
    if ($window -ne [IntPtr]::Zero) {
        [SproutShots]::SetForegroundWindow($window) | Out-Null
        Start-Sleep -Milliseconds 700
        $rect = New-Object SproutShots+RECT
        if ([SproutShots]::GetWindowRect($window, [ref]$rect)) {
            $margin = 24
            $area = [System.Drawing.Rectangle]::FromLTRB($rect.Left - $margin, $rect.Top - $margin, $rect.Right + $margin, $rect.Bottom + $margin)
            $area.Intersect($screen)
        }
    }

    $bitmap = New-Object System.Drawing.Bitmap $area.Width, $area.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($area.Left, $area.Top, 0, 0, $bitmap.Size)
        $file = Join-Path $Output "$name.png"
        $bitmap.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Host "   saved $file ($($area.Width) x $($area.Height))"
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Find-Button([IntPtr]$window, [string]$name) {
    $element = [System.Windows.Automation.AutomationElement]::FromHandle($window)
    $isButton = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $isNamed = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $both = New-Object System.Windows.Automation.AndCondition($isButton, $isNamed)
    return $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $both)
}

function Press-Button([IntPtr]$window, [string]$name) {
    $button = Find-Button $window $name
    if (-not $button) { throw "No '$name' button in the window." }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

try {
    # A true first run: nothing saved from an earlier step.
    if (Test-Path $dataDir) { Remove-Item $dataDir -Recurse -Force }

    Write-Host '== The installer'
    Start-Process -FilePath $Installer | Out-Null
    $setup = Wait-Until { Find-Window 'Setup - Sprout' } 90
    if (-not $setup) { throw 'The installer window did not appear.' }
    Start-Sleep -Seconds 2

    # Click through whatever pages come before the last one, taking a picture of each.
    $page = 1
    $done = $null
    while ($page -le 6 -and -not $done) {
        Save-Picture "1-installer-page-$page" $setup
        $forward = @('Install', 'Next') | Where-Object { Find-Button $setup $_ } | Select-Object -First 1
        if (-not $forward) { throw "Page $page of the installer has no Install or Next button." }
        Write-Host "   page ${page}: pressing $forward"
        Press-Button $setup $forward
        Start-Sleep -Seconds 3

        # Now either another page is showing (it has a button to go on), or the files are
        # being copied (no such button until the last page, which has Finish).
        $another = @('Install', 'Next') | Where-Object { Find-Button $setup $_ } | Select-Object -First 1
        if (-not $another) {
            $done = Wait-Until { $w = Find-Window 'Setup - Sprout'; if ($w -and (Find-Button $w 'Finish')) { $w } } 180
            if (-not $done) { throw 'The installer did not reach its last page.' }
        }
        $page++
    }
    if (-not $done) { throw 'The installer never offered an Install button.' }
    Start-Sleep -Seconds 1
    Save-Picture '2-installer-finished' $done

    Write-Host '== First start, from the Finish button'
    Press-Button $done 'Finish'
    $welcome = Wait-Until { Get-Process -Name 'Sprout' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1 } 60
    Start-Sleep -Seconds 5
    if ($welcome) {
        $welcome.Refresh()
        Save-Picture '3-first-start-welcome' $welcome.MainWindowHandle
    }
    else {
        Write-Host '   Sprout showed no window of its own.'
    }
    Save-Picture '4-first-start-whole-screen'
}
catch {
    Write-Host "   Pictures stopped early: $($_.Exception.Message)"
    try { Save-Picture '9-where-it-stopped' } catch { Write-Host "   and the screen could not be captured: $($_.Exception.Message)" }
}
finally {
    # Leave the machine as it was found.
    Get-Process | Where-Object { $_.MainWindowTitle -like 'Setup - Sprout*' } | Stop-Process -Force -ErrorAction SilentlyContinue
    if (Test-Path $exe) {
        Start-Process -FilePath $exe -ArgumentList '--quit' -Wait -ErrorAction SilentlyContinue
    }
    Get-Process -Name 'Sprout' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    $uninstaller = Join-Path $installDir 'unins000.exe'
    if (Test-Path $uninstaller) {
        Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -ErrorAction SilentlyContinue
    }
}

exit 0
