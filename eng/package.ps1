<#
.SYNOPSIS
Creates portable ZIP packages for local use.

.DESCRIPTION
Publishes the app to a temporary directory, then packages it with per-user install and uninstall scripts.
The required packages must already be restored. Existing archives are not replaced unless -Force is specified.

.PARAMETER Runtime
One or more runtime identifiers. Defaults to win-x64 and win-arm64.

.PARAMETER Configuration
The build configuration. Defaults to Release.

.PARAMETER OutputRoot
The directory for the ZIP files. Defaults to dist under the repository root.

.PARAMETER Force
Replace existing archives with the same names.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]] $Runtime = @('win-x64', 'win-arm64'),

    [string] $Configuration = 'Release',

    [string] $OutputRoot = (Join-Path $PSScriptRoot '..\dist'),

    [switch] $Force
)

$ErrorActionPreference = 'Stop'
$OutputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$runtimes = @($Runtime | Select-Object -Unique)

foreach ($rid in $runtimes)
{
    $archive = Join-Path $OutputRoot "ObverseMarkdown-$rid.zip"

    if ((Test-Path -LiteralPath $archive) -and -not $Force)
    {
        throw "Archive already exists: $archive. Use -Force to replace it."
    }

    if (Test-Path -LiteralPath $archive -PathType Container)
    {
        throw "Archive path is a directory: $archive."
    }
}

$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('ObverseMarkdown-package-' + [Guid]::NewGuid().ToString('N'))
$stageCreated = $false

try
{
    New-Item -ItemType Directory -Path $stage -ErrorAction Stop | Out-Null
    $stageCreated = $true
    & (Join-Path $PSScriptRoot 'publish.ps1') -Runtime $runtimes -Configuration $Configuration -OutputRoot $stage -NoRestore

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null

    foreach ($rid in $runtimes)
    {
        $publish = Join-Path $stage $rid
        $exe = Join-Path $publish 'ObverseMarkdown.exe'

        if (-not (Test-Path -LiteralPath $exe -PathType Leaf))
        {
            throw "Published application not found: $exe."
        }

        $bundle = Join-Path $stage "bundle-$rid"
        $appFolder = Join-Path $bundle 'app'
        $supportFolder = Join-Path $bundle 'support'
        New-Item -ItemType Directory -Path $appFolder, $supportFolder | Out-Null
        Get-ChildItem -LiteralPath $publish -Force | Copy-Item -Destination $appFolder -Recurse -Force
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install.ps1'), (Join-Path $PSScriptRoot 'uninstall.ps1') -Destination $bundle
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'support\install-common.ps1') -Destination $supportFolder

        $stagedArchive = Join-Path $stage "ObverseMarkdown-$rid.zip"
        $archive = Join-Path $OutputRoot "ObverseMarkdown-$rid.zip"
        [System.IO.Compression.ZipFile]::CreateFromDirectory($bundle, $stagedArchive, [System.IO.Compression.CompressionLevel]::Optimal, $false)
        [System.IO.File]::Copy($stagedArchive, $archive, $Force.IsPresent)
        Write-Host "Packaged $rid to $archive"
    }
}
finally
{
    if ($stageCreated)
    {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
