Import-Module -Name (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1')

function Get-InstallDirectory([string] $Path)
{
    $fullPath = [IO.Path]::GetFullPath($Path)
    $directory = $fullPath.TrimEnd('\')
    if ($directory -ieq [IO.Path]::GetPathRoot($fullPath).TrimEnd('\'))
    {
        throw 'A filesystem root cannot be used as the installation folder.'
    }

    return $directory
}

function Notify-FileAssociationsChanged
{
    if (-not ('ObverseMarkdownInstallShell' -as [type]))
    {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ObverseMarkdownInstallShell
{
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
'@
    }

    [ObverseMarkdownInstallShell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
}

function Get-ContainedPath([string] $Root, [string] $RelativePath)
{
    if ([string]::IsNullOrWhiteSpace($RelativePath) -or [IO.Path]::IsPathRooted($RelativePath))
    {
        throw "Invalid installed file path: $RelativePath"
    }

    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $path = [IO.Path]::GetFullPath((Join-Path $rootPath $RelativePath))

    if (-not $path.StartsWith($rootPath + '\', [StringComparison]::OrdinalIgnoreCase))
    {
        throw "Installed file path escapes its folder: $RelativePath"
    }

    if (Test-Path -LiteralPath $rootPath)
    {
        $rootItem = Get-Item -LiteralPath $rootPath -Force
        if (($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
        {
            throw 'The installation folder is a reparse point.'
        }
    }

    $current = $rootPath
    foreach ($segment in $path.Substring($rootPath.Length + 1).Split('\'))
    {
        $current = Join-Path $current $segment
        if (Test-Path -LiteralPath $current)
        {
            $item = Get-Item -LiteralPath $current -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
            {
                throw "Installed file path contains a reparse point: $RelativePath"
            }
        }
    }

    return $path
}

function Get-RegistryValueState([Microsoft.Win32.RegistryKey] $Root, [string] $Path, [string] $Name)
{
    $key = $Root.OpenSubKey($Path)

    if ($null -eq $key)
    {
        return [pscustomobject]@{ Exists = $false; Value = $null; Kind = $null }
    }

    try
    {
        if ($key.GetValueNames() -notcontains $Name)
        {
            return [pscustomobject]@{ Exists = $false; Value = $null; Kind = $null }
        }

        $kind = $key.GetValueKind($Name)
        if ($kind -notin @([Microsoft.Win32.RegistryValueKind]::String, [Microsoft.Win32.RegistryValueKind]::ExpandString))
        {
            throw "Unexpected registry value type at $Path."
        }

        return [pscustomobject]@{
            Exists = $true
            Value = [string] $key.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            Kind = $kind.ToString()
        }
    }
    finally
    {
        $key.Dispose()
    }
}

function Set-RegistryString([Microsoft.Win32.RegistryKey] $Root, [string] $Path, [string] $Name, [string] $Value)
{
    $key = $Root.CreateSubKey($Path)
    try
    {
        $key.SetValue($Name, $Value, [Microsoft.Win32.RegistryValueKind]::String)
    }
    finally
    {
        $key.Dispose()
    }
}

function Restore-RegistryValue([Microsoft.Win32.RegistryKey] $Root, $Entry)
{
    $current = Get-RegistryValueState $Root $Entry.Path $Entry.Name
    if (-not $current.Exists -or $current.Value -cne $Entry.InstalledValue)
    {
        Write-Warning "Leaving changed registry value at $($Entry.Path)."
        return $false
    }

    $key = $Root.OpenSubKey($Entry.Path, $true)
    try
    {
        if ($Entry.Before.Exists)
        {
            $kind = [Enum]::Parse([Microsoft.Win32.RegistryValueKind], [string] $Entry.Before.Kind)
            $key.SetValue($Entry.Name, [string] $Entry.Before.Value, $kind)
        }
        else
        {
            $key.DeleteValue($Entry.Name, $false)
        }
    }
    finally
    {
        $key.Dispose()
    }

    return $true
}

function Assert-RegistrationEntry($Entry, [string] $Executable)
{
    $command = "`"$Executable`" `"%1`""
    $allowed = @(
        @{ Path = 'Applications\ObverseMarkdown.exe'; Name = 'FriendlyAppName'; Value = 'Obverse Markdown' },
        @{ Path = 'Applications\ObverseMarkdown.exe\shell\open\command'; Name = ''; Value = $command },
        @{ Path = 'Applications\Obverse.App.exe'; Name = 'FriendlyAppName'; Value = 'Obverse Markdown' },
        @{ Path = 'Applications\Obverse.App.exe\shell\open\command'; Name = ''; Value = $command },
        @{ Path = 'ObverseMarkdown.md\shell\open\command'; Name = ''; Value = $command }
    )

    $match = @($allowed | Where-Object { $_.Path -ceq $Entry.Path -and $_.Name -ceq $Entry.Name -and $_.Value -ceq $Entry.InstalledValue })
    if ($match.Count -ne 1 -or $null -eq $Entry.Before -or $Entry.Before.Exists -isnot [bool] -or
        ($Entry.Before.Exists -and ($Entry.Before.Kind -notin @('String', 'ExpandString') -or $Entry.Before.Value -isnot [string])))
    {
        throw 'The installation record contains an invalid registry entry.'
    }
}

function Test-AppRunning([string] $InstallDirectory)
{
    $executables = @(
        (Join-Path $InstallDirectory 'ObverseMarkdown.exe'),
        (Join-Path $InstallDirectory 'Obverse.App.exe')
    )

    foreach ($process in @(Get-Process -Name 'ObverseMarkdown', 'Obverse.App' -ErrorAction SilentlyContinue))
    {
        if ($process.Path -and $executables -contains $process.Path)
        {
            return $true
        }
    }

    return $false
}

function Remove-EmptyApplicationKeys([Microsoft.Win32.RegistryKey] $Root)
{
    $paths = @(
        'Applications\ObverseMarkdown.exe\shell\open\command',
        'Applications\ObverseMarkdown.exe\shell\open',
        'Applications\ObverseMarkdown.exe\shell',
        'Applications\ObverseMarkdown.exe'
    )

    foreach ($path in $paths)
    {
        Remove-EmptyRegistryKey $Root $path
    }
}

function Remove-EmptyRegistryKey([Microsoft.Win32.RegistryKey] $Root, [string] $Path)
{
    $key = $Root.OpenSubKey($Path)
    if ($null -eq $key) { return }
    try { $empty = $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0 }
    finally { $key.Dispose() }
    if (-not $empty) { return }

    $split = $Path.LastIndexOf('\')
    if ($split -lt 0)
    {
        $Root.DeleteSubKey($Path, $false)
        return
    }

    $parent = $Root.OpenSubKey($Path.Substring(0, $split), $true)
    if ($null -ne $parent)
    {
        try { $parent.DeleteSubKey($Path.Substring($split + 1), $false) }
        finally { $parent.Dispose() }
    }
}

function Remove-OwnedOptInRegistration([Microsoft.Win32.RegistryKey] $Root, [string] $Executable)
{
    $commandPath = 'ObverseMarkdown.md\shell\open\command'
    $command = "`"$Executable`" `"%1`""
    $current = Get-RegistryValueState $Root $commandPath ''
    if (-not $current.Exists -or $current.Value -cne $command) { return }

    $expected = @(
        @{ Path = $commandPath; Name = ''; Value = $command },
        @{ Path = 'ObverseMarkdown.md\DefaultIcon'; Name = ''; Value = "`"$Executable`",0" },
        @{ Path = 'ObverseMarkdown.md'; Name = ''; Value = 'Markdown document' },
        @{ Path = '.md\OpenWithProgids'; Name = 'ObverseMarkdown.md'; Value = '' }
    )

    foreach ($item in $expected)
    {
        $value = Get-RegistryValueState $Root $item.Path $item.Name
        if ($value.Exists -and $value.Value -ceq $item.Value)
        {
            $key = $Root.OpenSubKey($item.Path, $true)
            try { $key.DeleteValue($item.Name, $false) }
            finally { $key.Dispose() }
        }
    }

    foreach ($path in @('ObverseMarkdown.md\shell\open\command', 'ObverseMarkdown.md\shell\open', 'ObverseMarkdown.md\shell', 'ObverseMarkdown.md\DefaultIcon', 'ObverseMarkdown.md'))
    {
        Remove-EmptyRegistryKey $Root $path
    }
}
