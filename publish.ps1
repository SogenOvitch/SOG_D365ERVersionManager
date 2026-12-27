<#
.SYNOPSIS
    Publishes D365ERVersionManager: one self-contained exe, and the SOG_ER model beside it.

.DESCRIPTION
    - D365ERVersionManager.exe: a single file for win-x64, runs without .NET installed.
    - xpp\: the SOG_ER model (X++ source of the service the tool calls), install-SOG_ER.ps1, which installs and builds it
      on a devbox, and package-SOG_ER.ps1, which makes a deployable package of it.
    - LICENSE and licenses\: this program's licence, and those of the packages and of the .NET runtime it ships.

    -Zip also writes artifacts\D365ERVersionManager-<version>.zip, the file to attach to a release; the version is the one
    of Directory.Build.props.

    -Package also runs package-SOG_ER.ps1, on a devbox: the SOG_ER model as an .axmodel file and as a deployable package,
    in artifacts.

    The first run downloads the win-x64 runtime packs from nuget.org if they are not in the NuGet cache.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -Output C:\Tools\D365ERVersionManager
    .\publish.ps1 -Zip -Package
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $Output,
    [switch] $Zip,
    [switch] $Package
)

$ErrorActionPreference = 'Stop'
# Not a default in param(): Windows PowerShell leaves $PSScriptRoot empty there when started with -File.
if (-not $Output) { $Output = Join-Path $PSScriptRoot 'publish' }
$artifacts = Join-Path $PSScriptRoot 'artifacts'
$app = Join-Path $PSScriptRoot 'src\D365ERVersionManager\D365ERVersionManager.csproj'

if (Test-Path $Output) {
    # -Output can be any folder: only one that this script made is emptied
    if ((Get-ChildItem $Output) -and -not (Test-Path (Join-Path $Output 'D365ERVersionManager.exe'))) {
        throw "$Output holds something else: choose an empty folder."
    }
    Remove-Item -Recurse -Force $Output
}

Write-Host "Publishing the app to $Output"
dotnet publish $app -c $Configuration -r win-x64 --self-contained true -p:DebugType=none -nologo `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o $Output
if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)." }
Get-ChildItem $Output -File -Include '*.pdb', '*.xml' -Recurse | Remove-Item -Force

$xpp = Join-Path $Output 'xpp'
Write-Host "Copying the SOG_ER model to $xpp"
New-Item -ItemType Directory (Join-Path $xpp 'SOG_ER') | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'xpp\*.ps1') $xpp
# Not what a build adds beside them (bin, XppMetadata, logs), nor the tests
Copy-Item -Recurse (Join-Path $PSScriptRoot 'xpp\SOG_ER\Descriptor'), (Join-Path $PSScriptRoot 'xpp\SOG_ER\SOG_ER') (Join-Path $xpp 'SOG_ER')

# The licences of what is shipped: the packages whose assemblies are in the output (a package used to build only has
# '_._' placeholders in NuGet's assets file), and the .NET runtime inside the exe.
Write-Host 'Collecting the licences'
Copy-Item (Join-Path $PSScriptRoot 'LICENSE') $Output
$licenses = Join-Path $Output 'licenses'
New-Item -ItemType Directory $licenses | Out-Null
$shipped = @{}
$assets = Get-Content (Join-Path (Split-Path $app) 'obj\project.assets.json') -Raw | ConvertFrom-Json
$packageFolders = $assets.packageFolders.PSObject.Properties.Name
foreach ($target in $assets.targets.PSObject.Properties.Value) {
    foreach ($library in $target.PSObject.Properties) {
        if ($library.Value.type -ne 'package') { continue }
        $files = @($library.Value.runtime, $library.Value.native, $library.Value.runtimeTargets | Where-Object { $_ } | ForEach-Object { $_.PSObject.Properties.Name })
        if ($files | Where-Object { $_ -notlike '*/_._' }) { $shipped[$library.Name] = $true }
    }
}
foreach ($framework in $assets.project.frameworks.PSObject.Properties.Value) {
    foreach ($pack in $framework.downloadDependencies) {
        if ($pack.name -notin 'Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64') { continue }
        $shipped["$($pack.name)/$($pack.version.Trim('[', ']').Split(',')[0])"] = $true
    }
}
$list = foreach ($name in $shipped.Keys | Sort-Object) {
    $id, $version = $name.Split('/')
    $folder = $packageFolders | ForEach-Object { Join-Path $_ "$id\$version".ToLowerInvariant() } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $folder) { throw "The package $name is not in the NuGet folders: its licence cannot be copied." }

    [xml] $nuspec = Get-Content (Get-ChildItem $folder -Filter '*.nuspec').FullName -Raw
    $license = $nuspec.package.metadata.license
    $terms = if ($license -and $license.type -eq 'expression') { $license.InnerText } else { 'its own terms' }
    $authors = $nuspec.package.metadata.authors
    $title = if ($authors -and $authors -ne $id) { "$id $version, by $authors" } else { "$id $version" }   # NuGet's default: the id
    $files = @(Get-ChildItem $folder -File) + @(Get-ChildItem (Join-Path $folder 'license') -File -ErrorAction SilentlyContinue) |
        Where-Object { $_.Name -match 'licen[sc]e|third-?party-?notices' }
    if ($files) {
        $copy = New-Item -ItemType Directory (Join-Path $licenses $id)
        $files | Copy-Item -Destination $copy
        "${title}: $terms, see $id\"
    }
    elseif ($terms -eq 'its own terms') { throw "The package $name has no licence file." }
    else { "${title}: $terms" }
}
@(
    'D365ERVersionManager is under the MIT licence (LICENSE, one folder up). It ships the components below, each under its own licence.'
    ''
    $list
) | Set-Content (Join-Path $licenses 'README.txt') -Encoding UTF8

if ($Zip) {
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $Output 'D365ERVersionManager.exe')).ProductVersion.Split('+')[0]
    New-Item -ItemType Directory -Force $artifacts | Out-Null
    $zipPath = Join-Path $artifacts "D365ERVersionManager-$version.zip"
    Write-Host "Zipping $zipPath"
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $root = (Resolve-Path $Output).Path.TrimEnd('\')
    $archive = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        # One by one: Compress-Archive of Windows PowerShell writes '\' in the names, which the zip format does not allow.
        foreach ($file in Get-ChildItem $root -Recurse -File) {
            $entry = 'D365ERVersionManager/' + $file.FullName.Substring($root.Length + 1).Replace('\', '/')
            [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, 'Optimal')
        }
    }
    finally { $archive.Dispose() }
}

if ($Package) { & (Join-Path $PSScriptRoot 'xpp\package-SOG_ER.ps1') -Output $artifacts }

Write-Host ''
Write-Host "Done: $(Join-Path $Output 'D365ERVersionManager.exe')"
if ($Zip) { Write-Host "      $zipPath" }
