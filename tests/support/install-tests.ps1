<#
.SYNOPSIS
Exercises installation and removal against an isolated per-user registry key and temporary folders.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $RepositoryRoot
)

$ErrorActionPreference = 'Stop'
Import-Module -Name (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1')
$id = [Guid]::NewGuid().ToString('N')
$classesSubkey = "Software\ObverseMarkdown.Tests-$id"
$temp = Join-Path ([IO.Path]::GetTempPath()) "ObverseMarkdown-tests-$id"
$classes = $null
$testKeyCreated = $false
$tempCreated = $false
$shell = New-Object -ComObject WScript.Shell
$installScript = Join-Path $RepositoryRoot 'eng\install.ps1'
$uninstallScript = Join-Path $RepositoryRoot 'eng\uninstall.ps1'

function Assert-Test([bool] $Condition, [string] $Message)
{
    if (-not $Condition) { throw $Message }
}

function New-TestSource([string] $Folder)
{
    New-Item -ItemType Directory -Path (Join-Path $Folder 'web') -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $Folder 'ObverseMarkdown.exe'), 'test executable')
    [IO.File]::WriteAllText((Join-Path $Folder 'ObverseMarkdown.pri'), 'test resources')
    [IO.File]::WriteAllText((Join-Path $Folder 'web\index.html'), 'test preview')
    [IO.File]::WriteAllText((Join-Path $Folder 'preexisting.txt'), 'keep this file')
}

function Get-TestValue([string] $Path, [string] $Name)
{
    $key = $classes.OpenSubKey($Path)
    if ($null -eq $key) { return $null }
    try { return $key.GetValue($Name) }
    finally { $key.Dispose() }
}

