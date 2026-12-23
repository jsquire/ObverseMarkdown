<#
.SYNOPSIS
Publishes portable Native AOT builds of Obverse Markdown.

.DESCRIPTION
Publishes ObverseMarkdown for each requested runtime into "<OutputRoot>\<runtime>".
Each folder is self-contained. Copy it anywhere and run ObverseMarkdown.exe.

.PARAMETER Runtime
One or more runtime identifiers. Defaults to win-x64 and win-arm64.

.PARAMETER Configuration
The build configuration. Defaults to Release.

.PARAMETER OutputRoot
The folder that receives one subfolder per runtime. Defaults to "dist" under the repository root.

.PARAMETER NoRestore
Skips package restore. Use when packages for every runtime are already restored.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]] $Runtime = @('win-x64', 'win-arm64'),

    [string] $Configuration = 'Release',

    [string] $OutputRoot = (Join-Path $PSScriptRoot '..\dist'),

    [switch] $NoRestore
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\App\ObverseMarkdown.csproj'

# dotnet publish resolves a relative output path against the project folder, so anchor it to the caller's location.
$OutputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)

foreach ($rid in $Runtime)
{
    $publishDir = Join-Path $OutputRoot $rid

    if (-not $NoRestore)
    {
        dotnet restore $project -r $rid
        if ($LASTEXITCODE -ne 0) { throw "Restore failed for $rid." }
    }

    dotnet publish $project -c $Configuration -r $rid --no-restore -warnaserror "-p:PublishDir=$publishDir\"
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $rid." }

    Write-Host "Published $rid to $publishDir"
}
