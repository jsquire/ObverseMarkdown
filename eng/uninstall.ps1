<#
.SYNOPSIS
Removes the current user's Obverse Markdown installation.

.DESCRIPTION
Restores the registration and shortcut changed by the installer, and removes only unchanged files
installed by that installer. Preexisting and modified files, settings, and recovery buffers are kept.

.PARAMETER InstallDirectory
The installation folder. Defaults to LocalAppData\Programs\ObverseMarkdown.
#>
[CmdletBinding()]
param(
    [string] $InstallDirectory = (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'Programs\ObverseMarkdown'),

    [Parameter(DontShow)]
    [string] $DesktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory),

    [Parameter(DontShow)]
    [string] $ClassesSubkey = 'Software\Classes'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'support\install-common.ps1')
$InstallDirectory = Get-InstallDirectory $InstallDirectory
$DesktopDirectory = [IO.Path]::GetFullPath($DesktopDirectory).TrimEnd('\')
$exe = Join-Path $InstallDirectory 'ObverseMarkdown.exe'
$statePath = Get-ContainedPath $InstallDirectory '.obverse-install.json'
$shortcutPath = Join-Path $DesktopDirectory 'Obverse Markdown.lnk'

if (-not $ClassesSubkey.StartsWith('Software\', [StringComparison]::OrdinalIgnoreCase))
{
    throw 'The registry root must be under the current user software key.'
}

if (-not (Test-Path -LiteralPath $statePath -PathType Leaf)) { throw 'No installation record was found.' }
if (Test-AppRunning $InstallDirectory) { throw 'Close Obverse Markdown before uninstalling.' }
$state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json

if ($state.Schema -ne 1 -or $state.InstallDirectory -ine $InstallDirectory -or $state.ClassesSubkey -ine $ClassesSubkey -or $state.Shortcut.Path -ine $shortcutPath -or $state.Shortcut.InstalledHash -notmatch '^[0-9A-Fa-f]{64}$' -or $state.CreatedRoot -isnot [bool])
{
    throw 'The installation record does not match this installation.'
}

$paths = @{}
foreach ($file in @($state.Files))
{
    $null = Get-ContainedPath $InstallDirectory $file.Path
    if ($file.Path -ieq '.obverse-install.json' -or $file.Hash -notmatch '^[0-9A-Fa-f]{64}$' -or $paths.ContainsKey($file.Path))
    {
        throw 'The installation record contains an invalid file entry.'
    }
    $paths[$file.Path] = $file
}

$registrations = @{}
foreach ($entry in @($state.Registrations))
{
    Assert-RegistrationEntry $entry $exe
    $id = $entry.Path + '|' + $entry.Name
    if ($registrations.ContainsKey($id)) { throw 'Duplicate registry entry in the installation record.' }
    $registrations[$id] = $entry
}

$directories = @{}
foreach ($directory in @($state.Directories))
{
    $path = Get-ContainedPath $InstallDirectory $directory
    if ($directories.ContainsKey($path)) { throw 'Duplicate directory in the installation record.' }
    $directories[$path] = $true
}

if ($null -ne $state.Shortcut.Before)
{
    if ($state.Shortcut.Before.Length -gt 1400000) { throw 'The saved shortcut is too large.' }
    $shortcutBefore = [Convert]::FromBase64String($state.Shortcut.Before)
}

$classes = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($ClassesSubkey, $true)
if ($null -eq $classes) { throw 'The per-user registry classes key is unavailable.' }

try
{
    for ($index = @($state.Registrations).Count - 1; $index -ge 0; $index--)
    {
        $null = Restore-RegistryValue $classes @($state.Registrations)[$index]
    }

    Remove-EmptyApplicationKeys $classes
    Remove-OwnedOptInRegistration $classes $exe
}
finally
{
    $classes.Dispose()
}

if (Test-Path -LiteralPath $shortcutPath -PathType Leaf)
{
    if (((Get-Item -LiteralPath $shortcutPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
    {
        throw 'The desktop shortcut is a reparse point.'
    }
    if ((Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash -eq $state.Shortcut.InstalledHash)
    {
        if ($null -ne $state.Shortcut.Before)
        {
            $temporary = Join-Path $DesktopDirectory ('.ObverseMarkdown-' + [Guid]::NewGuid().ToString('N') + '.lnk')
            try
            {
                [IO.File]::WriteAllBytes($temporary, $shortcutBefore)
                [IO.File]::Replace($temporary, $shortcutPath, [System.Management.Automation.Language.NullString]::Value)
            }
            finally
            {
                if (Test-Path -LiteralPath $temporary -PathType Leaf) { Remove-Item -LiteralPath $temporary -Force }
            }
        }
        else
        {
            Remove-Item -LiteralPath $shortcutPath -Force
        }
    }
    else
    {
        Write-Warning "Leaving modified shortcut: $shortcutPath"
    }
}

foreach ($file in @($state.Files))
{
    $path = Get-ContainedPath $InstallDirectory $file.Path
    if (Test-Path -LiteralPath $path -PathType Leaf)
    {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $file.Hash)
        {
            Remove-Item -LiteralPath $path -Force
        }
        else
        {
            Write-Warning "Leaving modified file: $path"
        }
    }
}

Remove-Item -LiteralPath $statePath -Force
foreach ($directory in @($directories.Keys | Sort-Object Length -Descending))
{
    if ((Test-Path -LiteralPath $directory -PathType Container) -and @(Get-ChildItem -LiteralPath $directory -Force).Count -eq 0)
    {
        Remove-Item -LiteralPath $directory
    }
}

if ($state.CreatedRoot -and (Test-Path -LiteralPath $InstallDirectory -PathType Container) -and @(Get-ChildItem -LiteralPath $InstallDirectory -Force).Count -eq 0)
{
    Remove-Item -LiteralPath $InstallDirectory
}

if ($ClassesSubkey -ieq 'Software\Classes')
{
    try { Notify-FileAssociationsChanged }
    catch { Write-Warning "Could not notify Windows about the application registration: $($_.Exception.Message)" }
}

Write-Host "Removed installer-managed Obverse Markdown files and registration from $InstallDirectory"
