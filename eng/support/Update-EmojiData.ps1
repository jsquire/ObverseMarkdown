<#
.SYNOPSIS
    Regenerates the emoji shortcode table from a github/gemoji db/emoji.json file.

.DESCRIPTION
    Writes one "alias<TAB>emoji" line per gemoji alias to src/Markdown/Resources/emoji.txt.
    Entries without a Unicode emoji are GitHub custom images, which are remote, so they are skipped.
    The caller downloads emoji.json from the pinned gemoji release and verifies its SHA-256 against
    eng/support/web-assets.json before running this script. This script never downloads anything.

.PARAMETER Source
    Path to a verified gemoji db/emoji.json file.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Source
)

$ErrorActionPreference = 'Stop'

$manifest = Get-Content -Raw (Join-Path $PSScriptRoot 'web-assets.json') | ConvertFrom-Json
$expected = $manifest.data.gemoji.sha256
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $Source).Hash

if ($actual -ne $expected) {
    throw "emoji.json SHA-256 $actual does not match eng/support/web-assets.json ($expected)."
}

$entries = Get-Content -Raw -Encoding UTF8 -LiteralPath $Source | ConvertFrom-Json
$table = [System.Collections.Generic.SortedDictionary[string, string]]::new([System.StringComparer]::Ordinal)

foreach ($entry in $entries) {
    if ([string]::IsNullOrEmpty($entry.emoji)) {
        continue
    }

    foreach ($alias in $entry.aliases) {
        if ($alias -notmatch '^[a-z0-9_+\-]+$') {
            throw "Unexpected alias '$alias'."
        }

        $table[$alias] = $entry.emoji
    }
}

$builder = [System.Text.StringBuilder]::new()

foreach ($pair in $table.GetEnumerator()) {
    [void] $builder.Append($pair.Key).Append("`t").Append($pair.Value).Append("`n")
}

$target = Join-Path $PSScriptRoot '..\..\src\Markdown\resources\emoji.txt'
[System.IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
[System.IO.File]::WriteAllText($target, $builder.ToString(), [System.Text.UTF8Encoding]::new($false))
Write-Host "Wrote $($table.Count) aliases to $target"
