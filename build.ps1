param(
    [string] $Dotnet = 'dotnet',
    [string] $Destination = (Join-Path $PSScriptRoot 'dist'),
    [switch] $NoRestore
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src/CopyCue/CopyCue.csproj'
[xml] $projectXml = Get-Content -Raw -LiteralPath $project
$version = $projectXml.Project.PropertyGroup.Version
$destinationPath = [IO.Path]::GetFullPath($Destination)
$stage = Join-Path $PSScriptRoot ('.artifacts/' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $stage 'publish'
$binary = Join-Path $stage "CopyCue-$version-win-x64"
$source = Join-Path $stage "CopyCue-$version-source"
$notices = Join-Path $binary 'runtime-notices'
$null = New-Item -ItemType Directory -Force -Path $publish, $binary, $source, $notices, $destinationPath

$publishArgs = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=None', '-o', $publish)
if ($NoRestore) { $publishArgs += '--no-restore' }
& $Dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

Copy-Item -LiteralPath (Join-Path $publish 'CopyCue.exe') -Destination $binary
foreach ($name in @('LICENSE', 'README.md', 'README.zh-CN.md')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $binary
}
foreach ($folder in @($binary, $source)) {
    $docs = Join-Path $folder 'docs'
    $null = New-Item -ItemType Directory -Path $docs -Force
    foreach ($name in @('copycue-preview.png', 'copycue-panel.png')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "docs/$name") -Destination $docs
    }
}

$assets = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src/CopyCue/obj/project.assets.json') -Raw | ConvertFrom-Json
$dependencies = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies
foreach ($packName in @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
    $dependency = $dependencies | Where-Object { $_.name -eq $packName } | Select-Object -First 1
    if ($null -eq $dependency) { throw "Runtime package missing from assets JSON: $packName" }
    $runtimeVersion = ($dependency.version.Trim('[', ']') -split ',')[0].Trim()
    $relativePackage = Join-Path $packName.ToLowerInvariant() $runtimeVersion
    $package = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object { Join-Path $_ $relativePackage } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (-not $package) { throw "Runtime package folder missing: $packName" }
    $noticeFiles = @(Get-ChildItem -LiteralPath $package -File | Where-Object { $_.Name -match '^(license|third.party.notices)(\.|$)' })
    if ($noticeFiles.Count -eq 0) { throw "Runtime license missing: $packName" }
    $noticeFolder = Join-Path $notices $packName
    $null = New-Item -ItemType Directory -Path $noticeFolder
    foreach ($file in $noticeFiles) { Copy-Item -LiteralPath $file.FullName -Destination $noticeFolder }
}

foreach ($name in @('.gitignore', 'LICENSE', 'README.md', 'README.zh-CN.md', 'build.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $source
}
foreach ($folder in @('src/CopyCue', 'checks/CopyCue.Checks')) {
    $sourceFolder = Join-Path $source $folder
    $null = New-Item -ItemType Directory -Path $sourceFolder -Force
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $folder) -File | Copy-Item -Destination $sourceFolder
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$checksums = foreach ($directory in @($binary, $source)) {
    $zipName = (Split-Path -Leaf $directory) + '.zip'
    $stagedZip = Join-Path $stage $zipName
    $releaseZip = Join-Path $destinationPath $zipName
    [IO.Compression.ZipFile]::CreateFromDirectory($directory, $stagedZip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Move-Item -LiteralPath $stagedZip -Destination $releaseZip -Force
    $hash = (Get-FileHash -LiteralPath $releaseZip -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Output "$hash  $zipName"
}
$checksums | Set-Content -LiteralPath (Join-Path $destinationPath 'SHA256SUMS.txt') -Encoding ascii
$checksums
