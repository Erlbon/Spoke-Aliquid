# Packages Spoke-Aliquid into release\: Spoke-Aliquid-<version>-win-x64.zip and SHA256SUMS, the files Roda's Spokes page reads,
# and Spoke-Aliquid-<version>-helper.zip, the search helper alone, which Roda puts in %ProgramFiles%\Roda\SearchHost.
# -MaxCpu caps the build's threads (0: no cap).
param([int]$MaxCpu = 0)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup[0].Version
$name = "Spoke-Aliquid-$version-win-x64"
if (Test-Path release) { Remove-Item release -Recurse -Force }
$dir = Join-Path $PSScriptRoot "release\$name"
$helper = Join-Path $PSScriptRoot "release\Spoke-Aliquid-$version-helper"

$cap = if ($MaxCpu -gt 0) { @("-m:$MaxCpu", '-nr:false', '-p:UseSharedCompilation=false') } else { @() }
foreach ($publish in @('Aliquid.Host', $helper, 'true'), @('Aliquid.Host', $dir, 'false'), @('Aliquid.Find', $dir, 'false')) {
    $project, $to, $trimmed = $publish
    dotnet publish "src\$project\$project.csproj" -c Release -r win-x64 --self-contained true -o $to -p:DebugType=none "-p:PublishTrimmed=$trimmed" @cap
    if ($LASTEXITCODE -ne 0) { throw "Publishing $project failed." }
}

# The launcher the logon task starts (see Aliquid.Launch): Native AOT, so it is not a CoreCLR process and the .NET
# start-up DLL-load variables cannot steer it. It sits beside the helper in both the full package and the helper zip.
foreach ($to in $helper, $dir) {
    dotnet publish "src\Aliquid.Launch\Aliquid.Launch.csproj" -c Release -r win-x64 -o $to -p:DebugType=none @cap
    if ($LASTEXITCODE -ne 0) { throw "Publishing the launcher failed." }
}
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md $helper

# without its deps.json a program looks for an installed .NET and quits with no window
foreach ($need in 'RodaFind.exe', 'RodaFind.deps.json', 'RodaSearchHost.exe', 'RodaSearchHost.deps.json', 'RodaSearchLauncher.exe', 'Aliquid.Engine.dll') {
    if (-not (Test-Path (Join-Path $dir $need))) { throw "$need is missing from the package." }
}
# the launcher must have no .NET runtime loader to steer: a Native AOT single file carries no managed runtimeconfig
foreach ($folder in $dir, $helper) {
    if (Test-Path (Join-Path $folder 'RodaSearchLauncher.runtimeconfig.json')) { throw "the launcher is not Native AOT: it would read the .NET start-up variables." }
    if (-not (Test-Path (Join-Path $folder 'RodaSearchLauncher.exe'))) { throw "RodaSearchLauncher.exe is missing from the helper package." }
}

foreach ($folder in $dir, $helper) {
    Compress-Archive -Path "$folder\*" -DestinationPath "$folder.zip"
    Remove-Item $folder -Recurse -Force
}
Copy-Item part.json release   # Roda reads it from the release before it downloads the zip
$sums = Get-ChildItem release -File | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n" }
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