try
{
    if (Test-Path -LiteralPath $temp) { throw 'Test folder already exists.' }
    New-Item -ItemType Directory -Path $temp | Out-Null
    $tempCreated = $true
    $existing = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($classesSubkey)
    if ($null -ne $existing)
    {
        $existing.Dispose()
        throw 'Test registry key already exists.'
    }

    $classes = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($classesSubkey)
    $testKeyCreated = $true
    $source = Join-Path $temp 'source'
    New-TestSource $source

    $folder = Join-Path $temp 'legacy'
    $destination = Join-Path $folder 'app'
    $desktop = Join-Path $folder 'desktop'
    New-Item -ItemType Directory -Path $destination, $desktop | Out-Null
    [IO.File]::WriteAllText((Join-Path $destination 'Obverse.App.exe'), 'legacy executable')
    [IO.File]::WriteAllText((Join-Path $destination 'preexisting.txt'), 'keep this file')
    $legacy = $classes.CreateSubKey('Applications\Obverse.App.exe')
    $legacy.SetValue('FriendlyAppName', 'Previous editor')
    $legacyCommand = $legacy.CreateSubKey('shell\open\command')
    $oldExe = Join-Path $destination 'Obverse.App.exe'
    $newExe = Join-Path $destination 'ObverseMarkdown.exe'
    $oldCommand = "`"$oldExe`" `"%1`""
    $newCommand = "`"$newExe`" `"%1`""
    $legacyCommand.SetValue('', $oldCommand)
    $legacyCommand.Dispose()
    $legacy.Dispose()
    $progId = $classes.CreateSubKey('ObverseMarkdown.md')
    $progId.SetValue('', 'Markdown document')
    $progCommand = $progId.CreateSubKey('shell\open\command')
    $progCommand.SetValue('', $oldCommand)
    $progCommand.Dispose()
    $progId.Dispose()
    $openWith = $classes.CreateSubKey('.md\OpenWithProgids')
    $openWith.SetValue('ObverseMarkdown.md', '')
    $openWith.Dispose()

    $shortcutPath = Join-Path $desktop 'Obverse Markdown.lnk'
    $oldShortcut = $shell.CreateShortcut($shortcutPath)
    $oldShortcut.TargetPath = $oldExe
    $oldShortcut.WorkingDirectory = $destination
    $oldShortcut.Save()
    $oldShortcutHash = (Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash

    & $installScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    Assert-Test (Test-Path -LiteralPath $newExe -PathType Leaf) 'The renamed executable was not installed.'
    Assert-Test ((Get-TestValue 'Applications\ObverseMarkdown.exe' 'FriendlyAppName') -ceq 'Obverse Markdown') 'The application display name was not registered.'
    Assert-Test ((Get-TestValue 'Applications\ObverseMarkdown.exe\shell\open\command' '') -ceq $newCommand) 'The new Open with command was not registered.'
    Assert-Test ((Get-TestValue 'Applications\Obverse.App.exe\shell\open\command' '') -ceq $newCommand) 'The legacy Open with command was not migrated.'
    Assert-Test ((Get-TestValue 'ObverseMarkdown.md\shell\open\command' '') -ceq $newCommand) 'The opt-in ProgID command was not migrated.'
    Assert-Test (($shell.CreateShortcut($shortcutPath)).TargetPath -ieq $newExe) 'The desktop shortcut does not target the new executable.'
    [IO.File]::WriteAllText((Join-Path $source 'web\index.html'), 'updated preview')
    & $installScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    Assert-Test ([IO.File]::ReadAllText((Join-Path $destination 'web\index.html')) -ceq 'updated preview') 'An unchanged installer-managed file was not upgraded.'

    & (Join-Path $destination 'uninstall.ps1') -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    Assert-Test (-not (Test-Path -LiteralPath $newExe)) 'The installer-created executable was not removed.'
    Assert-Test (Test-Path -LiteralPath $oldExe -PathType Leaf) 'The preexisting legacy executable was removed.'
    Assert-Test (Test-Path -LiteralPath (Join-Path $destination 'preexisting.txt') -PathType Leaf) 'A preexisting file was removed.'
    Assert-Test ((Get-TestValue 'Applications\Obverse.App.exe' 'FriendlyAppName') -ceq 'Previous editor') 'The previous legacy app name was not restored.'
    Assert-Test ((Get-TestValue 'Applications\Obverse.App.exe\shell\open\command' '') -ceq $oldCommand) 'The previous legacy command was not restored.'
    Assert-Test ((Get-TestValue 'ObverseMarkdown.md\shell\open\command' '') -ceq $oldCommand) 'The previous opt-in ProgID command was not restored.'
    Assert-Test ($null -eq (Get-TestValue 'Applications\ObverseMarkdown.exe' 'FriendlyAppName')) 'The installer-owned app name was not removed.'
    Assert-Test ((Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash -eq $oldShortcutHash) 'The preexisting desktop shortcut was not restored.'

    $classes.DeleteSubKeyTree('ObverseMarkdown.md', $false)
    $openWith = $classes.OpenSubKey('.md\OpenWithProgids', $true)
    $openWith.DeleteValue('ObverseMarkdown.md', $false)
    $openWith.SetValue('Other.Application', '')
    $openWith.Dispose()

    $folder = Join-Path $temp 'fresh'
    $destination = Join-Path $folder 'app'
    $desktop = Join-Path $folder 'desktop'
    New-Item -ItemType Directory -Path $desktop -Force | Out-Null
    & $installScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    $shortcutPath = Join-Path $desktop 'Obverse Markdown.lnk'
    $freshExe = Join-Path $destination 'ObverseMarkdown.exe'
    $freshCommand = "`"$freshExe`" `"%1`""
    $progId = $classes.CreateSubKey('ObverseMarkdown.md')
    $progId.SetValue('', 'Markdown document')
    $progCommand = $progId.CreateSubKey('shell\open\command')
    $progCommand.SetValue('', $freshCommand)
    $progCommand.Dispose()
    $icon = $progId.CreateSubKey('DefaultIcon')
    $icon.SetValue('', "`"$freshExe`",0")
    $icon.Dispose()
    $progId.Dispose()
    $openWith = $classes.OpenSubKey('.md\OpenWithProgids', $true)
    $openWith.SetValue('ObverseMarkdown.md', '')
    $openWith.Dispose()
    [IO.File]::WriteAllText((Join-Path $destination 'web\index.html'), 'user-modified preview')
    [IO.File]::WriteAllText((Join-Path $destination 'user-note.md'), 'keep user content')
    & $uninstallScript -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    Assert-Test (-not (Test-Path -LiteralPath $shortcutPath)) 'The installer-created desktop shortcut was not removed.'
    Assert-Test (-not (Test-Path -LiteralPath (Join-Path $destination 'ObverseMarkdown.exe'))) 'The installer-created executable was not removed.'
    Assert-Test ([IO.File]::ReadAllText((Join-Path $destination 'web\index.html')) -ceq 'user-modified preview') 'A modified installed file was not preserved.'
    Assert-Test ([IO.File]::ReadAllText((Join-Path $destination 'user-note.md')) -ceq 'keep user content') 'An unrelated user file was not preserved.'
    Assert-Test ($null -eq (Get-TestValue 'ObverseMarkdown.md\shell\open\command' '')) 'The app-owned opt-in registration was not removed.'
    Assert-Test ($null -eq (Get-TestValue '.md\OpenWithProgids' 'ObverseMarkdown.md')) 'The app-owned Open with entry was not removed.'
    Assert-Test ($null -ne (Get-TestValue '.md\OpenWithProgids' 'Other.Application')) 'An unrelated Open with entry was removed.'

    $folder = Join-Path $temp 'preexisting-directories'
    $destination = Join-Path $folder 'app'
    $desktop = Join-Path $folder 'desktop'
    New-Item -ItemType Directory -Path (Join-Path $destination 'web'), $desktop -Force | Out-Null
    & $installScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    & $uninstallScript -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    Assert-Test (Test-Path -LiteralPath $destination -PathType Container) 'A preexisting installation folder was removed.'
    Assert-Test (Test-Path -LiteralPath (Join-Path $destination 'web') -PathType Container) 'A preexisting directory was removed.'

    $folder = Join-Path $temp 'modified-integration'
    $destination = Join-Path $folder 'app'
    $desktop = Join-Path $folder 'desktop'
    New-Item -ItemType Directory -Path $desktop -Force | Out-Null
    & $installScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    $shortcutPath = Join-Path $desktop 'Obverse Markdown.lnk'
    $modifiedShortcut = $shell.CreateShortcut($shortcutPath)
    $modifiedShortcut.Description = 'User customization'
    $modifiedShortcut.Save()
    $modifiedShortcutHash = (Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash
    $newApp = $classes.OpenSubKey('Applications\ObverseMarkdown.exe', $true)
    $newApp.SetValue('FriendlyAppName', 'User customization')
    $newApp.Dispose()
    & $uninstallScript -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    Assert-Test ((Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash -eq $modifiedShortcutHash) 'A user-modified shortcut was changed.'
    Assert-Test ((Get-TestValue 'Applications\ObverseMarkdown.exe' 'FriendlyAppName') -ceq 'User customization') 'A user-modified registry value was changed.'
    $classes.DeleteSubKeyTree('Applications\ObverseMarkdown.exe', $false)

    $folder = Join-Path $temp 'conflict'
    $destination = Join-Path $folder 'app'
    $desktop = Join-Path $folder 'desktop'
    New-Item -ItemType Directory -Path $desktop -Force | Out-Null
    $shortcutPath = Join-Path $desktop 'Obverse Markdown.lnk'
    $foreignShortcut = $shell.CreateShortcut($shortcutPath)
    $foreignShortcut.TargetPath = Join-Path $env:SystemRoot 'System32\notepad.exe'
    $foreignShortcut.Save()
    $foreignHash = (Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash
    $rejected = $false
    try
    {
        & $installScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    }
    catch
    {
        if ($_.Exception.Message -notmatch 'belongs to another application') { throw }
        $rejected = $true
    }

    Assert-Test $rejected 'An unrelated desktop shortcut was not rejected.'
    Assert-Test ((Get-FileHash -LiteralPath $shortcutPath -Algorithm SHA256).Hash -eq $foreignHash) 'An unrelated shortcut was modified.'
    Assert-Test (-not (Test-Path -LiteralPath $destination)) 'The installer wrote files after rejecting a shortcut.'
    Assert-Test ($null -eq (Get-TestValue 'Applications\ObverseMarkdown.exe' 'FriendlyAppName')) 'The installer wrote a registry value after rejecting a shortcut.'

    $folder = Join-Path $temp 'rollback'
    $destination = Join-Path $folder 'app'
    $desktop = Join-Path $folder 'desktop'
    $clone = Join-Path $folder 'installer'
    New-Item -ItemType Directory -Path $desktop, (Join-Path $destination 'preexisting-empty'), (Join-Path $clone 'support') -Force | Out-Null
    Copy-Item -LiteralPath $uninstallScript -Destination $clone
    Copy-Item -LiteralPath (Join-Path $RepositoryRoot 'eng\support\install-common.ps1') -Destination (Join-Path $clone 'support')
    $installer = [IO.File]::ReadAllText($installScript)
    $marker = '        $appliedRegistry.Add([pscustomobject]@{ Path = $entry.Path; Name = $entry.Name; InstalledValue = $entry.InstalledValue; Before = $entry.BeforeApply })'
    Assert-Test ($installer.Contains($marker)) 'Could not prepare the isolated rollback test.'
    $injected = $marker + "`n        if (`$appliedRegistry.Count -eq 1) { throw 'Simulated registry failure.' }"
    $cloneScript = Join-Path $clone 'install.ps1'
    [IO.File]::WriteAllText($cloneScript, $installer.Replace($marker, $injected))
    $failed = $false
    try
    {
        & $cloneScript -SourceDirectory $source -InstallDirectory $destination -DesktopDirectory $desktop -ClassesSubkey $classesSubkey
    }
    catch
    {
        if ($_.Exception.Message -notmatch 'Simulated registry failure') { throw }
        $failed = $true
    }
    Assert-Test $failed 'The injected installation failure was not reported.'
    Assert-Test (-not (Test-Path -LiteralPath (Join-Path $destination 'ObverseMarkdown.exe'))) 'The failed install left the executable behind.'
    Assert-Test (-not (Test-Path -LiteralPath (Join-Path $desktop 'Obverse Markdown.lnk'))) 'The failed install left a desktop shortcut.'
    Assert-Test ($null -eq (Get-TestValue 'Applications\ObverseMarkdown.exe' 'FriendlyAppName')) 'The failed install left its registry value behind.'
    Assert-Test (Test-Path -LiteralPath (Join-Path $destination 'preexisting-empty') -PathType Container) 'The failed install removed a preexisting directory.'

    'Verified fresh install, upgrades, legacy migration, uninstall, conflict protection, and rollback.'
}
finally
{
    if ($null -ne $classes) { $classes.Dispose() }
    if ($testKeyCreated)
    {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($classesSubkey, $false)
    }
    if ($tempCreated)
    {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
