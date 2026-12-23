<#
.SYNOPSIS
Verifies that every vendored npm asset is pinned, aged, and unmodified.

.DESCRIPTION
Reads eng\support\web-assets.json and checks each package entry against the npm registry.

- The version is an exact release version, never a range, tag, or prerelease.
- The version was published more than minimumAgeDays (never fewer than 7) before its recorded adoptedOn date, and adoptedOn is not in the future.
  An owner-approved entry in ageExceptions skips only this age check, and only for its exact name and version.
- The registry integrity for that version matches the recorded integrity.
- The version is not deprecated.
- Every runtime dependency of that version is also listed in the manifest.
- Every vendored file exists and matches its recorded SHA-256 hash.

Any failure writes an error and the script exits with code 1.

.PARAMETER ManifestPath
The manifest to verify. Defaults to eng\support\web-assets.json.
#>
[CmdletBinding()]
param(
    [string] $ManifestPath = (Join-Path $PSScriptRoot 'web-assets.json')
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$manifest = Get-Content $ManifestPath -Raw | ConvertFrom-Json
$minimumAgeDays = [Math]::Max(7, [double] $manifest.minimumAgeDays)
$now = [DateTimeOffset]::UtcNow
$failures = [System.Collections.Generic.List[string]]::new()

if ([double] $manifest.minimumAgeDays -lt 7)
{
    $failures.Add("minimumAgeDays is $($manifest.minimumAgeDays). It must be 7 or more.")
}

$listedNames = @($manifest.packages | ForEach-Object { $_.name })
$ageExceptions = @($manifest.ageExceptions | Where-Object { $null -ne $_ })

foreach ($exception in $ageExceptions)
{
    if (-not $exception.name -or $exception.version -notmatch '^\d+\.\d+\.\d+$' -or -not $exception.approvedOn -or -not $exception.reason)
    {
        $failures.Add("Age exception for '$($exception.name)' needs a name, an exact version, approvedOn, and reason.")
    }
}

foreach ($package in $manifest.packages)
{
    $label = "$($package.name)@$($package.version)"

    if ($package.version -notmatch '^\d+\.\d+\.\d+$')
    {
        $failures.Add("$label is not an exact release version.")
        continue
    }

    $registry = Invoke-RestMethod "https://registry.npmjs.org/$($package.name.Replace('/', '%2F'))"
    $release = $registry.versions.($package.version)

    if ($null -eq $release)
    {
        $failures.Add("$label does not exist in the npm registry.")
        continue
    }

    $published = [DateTimeOffset] $registry.time.($package.version)
    $adopted = [DateTimeOffset] $package.adoptedOn

    if ($adopted -gt $now)
    {
        $failures.Add("$label has an adoptedOn date in the future.")
    }

    $exception = $ageExceptions | Where-Object { $_.name -ceq $package.name -and $_.version -ceq $package.version } | Select-Object -First 1

    if ($exception)
    {
        Write-Warning "$label skips the minimum age check by owner exception approved $($exception.approvedOn). $($exception.reason)"
    }
    elseif (($adopted - $published).TotalDays -le $minimumAgeDays)
    {
        $failures.Add("$label was published $($published.ToString('u')), not more than $minimumAgeDays days before adoption on $($adopted.ToString('u')).")
    }

    if ($release.dist.integrity -ne $package.integrity)
    {
        $failures.Add("$label integrity does not match the registry.")
    }

    if ($release.deprecated)
    {
        $failures.Add("$label is deprecated. $($release.deprecated)")
    }

    foreach ($dependency in @($release.dependencies.PSObject.Properties.Name))
    {
        if ($dependency -and $listedNames -notcontains $dependency)
        {
            $failures.Add("$label depends on $dependency, which is not in the manifest.")
        }
    }

    foreach ($file in $package.files)
    {
        $path = Join-Path $repositoryRoot $file.path

        if (-not (Test-Path $path -PathType Leaf))
        {
            $failures.Add("$label file $($file.path) is missing.")
        }
        elseif ((Get-FileHash $path -Algorithm SHA256).Hash -ne $file.sha256)
        {
            $failures.Add("$label file $($file.path) does not match its recorded SHA-256.")
        }
    }
}

if ($failures.Count -gt 0)
{
    $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    throw 'Web asset verification failed.'
}

Write-Host "Verified $(@($manifest.packages).Count) npm package(s)."
