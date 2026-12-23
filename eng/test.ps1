<#
.SYNOPSIS
Runs the application tests and validates vendored web assets.

.DESCRIPTION
Runs the NUnit test project and the web asset verification. Dependencies must already be restored.
Both checks run even if one fails. A nonzero exit indicates at least one check failed.

.PARAMETER Configuration
The build configuration. Defaults to Debug.

.PARAMETER NoBuild
Run the previously built test project without building it again.
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Debug',

    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$testProject = Join-Path $repositoryRoot 'tests\Obverse.Tests.csproj'
$failures = [System.Collections.Generic.List[string]]::new()
$arguments = @('--project', $testProject, '--configuration', $Configuration, '--no-restore')

if ($NoBuild)
{
    $arguments += '--no-build'
}

Push-Location $repositoryRoot

try
{
    try
    {
        & dotnet test @arguments

        if ($LASTEXITCODE -ne 0)
        {
            $failures.Add("NUnit tests failed with exit code $LASTEXITCODE.")
        }
    }
    catch
    {
        $failures.Add("NUnit tests could not run: $($_.Exception.Message)")
    }

    try
    {
        & (Join-Path $PSScriptRoot 'support\Test-WebAssets.ps1')
    }
    catch
    {
        $failures.Add("Web asset verification failed: $($_.Exception.Message)")
    }
}
finally
{
    Pop-Location
}

if ($failures.Count -gt 0)
{
    throw ($failures -join [Environment]::NewLine)
}
