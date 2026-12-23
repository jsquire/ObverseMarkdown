<#
.SYNOPSIS
Installs Obverse Markdown for the current user.

.DESCRIPTION
Copies the portable app, registers its application name, and creates a desktop shortcut.
Existing files and shortcuts are replaced only when they were created by this installer and have not changed.
The user's default app and Obverse Markdown's settings and recovery buffers are not changed.

.PARAMETER SourceDirectory
The published application folder. Defaults to the app folder beside this script.

.PARAMETER InstallDirectory
The destination. Defaults to the current user's LocalAppData\Programs\ObverseMarkdown folder.
#>
[CmdletBinding()]
param(
    [string] $SourceDirectory = (Join-Path $PSScriptRoot 'app'),

    [string] $InstallDirectory = (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'Programs\ObverseMarkdown'),

    [Parameter(DontShow)]
    [string] $DesktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory),

    [Parameter(DontShow)]
    [string] $ClassesSubkey = 'Software\Classes'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'support\install-common.ps1')
$SourceDirectory = Get-InstallDirectory $SourceDirectory
$InstallDirectory = Get-InstallDirectory $InstallDirectory
$DesktopDirectory = [IO.Path]::GetFullPath($DesktopDirectory).TrimEnd('\')
$exe = Join-Path $InstallDirectory 'ObverseMarkdown.exe'
$legacyExe = Join-Path $InstallDirectory 'Obverse.App.exe'
$statePath = Get-ContainedPath $InstallDirectory '.obverse-install.json'
$shortcutPath = Join-Path $DesktopDirectory 'Obverse Markdown.lnk'
$command = "`"$exe`" `"%1`""
$legacyCommand = "`"$legacyExe`" `"%1`""

if (-not $ClassesSubkey.StartsWith('Software\', [StringComparison]::OrdinalIgnoreCase))
{
    throw 'The registry root must be under the current user software key.'
}

if ($SourceDirectory.Equals($InstallDirectory, [StringComparison]::OrdinalIgnoreCase) -or
    $SourceDirectory.StartsWith($InstallDirectory + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $InstallDirectory.StartsWith($SourceDirectory + '\', [StringComparison]::OrdinalIgnoreCase))
{
    throw 'The source and installation folders must be separate.'
}

if (-not (Test-Path -LiteralPath $SourceDirectory -PathType Container) -or
    -not (Test-Path -LiteralPath $DesktopDirectory -PathType Container))
{
    throw 'The published app folder or desktop folder does not exist.'
}

if (((Get-Item -LiteralPath $SourceDirectory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
{
    throw 'The published app folder is a reparse point.'
}

foreach ($required in @('ObverseMarkdown.exe', 'ObverseMarkdown.pri', 'web\index.html'))
{
    if (-not (Test-Path -LiteralPath (Join-Path $SourceDirectory $required) -PathType Leaf))
    {
        throw "The published app is missing $required."
    }
}

if (Test-AppRunning $InstallDirectory)
{
    throw 'Close Obverse Markdown before installing.'
}

$state = $null
$stateBeforeHash = $null
$createdRoot = $false
$previousFiles = @{}
$ownedDirectories = @{}
$previousRegistrations = @{}
if (Test-Path -LiteralPath $statePath -PathType Leaf)
{
    $stateBeforeHash = (Get-FileHash -LiteralPath $statePath -Algorithm SHA256).Hash
    $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
    if ($state.Schema -ne 1 -or $state.InstallDirectory -ine $InstallDirectory -or $state.ClassesSubkey -ine $ClassesSubkey -or $state.Shortcut.Path -ine $shortcutPath -or $state.CreatedRoot -isnot [bool])
    {
        throw 'The existing installation record does not match this installation.'
    }
    $createdRoot = $state.CreatedRoot

    foreach ($directory in @($state.Directories))
    {
        $null = Get-ContainedPath $InstallDirectory $directory
        if ($ownedDirectories.ContainsKey($directory)) { throw 'Duplicate directory in the installation record.' }
        $ownedDirectories[$directory] = $true
    }

    foreach ($entry in @($state.Files))
    {
        $null = Get-ContainedPath $InstallDirectory $entry.Path
        if ($entry.Hash -notmatch '^[0-9A-Fa-f]{64}$' -or $previousFiles.ContainsKey($entry.Path))
        {
            throw 'The installation record contains an invalid file entry.'
        }

        $previousFiles[$entry.Path] = $entry
    }

    foreach ($entry in @($state.Registrations))
    {
        Assert-RegistrationEntry $entry $exe
        $id = $entry.Path + '|' + $entry.Name
        if ($previousRegistrations.ContainsKey($id)) { throw 'Duplicate registry entry in the installation record.' }
        $previousRegistrations[$id] = $entry
    }
}

$shell = New-Object -ComObject WScript.Shell
$shortcutBefore = $null
$shortcutExists = Test-Path -LiteralPath $shortcutPath -PathType Leaf
$shortcutBeforeHash = $null
if ((Test-Path -LiteralPath $shortcutPath) -and -not $shortcutExists)
{
    throw "The desktop shortcut path is not a file: $shortcutPath"
}
if ($shortcutExists)
{
    if (((Get-Item -LiteralPath $shortcutPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
    {
        throw 'The desktop shortcut is a reparse point.'
    }
    $shortcutBeforeHash = (Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash
    $shortcut = $shell.CreateShortcut($shortcutPath)
    if ($shortcut.TargetPath -ine $exe -and $shortcut.TargetPath -ine $legacyExe)
    {
        throw "The desktop shortcut already belongs to another application: $shortcutPath"
    }

    if ($state -and $shortcutBeforeHash -ne $state.Shortcut.InstalledHash)
    {
        throw 'The desktop shortcut changed since installation.'
    }

    if (-not $state)
    {
        $shortcutBefore = [Convert]::ToBase64String([IO.File]::ReadAllBytes($shortcutPath))
    }
}
elseif ($state)
{
    throw 'The installed desktop shortcut is missing. Remove the installation before installing again.'
}

if ($state)
{
    $shortcutBefore = $state.Shortcut.Before
}

$sourceFiles = [System.Collections.Generic.List[object]]::new()
$sourcePaths = @{}
foreach ($item in Get-ChildItem -LiteralPath $SourceDirectory -Recurse -Force)
{
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
    {
        throw 'The published app contains a reparse point.'
    }

    if (-not $item.PSIsContainer)
    {
        $relative = $item.FullName.Substring($SourceDirectory.Length).TrimStart('\')
        if ($relative -in @('.obverse-install.json', 'uninstall.ps1', 'support\install-common.ps1') -or $sourcePaths.ContainsKey($relative))
        {
            throw "The published app contains a reserved or duplicate path: $relative"
        }
        $sourcePaths[$relative] = $true
        $sourceFiles.Add([pscustomobject]@{ Path = $relative; Source = $item.FullName })
    }
}

$sourceFiles.Add([pscustomobject]@{ Path = 'uninstall.ps1'; Source = (Join-Path $PSScriptRoot 'uninstall.ps1') })
$sourceFiles.Add([pscustomobject]@{ Path = 'support\install-common.ps1'; Source = (Join-Path $PSScriptRoot 'support\install-common.ps1') })
$filePlan = [System.Collections.Generic.List[object]]::new()
$ownedFiles = @{}
foreach ($entry in $previousFiles.Values)
{
    $ownedFiles[$entry.Path] = $entry
}

foreach ($file in $sourceFiles)
{
    if (-not (Test-Path -LiteralPath $file.Source -PathType Leaf)) { throw "Missing install file: $($file.Path)" }
    $target = Get-ContainedPath $InstallDirectory $file.Path
    $hash = (Get-FileHash -LiteralPath $file.Source -Algorithm SHA256).Hash
    $exists = Test-Path -LiteralPath $target -PathType Leaf
    $currentHash = if ($exists) { (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash } else { $null }

    if ($exists -and $currentHash -ne $hash -and
        (-not $previousFiles.ContainsKey($file.Path) -or $previousFiles[$file.Path].Hash -ne $currentHash))
    {
        throw "Refusing to overwrite an unowned or modified file: $target"
    }

    if (-not $exists -or $previousFiles.ContainsKey($file.Path))
    {
        $ownedFiles[$file.Path] = [pscustomobject]@{ Path = $file.Path; Hash = $hash }
    }

    if (-not $exists -or $currentHash -ne $hash)
    {
        $filePlan.Add([pscustomobject]@{ Path = $file.Path; Source = $file.Source; Target = $target; Hash = $hash; BeforeHash = $currentHash })
    }
}

$classes = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($ClassesSubkey, $true)
if ($null -eq $classes) { throw 'The per-user registry classes key is unavailable.' }
$transaction = Join-Path ([IO.Path]::GetTempPath()) ('ObverseMarkdown-install-' + [Guid]::NewGuid().ToString('N'))
$transactionCreated = $false
$appliedFiles = [System.Collections.Generic.List[object]]::new()
$appliedRegistry = [System.Collections.Generic.List[object]]::new()
$createdDirectoriesNow = [System.Collections.Generic.List[string]]::new()
$createdRootNow = $false
$shortcutApplied = $false
$shortcutInstalledHash = $null
$cleanup = $true

try
{
    $desired = [System.Collections.Generic.List[object]]::new()
    $desired.Add([pscustomobject]@{ Path = 'Applications\ObverseMarkdown.exe'; Name = 'FriendlyAppName'; Value = 'Obverse Markdown' })
    $desired.Add([pscustomobject]@{ Path = 'Applications\ObverseMarkdown.exe\shell\open\command'; Name = ''; Value = $command })
    $existingCommand = Get-RegistryValueState $classes 'Applications\ObverseMarkdown.exe\shell\open\command' ''
    if ($existingCommand.Exists -and $existingCommand.Value -ine $command)
    {
        throw 'Another application is registered under ObverseMarkdown.exe.'
    }
    $existingName = Get-RegistryValueState $classes 'Applications\ObverseMarkdown.exe' 'FriendlyAppName'
    if ($existingName.Exists -and $existingName.Value -cne 'Obverse Markdown')
    {
        throw 'Another application name is registered under ObverseMarkdown.exe.'
    }

    foreach ($legacyPath in @('Applications\Obverse.App.exe\shell\open\command', 'ObverseMarkdown.md\shell\open\command'))
    {
        $legacy = Get-RegistryValueState $classes $legacyPath ''
        if (($legacy.Exists -and $legacy.Value -ieq $legacyCommand) -or $previousRegistrations.ContainsKey($legacyPath + '|'))
        {
            if ($legacyPath -like 'Applications\*')
            {
                $desired.Add([pscustomobject]@{ Path = 'Applications\Obverse.App.exe'; Name = 'FriendlyAppName'; Value = 'Obverse Markdown' })
            }

            $desired.Add([pscustomobject]@{ Path = $legacyPath; Name = ''; Value = $command })
        }
    }

    $registrations = [System.Collections.Generic.List[object]]::new()
    foreach ($item in $desired)
    {
        $id = $item.Path + '|' + $item.Name
        $current = Get-RegistryValueState $classes $item.Path $item.Name
        if ($previousRegistrations.ContainsKey($id))
        {
            $original = $previousRegistrations[$id]
            if (-not $current.Exists -or $current.Value -cne $original.InstalledValue)
            {
                throw "A managed registry value changed: $($item.Path)."
            }

            $before = $original.Before
        }
        else
        {
            $before = $current
        }

        $entry = [pscustomobject]@{ Path = $item.Path; Name = $item.Name; InstalledValue = $item.Value; Before = $before; BeforeApply = $current }
        Assert-RegistrationEntry $entry $exe
        $registrations.Add($entry)
    }

    New-Item -ItemType Directory -Path $transaction -ErrorAction Stop | Out-Null
    $transactionCreated = $true
    if (-not (Test-Path -LiteralPath $InstallDirectory -PathType Container))
    {
        New-Item -ItemType Directory -Path $InstallDirectory -ErrorAction Stop | Out-Null
        $createdRoot = $true
        $createdRootNow = $true
    }

    foreach ($file in $filePlan)
    {
        if (Test-AppRunning $InstallDirectory) { throw 'Obverse Markdown started during installation.' }
        $target = Get-ContainedPath $InstallDirectory $file.Path
        $currentHash = if (Test-Path -LiteralPath $target -PathType Leaf) { (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash } else { $null }
        if ($currentHash -ne $file.BeforeHash -or (Get-FileHash -LiteralPath $file.Source -Algorithm SHA256).Hash -ne $file.Hash)
        {
            throw "A file changed during installation: $($file.Path)"
        }

        $parent = Split-Path $target -Parent
        $currentDirectory = $InstallDirectory
        $relativeParent = $parent.Substring($InstallDirectory.Length).TrimStart('\')
        if ($relativeParent)
        {
            foreach ($segment in $relativeParent.Split('\'))
            {
                $currentDirectory = Join-Path $currentDirectory $segment
                $relativeDirectory = $currentDirectory.Substring($InstallDirectory.Length).TrimStart('\')
                $null = Get-ContainedPath $InstallDirectory $relativeDirectory
                if (-not (Test-Path -LiteralPath $currentDirectory -PathType Container))
                {
                    New-Item -ItemType Directory -Path $currentDirectory -ErrorAction Stop | Out-Null
                    $createdDirectoriesNow.Add($currentDirectory)
                    $ownedDirectories[$relativeDirectory] = $true
                }
            }
        }
        $saved = $null
        if ($currentHash)
        {
            $saved = Join-Path $transaction ([Guid]::NewGuid().ToString('N'))
            [IO.File]::Copy($target, $saved, $false)
        }

        $temporary = $target + '.install-' + [Guid]::NewGuid().ToString('N')
        try
        {
            [IO.File]::Copy($file.Source, $temporary, $false)
            if ($currentHash) { [IO.File]::Replace($temporary, $target, [System.Management.Automation.Language.NullString]::Value) }
            else { [IO.File]::Move($temporary, $target) }
            $appliedFiles.Add([pscustomobject]@{ Target = $target; Hash = $file.Hash; Saved = $saved })
        }
        finally
        {
            if (Test-Path -LiteralPath $temporary -PathType Leaf) { Remove-Item -LiteralPath $temporary -Force }
        }

        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $file.Hash) { throw "File verification failed: $($file.Path)" }
    }

    foreach ($entry in $registrations)
    {
        $current = Get-RegistryValueState $classes $entry.Path $entry.Name
        if ($current.Exists -ne $entry.BeforeApply.Exists -or ($current.Exists -and ($current.Value -cne $entry.BeforeApply.Value -or $current.Kind -cne $entry.BeforeApply.Kind)))
        {
            throw "A registry value changed during installation: $($entry.Path)."
        }

        Set-RegistryString $classes $entry.Path $entry.Name $entry.InstalledValue
        $appliedRegistry.Add([pscustomobject]@{ Path = $entry.Path; Name = $entry.Name; InstalledValue = $entry.InstalledValue; Before = $entry.BeforeApply })
    }

    $shortcutTemporary = Join-Path $DesktopDirectory ('.ObverseMarkdown-' + [Guid]::NewGuid().ToString('N') + '.lnk')
    try
    {
        $newShortcut = $shell.CreateShortcut($shortcutTemporary)
        $newShortcut.TargetPath = $exe
        $newShortcut.WorkingDirectory = $InstallDirectory
        $newShortcut.IconLocation = "$exe,0"
        $newShortcut.Description = 'Obverse Markdown'
        $newShortcut.Save()
        $currentShortcutHash = if (Test-Path -LiteralPath $shortcutPath -PathType Leaf) { (Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash } else { $null }
        if ($currentShortcutHash -ne $shortcutBeforeHash) { throw 'The desktop shortcut changed during installation.' }
        if ($shortcutExists)
        {
            $shortcutBackup = Join-Path $transaction 'shortcut.lnk'
            [IO.File]::Copy($shortcutPath, $shortcutBackup, $false)
            [IO.File]::Replace($shortcutTemporary, $shortcutPath, [System.Management.Automation.Language.NullString]::Value)
        }
        else
        {
            [IO.File]::Move($shortcutTemporary, $shortcutPath)
        }
        $shortcutApplied = $true
        $shortcutInstalledHash = (Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash
    }
    finally
    {
        if (Test-Path -LiteralPath $shortcutTemporary -PathType Leaf) { Remove-Item -LiteralPath $shortcutTemporary -Force }
    }

    $record = [pscustomobject]@{
        Schema = 1
        InstallDirectory = $InstallDirectory
        ClassesSubkey = $ClassesSubkey
        CreatedRoot = $createdRoot
        Directories = @($ownedDirectories.Keys)
        Files = @($ownedFiles.Values)
        Registrations = @($registrations | ForEach-Object { [pscustomobject]@{ Path = $_.Path; Name = $_.Name; InstalledValue = $_.InstalledValue; Before = $_.Before } })
        Shortcut = [pscustomobject]@{ Path = $shortcutPath; InstalledHash = $shortcutInstalledHash; Before = $shortcutBefore }
    }
    $stateTemporary = $statePath + '.install-' + [Guid]::NewGuid().ToString('N')
    try
    {
        [IO.File]::WriteAllText($stateTemporary, ($record | ConvertTo-Json -Depth 10), [Text.UTF8Encoding]::new($false))
        $currentStateHash = if (Test-Path -LiteralPath $statePath -PathType Leaf) { (Get-FileHash -LiteralPath $statePath -Algorithm SHA256).Hash } else { $null }
        if ($currentStateHash -ne $stateBeforeHash) { throw 'The installation record changed during installation.' }
        if ($state) { [IO.File]::Replace($stateTemporary, $statePath, [System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($stateTemporary, $statePath) }
    }
    finally
    {
        if (Test-Path -LiteralPath $stateTemporary -PathType Leaf) { Remove-Item -LiteralPath $stateTemporary -Force }
    }
}
catch
{
    $failure = $_
    $rollbackFailures = [System.Collections.Generic.List[string]]::new()
    if ($shortcutApplied)
    {
        try
        {
            if ((Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash -ne $shortcutInstalledHash) { throw 'The shortcut changed after installation.' }
            if ($shortcutExists) { [IO.File]::Copy((Join-Path $transaction 'shortcut.lnk'), $shortcutPath, $true) }
            else { Remove-Item -LiteralPath $shortcutPath -Force }
        }
        catch { $rollbackFailures.Add("Shortcut: $($_.Exception.Message)") }
    }

    for ($index = $appliedRegistry.Count - 1; $index -ge 0; $index--)
    {
        try
        {
            if (-not (Restore-RegistryValue $classes $appliedRegistry[$index])) { $rollbackFailures.Add("Registry: $($appliedRegistry[$index].Path)") }
        }
        catch { $rollbackFailures.Add("Registry: $($_.Exception.Message)") }
    }

    try { Remove-EmptyApplicationKeys $classes }
    catch { $rollbackFailures.Add("Registry cleanup: $($_.Exception.Message)") }

    for ($index = $appliedFiles.Count - 1; $index -ge 0; $index--)
    {
        $file = $appliedFiles[$index]
        try
        {
            if ((Get-FileHash -LiteralPath $file.Target -Algorithm SHA256).Hash -ne $file.Hash) { throw 'The file changed after installation.' }
            if ($file.Saved) { [IO.File]::Copy($file.Saved, $file.Target, $true) }
            else { Remove-Item -LiteralPath $file.Target -Force }
        }
        catch { $rollbackFailures.Add("File $($file.Target): $($_.Exception.Message)") }
    }

    for ($index = $createdDirectoriesNow.Count - 1; $index -ge 0; $index--)
    {
        try
        {
            $directory = $createdDirectoriesNow[$index]
            if ((Test-Path -LiteralPath $directory -PathType Container) -and @(Get-ChildItem -LiteralPath $directory -Force).Count -eq 0)
            {
                Remove-Item -LiteralPath $directory
            }
        }
        catch { $rollbackFailures.Add("Directory: $($_.Exception.Message)") }
    }

    if ($createdRootNow -and (Test-Path -LiteralPath $InstallDirectory -PathType Container) -and @(Get-ChildItem -LiteralPath $InstallDirectory -Force).Count -eq 0)
    {
        try { Remove-Item -LiteralPath $InstallDirectory }
        catch { $rollbackFailures.Add("Installation folder: $($_.Exception.Message)") }
    }

    if ($rollbackFailures.Count)
    {
        $cleanup = $false
        throw "Installation failed: $($failure.Exception.Message) Rollback failed: $($rollbackFailures -join '; '). Backups are in $transaction."
    }

    throw $failure
}
finally
{
    $classes.Dispose()
    if ($transactionCreated -and $cleanup) { Remove-Item -LiteralPath $transaction -Recurse -Force }
}

if ($ClassesSubkey -ieq 'Software\Classes')
{
    try { Notify-FileAssociationsChanged }
    catch { Write-Warning "Could not notify Windows about the application registration: $($_.Exception.Message)" }
}

Write-Host "Installed Obverse Markdown to $InstallDirectory"
