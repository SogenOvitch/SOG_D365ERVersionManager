<#
.SYNOPSIS
    Makes the files that install the SOG_ER model on other environments, on a devbox.

.DESCRIPTION
    Writes to the output folder:
    - SOG_ER-<version>.axmodel: the model with its source, for development environments (ModelUtil -import, then build);
    - SOG_ER-<version>-platform-<platform version>.zip: a deployable package, for sandbox and production environments.
      It holds compiled code: apply it to environments on the platform version in its name, or a later one.

    The model is compiled from a copy in ProgramData. The packages folder is only read: SOG_ER does not have to
    be installed there, and its tests never end up in the package.

    For production, Microsoft recommends a package made by a build environment: add SOG_ER to your build instead.

.PARAMETER Output
    Default: ..\artifacts.

.PARAMETER PackagesFolder
    The packages folder of the AOS. Default: C:\AOSService\PackagesLocalDirectory, or K:\AOSService\... when that is
    where the AOS is.

.EXAMPLE
    .\package-SOG_ER.ps1
#>
[CmdletBinding()]
param(
    [string] $Output,
    [string] $PackagesFolder
)

$ErrorActionPreference = 'Stop'
# Not a default in param(): Windows PowerShell leaves $PSScriptRoot empty there when started with -File.
if (-not $Output) { $Output = Join-Path (Split-Path $PSScriptRoot) 'artifacts' }

if (-not $PackagesFolder) {
    $PackagesFolder = @('C:\AOSService\PackagesLocalDirectory', 'K:\AOSService\PackagesLocalDirectory') |
        Where-Object { Test-Path (Join-Path $_ 'bin\xppc.exe') } | Select-Object -First 1
    if (-not $PackagesFolder) { throw 'No packages folder with bin\xppc.exe found: pass -PackagesFolder.' }
}
$bin = Join-Path $PackagesFolder 'bin'
$platform = (Get-Item (Join-Path $bin 'AOSKernel.dll')).VersionInfo.FileVersion
$webRoot = Join-Path (Split-Path $PackagesFolder) 'webroot'

[xml] $descriptor = Get-Content (Join-Path $PSScriptRoot 'SOG_ER\Descriptor\SOG_ER.xml') -Raw
$info = $descriptor.AxModelInfo
$version = "$($info.VersionMajor).$($info.VersionMinor).$($info.VersionBuild)"

# Not under the profile of the user: the compiler and the packager write the path, and so the user name, into the files
$work = Join-Path $env:ProgramData "SOG_ER-package-$PID"
$metadata = Join-Path $work 'metadata'
$model = Join-Path $metadata 'SOG_ER'
$parts = Join-Path $work 'parts'
$temp = $env:TEMP, $env:TMP
try {
    New-Item -ItemType Directory -Force $model, $parts, $Output | Out-Null
    $Output = (Resolve-Path $Output).Path
    $env:TEMP = $env:TMP = $work
    Copy-Item -Recurse (Join-Path $PSScriptRoot 'SOG_ER\Descriptor'), (Join-Path $PSScriptRoot 'SOG_ER\SOG_ER') $model

    Write-Host 'Exporting the model'
    & (Join-Path $bin 'ModelUtil.exe') -export "-metadatastorepath=$metadata" -modelname=SOG_ER "-outputpath=$work" | Out-Null
    $export = @(Get-ChildItem $work -Filter '*.axmodel')
    if ($LASTEXITCODE -ne 0 -or $export.Count -ne 1) { throw "ModelUtil did not export the model (exit code $LASTEXITCODE)." }
    $axmodel = Join-Path $Output "SOG_ER-$version.axmodel"
    Copy-Item -Force $export[0].FullName $axmodel

    Write-Host 'Compiling the model'
    $log = Join-Path $work 'build.log'
    New-Item -ItemType Directory (Join-Path $model 'bin') | Out-Null
    & (Join-Path $bin 'xppc.exe') "-metadata=$metadata" "-compilermetadata=$PackagesFolder" '-modelmodule=SOG_ER' "-output=$(Join-Path $model 'bin')" `
                                  "-referenceFolder=$PackagesFolder" "-refPath=$bin" "-log=$log" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Get-Content $log | Where-Object { $_ -match '^(Errors|Warnings)|Compile Error' } | ForEach-Object { Write-Host $_ }
        throw "The build of SOG_ER failed (xppc exit code $LASTEXITCODE)."
    }
    $labels = & (Join-Path $bin 'LabelC.exe') "-metadata=$metadata" "-output=$model" '-modelmodule=SOG_ER'
    if ($LASTEXITCODE -ne 0) { $labels | Out-Host; throw "The labels of SOG_ER could not be compiled (LabelC exit code $LASTEXITCODE)." }

    Write-Host 'Making the deployable package'
    # What Visual Studio and the build environment run: one package per module, joined, then put into the installer of D365
    Import-Module (Join-Path $bin 'CreatePackage.psm1') -Function New-XppRuntimePackage
    New-XppRuntimePackage -packageName SOG_ER -packageDrop $model -outputDir $parts -metadataDir $metadata -packageVersion $platform `
                          -binDir $bin -copyRight 'MIT licence' -webRoot $webRoot 6> $null | Out-Null
    if (-not (Get-ChildItem $parts -File)) { throw 'No runtime package was made.' }

    Add-Type -Path (Join-Path $bin 'Microsoft.Dynamics.AXCreateDeployablePackageBase.dll')
    $builder = [Microsoft.Dynamics.AXCreateDeployablePackageBase.BuildDeployablePackages]
    $combined = Join-Path $work 'combined.zip'
    $package = Join-Path $Output "SOG_ER-$version-platform-$platform.zip"
    if (Test-Path $package) { Remove-Item $package }
    [void] $builder::CreateMetadataPackage($parts, $combined)
    if (-not $builder::MergePackage((Join-Path $bin 'BaseMetadataDeployablePackage.zip'), $combined, $package, $true, '')) {
        throw 'The runtime package could not be put into a deployable package.'
    }
}
finally {
    $env:TEMP, $env:TMP = $temp
    if (Test-Path $work) { Remove-Item -Recurse -Force $work }
}

Write-Host ''
Write-Host "Done: $axmodel"
Write-Host "      $package"
