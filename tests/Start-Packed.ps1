# Starts the programs in the packed zips, as a check before a release: each window must open, and the search helper must run.
# Takes a picture of each window. It installs nothing: the helper runs with no drives, under a name of its own.
param([Parameter(Mandatory)][string]$Zip, [Parameter(Mandatory)][string]$HelperZip, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CheckWindow {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
}
'@

$dir = Join-Path ([IO.Path]::GetTempPath()) "aliquid-$([guid]::NewGuid().ToString('N'))"
Expand-Archive $Zip $dir
Expand-Archive $HelperZip "$dir\helper"
New-Item -ItemType Directory -Force $Pictures | Out-Null

foreach ($exe in 'RodaFind.exe', 'RodaSearchHost.exe', 'helper\RodaSearchHost.exe') {
    $has = (Get-Item (Join-Path $dir $exe)).VersionInfo.FileVersion
    if ($has -ne $Version) { throw "$exe has version $has, not $Version" }
}

function Test-Window([string]$Name, [string[]]$Arguments) {
    $start = @{ FilePath = (Join-Path $dir 'RodaFind.exe'); PassThru = $true }
    if ($Arguments) { $start.ArgumentList = $Arguments }
    $p = Start-Process @start
    try {
        $until = (Get-Date).AddSeconds(30)
        do {
            Start-Sleep -Milliseconds 500
            $p.Refresh()
            if ($p.HasExited) { throw "$Name ended with code $($p.ExitCode) and showed no window" }
        } until ($p.MainWindowHandle -ne 0 -or (Get-Date) -gt $until)
        if ($p.MainWindowHandle -eq 0) { throw "$Name showed no window in 30 seconds" }
        Start-Sleep -Seconds 4
        $p.Refresh()
        if ($p.HasExited) { throw "$Name opened its window and then ended with code $($p.ExitCode)" }
        if (-not $p.Responding) { throw "$Name does not respond" }
        try {
            [CheckWindow]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
            Start-Sleep -Milliseconds 500
            $r = New-Object CheckWindow+Rect
            [CheckWindow]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
            $picture = New-Object Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
            [Drawing.Graphics]::FromImage($picture).CopyFromScreen($r.Left, $r.Top, 0, 0, $picture.Size)
            $picture.Save((Join-Path $Pictures "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
        }
        catch { Write-Warning "No picture of ${Name}: $_" }
        Write-Host "$Name opened: $($p.MainWindowTitle)"
    }
    finally { if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() } }
}

$files = Join-Path $dir 'sample'
New-Item -ItemType Directory $files | Out-Null
'a', 'b' | ForEach-Object { Set-Content (Join-Path $files "sample $_.txt") 'sample' }

# On GitHub this runs with administrator rights, so the window reads the drives itself: no "Fast file search is off" panel.
Test-Window 'find-files'
Test-Window 'find-files-folder' @('--walk', "`"$files`"", '--query', 'sample')
Test-Window 'find-duplicates' @('--duplicates')

foreach ($exe in 'RodaSearchHost.exe', 'helper\RodaSearchHost.exe') {
    $helper = Start-Process (Join-Path $dir $exe) '--drives - --suffix check' -PassThru
    Start-Sleep -Seconds 5
    if ($helper.HasExited) { throw "$exe ended with code $($helper.ExitCode)" }
    $helper.Kill(); $helper.WaitForExit()
    Write-Host "$exe runs."
}

# The helper's own zip has parts of .NET left out: reading its Windows task once hung for it.
# It only reads: 0 when there is no task, 3 on a PC where another version is turned on.
$reads = Start-Process (Join-Path $dir 'helper\RodaSearchHost.exe') '--after-update' -PassThru
$null = $reads.Handle   # without it ExitCode stays empty
if (-not $reads.WaitForExit(30000)) { $reads.Kill(); throw 'RodaSearchHost.exe hangs when it reads its Windows task' }
if ($reads.ExitCode -notin 0, 3) { throw "RodaSearchHost.exe --after-update ended with code $($reads.ExitCode)" }
Write-Host 'The search helper reads its Windows task.'
