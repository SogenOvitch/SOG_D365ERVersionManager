<#
.SYNOPSIS
    Installs the SOG_ER model (D365ERVersionManager's service in Finance and Operations) on a devbox and builds it.

.DESCRIPTION
    SOG_ER holds the service that lists, exports and imports Electronic Reporting configurations. This script:
    1. puts the SOG_ER package into the packages folder: a link to this folder (-Mode Link, the default: edits made in
       Visual Studio land here) or a copy (-Mode Copy). A link also gives NETWORK SERVICE, the account of the AOS and
       the batch service, read access to the package in this folder: without it neither starts;
    2. builds it with the X++ compiler (xppc) of that packages folder, as Visual Studio's "Build model" does;
    3. says what is left: restart the web service (iisreset) so the AOS loads the new model, and refresh the models
       in Visual Studio (Dynamics 365, Model management, Refresh models) to see it there.
    Nothing else is changed: the model has no table and no data entity. Its security role reaches D365 with the next
    database synchronization, which a system administrator does not need.

    Run it as administrator on the devbox, with Visual Studio closed or the model not open. For other environments
    build a deployable package of SOG_ER from Visual Studio or the build pipeline instead, without SOG_ERTests.

.PARAMETER PackagesFolder
    The packages folder of the AOS. Default: C:\AOSService\PackagesLocalDirectory, or K:\AOSService\... when that is
    where the AOS is.

.PARAMETER Mode
    Link (default) or Copy.

.PARAMETER Tests
    Installs SOG_ERTests as well, to run the tests of the service:
    <packages folder>\bin\SysTestConsole.17.0.exe /test:SOG_ERConfigurationServiceTest

.PARAMETER Uninstall
    Removes SOG_ERTests, and SOG_ER unless -Tests is given, from the packages folder (the link only, or the copy). The
    read access given for a link stays.

.EXAMPLE
    .\install-SOG_ER.ps1
    .\install-SOG_ER.ps1 -Tests
    .\install-SOG_ER.ps1 -Tests -Uninstall     (removes the tests only)
    .\install-SOG_ER.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string] $PackagesFolder,
    [ValidateSet('Link', 'Copy')] [string] $Mode = 'Link',
    [switch] $Tests,
    [switch] $Uninstall
)

$ErrorActionPreference = 'Stop'

if (-not $PackagesFolder) {
    $PackagesFolder = @('C:\AOSService\PackagesLocalDirectory', 'K:\AOSService\PackagesLocalDirectory') |
        Where-Object { Test-Path (Join-Path $_ 'bin\xppc.exe') } | Select-Object -First 1
    if (-not $PackagesFolder) { throw 'No packages folder with bin\xppc.exe found: pass -PackagesFolder.' }
}
$compiler = Join-Path $PackagesFolder 'bin\xppc.exe'
if (-not (Test-Path $compiler)) { throw "$PackagesFolder has no bin\xppc.exe: is it the packages folder of the AOS?" }

function Remove-Package([string] $model) {
    $target = Join-Path $PackagesFolder $model
    $existing = Get-Item $target -ErrorAction SilentlyContinue
    if (-not $existing) { return }
    # A junction is removed as a link: its target, this folder, is left alone.
    if ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint) { [IO.Directory]::Delete($target, $false) }
    else { Remove-Item -Recurse -Force $target }
    Write-Host "Removed $target."
}

function Install-Package([string] $model) {
    $source = Join-Path $PSScriptRoot $model
    if (-not (Test-Path $source)) { throw "$source does not exist: the tests are in the repository only, not in a release." }
    $target = Join-Path $PackagesFolder $model
    $existing = Get-Item $target -ErrorAction SilentlyContinue
    if ($existing -and -not ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "$target exists and is not a link: remove it first (-Uninstall), or build it from Visual Studio."
    }
    Remove-Package $model

    if ($Mode -eq 'Link') {
        # The AOS and the batch service run as NETWORK SERVICE (S-1-5-20) and read a link with its target's permissions.
        # One unreadable package, such as a clone under C:\Users, stops both at start-up.
        icacls "$source" /grant '*S-1-5-20:(OI)(CI)RX' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not give NETWORK SERVICE read access to $source. Nothing was linked." }
        cmd /c mklink /J "$target" "$source" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not link $target to $source." }
        Write-Host "Linked $target to $source, readable by NETWORK SERVICE."
    }
    else {
        Copy-Item -Recurse $source $target
        Get-ChildItem $target -Directory -Recurse | Where-Object { $_.Name -in 'bin', 'XppMetadata', 'Resources' } | Remove-Item -Recurse -Force
        Write-Host "Copied $source to $target."
    }

    $output = Join-Path $target 'bin'
    $log = Join-Path $target 'BuildModelResult.log'
    New-Item -ItemType Directory -Force $output | Out-Null
    & $compiler "-metadata=$PackagesFolder" "-compilermetadata=$PackagesFolder" "-modelmodule=$model" "-output=$output" `
                "-referenceFolder=$PackagesFolder" "-refPath=$(Join-Path $PackagesFolder 'bin')" "-log=$log" | Out-Null
    $exit = $LASTEXITCODE
    Get-Content $log | Where-Object { $_ -match '^(Errors|Warnings)|Compile Error' } | ForEach-Object { Write-Host $_ }
    if ($exit -ne 0) { throw "The build of $model failed (xppc exit code $exit): see $log." }
    # The X++ compiler leaves the label files out: without this, D365 shows the ids instead of the texts
    if (Test-Path (Join-Path $target "$model\AxLabelFile")) {
        $labels = & (Join-Path $PackagesFolder 'bin\LabelC.exe') "-metadata=$PackagesFolder" "-output=$target" "-modelmodule=$model"
        if ($LASTEXITCODE -ne 0) { $labels | Out-Host; throw "The labels of $model could not be compiled (LabelC exit code $LASTEXITCODE)." }
    }
    Write-Host "Built $model into $output."
}

if ($Uninstall) {
    Remove-Package 'SOG_ERTests'
    if (-not $Tests) { Remove-Package 'SOG_ER' }
    Write-Host 'Restart the web service (iisreset) so the AOS unloads what was removed.'
    return
}

Install-Package 'SOG_ER'
if ($Tests) { Install-Package 'SOG_ERTests' }

Write-Host 'Left to do: restart the web service (iisreset), then refresh the models in Visual Studio. For the security role, synchronize the database.'
