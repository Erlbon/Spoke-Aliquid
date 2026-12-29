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
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md $helper

# without its deps.json a program looks for an installed .NET and quits with no window
foreach ($need in 'RodaFind.exe', 'RodaFind.deps.json', 'RodaSearchHost.exe', 'RodaSearchHost.deps.json', 'Aliquid.Engine.dll') {
    if (-not (Test-Path (Join-Path $dir $need))) { throw "$need is missing from the package." }
}

foreach ($folder in $dir, $helper) {
    Compress-Archive -Path "$folder\*" -DestinationPath "$folder.zip"
    Remove-Item $folder -Recurse -Force
}
Copy-Item part.json release   # Roda reads it from the release before it downloads the zip
$sums = Get-ChildItem release -File | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n" }
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
