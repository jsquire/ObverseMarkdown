<#
.SYNOPSIS
Generates the Obverse Markdown application icon.

.DESCRIPTION
Draws a split document inside a circle with an M and down arrow in front, then writes a multi-size .ico
with PNG-compressed images and a 256 pixel PNG for documentation.
The artwork is original geometry, so it carries no third-party license.

.EXAMPLE
.\eng\support\New-AppIcon.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputFolder = (Join-Path $PSScriptRoot '..\..\src\App\assets')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 256

$start = [System.Drawing.ColorTranslator]::FromHtml('#315b80')
$end = [System.Drawing.ColorTranslator]::FromHtml('#172b40')

function New-IconImage([int] $size)
{
    $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.Clear([System.Drawing.Color]::Transparent)

    $inset = [Math]::Max(0.5, $size * 0.03)
    $coin = [System.Drawing.RectangleF]::new($inset, $inset, $size - 2 * $inset, $size - 2 * $inset)
    $fill = [System.Drawing.Drawing2D.LinearGradientBrush]::new($coin, $start, $end, 45.0)
    $graphics.FillEllipse($fill, $coin)

    $scale = $size / 256.0
    $page = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $page.AddPolygon([System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(51 * $scale, 40 * $scale),
        [System.Drawing.PointF]::new(176 * $scale, 40 * $scale),
        [System.Drawing.PointF]::new(205 * $scale, 69 * $scale),
        [System.Drawing.PointF]::new(205 * $scale, 216 * $scale),
        [System.Drawing.PointF]::new(51 * $scale, 216 * $scale)))

    $paper = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#ffffff'))
    $previewPaper = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#e8f1fa'))
    $graphics.FillPath($paper, $page)
    $graphics.SetClip($page)
    $graphics.FillRectangle($previewPaper, [single](128 * $scale), [single](40 * $scale), [single](77 * $scale), [single](176 * $scale))
    $graphics.ResetClip()

    $lineWidth = [single][Math]::Max(0.9, $size * 0.026)
    $divider = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#9aaabb'), [single][Math]::Max(0.65, $size * 0.012))
    $sourceInk = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#0969da'), $lineWidth)
    $previewInk = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#263c54'), $lineWidth)
    $headingInk = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#263c54'), [single][Math]::Max(1.1, $size * 0.04))

    foreach ($pen in @($sourceInk, $previewInk, $headingInk))
    {
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    }

    $graphics.DrawLine($divider, [single](128 * $scale), [single](49 * $scale), [single](128 * $scale), [single](207 * $scale))

    if ($size -le 24)
    {
        # A pixel-aligned hash avoids turning into a solid block at taskbar sizes.
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::None
        $tinyInk = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#0969da'), 1)
        $left = [int][Math]::Ceiling($size * 0.25)
        $right = [int][Math]::Floor($size * 0.44)
        $top = [int][Math]::Floor($size * 0.30)
        $bottom = [int][Math]::Floor($size * 0.53)
        $graphics.DrawLine($tinyInk, $left, $top, $left, $bottom)
        $graphics.DrawLine($tinyInk, ($right - 1), $top, ($right - 1), $bottom)
        $graphics.DrawLine($tinyInk, $left, ($top + 1), $right, ($top + 1))
        $graphics.DrawLine($tinyInk, $left, ($bottom - 1), $right, ($bottom - 1))
        $tinyInk.Dispose()
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    }
    else
    {
        $graphics.DrawLine($sourceInk, [single](73 * $scale), [single](80 * $scale), [single](68 * $scale), [single](119 * $scale))
        $graphics.DrawLine($sourceInk, [single](91 * $scale), [single](80 * $scale), [single](86 * $scale), [single](119 * $scale))
        $graphics.DrawLine($sourceInk, [single](63 * $scale), [single](92 * $scale), [single](99 * $scale), [single](92 * $scale))
        $graphics.DrawLine($sourceInk, [single](61 * $scale), [single](107 * $scale), [single](97 * $scale), [single](107 * $scale))
        $graphics.DrawLine($sourceInk, [single](105 * $scale), [single](99 * $scale), [single](115 * $scale), [single](99 * $scale))
    }

    $graphics.DrawLine($sourceInk, [single](64 * $scale), [single](145 * $scale), [single](107 * $scale), [single](145 * $scale))
    $graphics.DrawLine($sourceInk, [single](64 * $scale), [single](167 * $scale), [single](99 * $scale), [single](167 * $scale))

    $graphics.DrawLine($headingInk, [single](141 * $scale), [single](91 * $scale), [single](188 * $scale), [single](91 * $scale))
    $graphics.DrawLine($previewInk, [single](141 * $scale), [single](124 * $scale), [single](188 * $scale), [single](124 * $scale))
    $graphics.DrawLine($previewInk, [single](141 * $scale), [single](145 * $scale), [single](188 * $scale), [single](145 * $scale))
    $graphics.DrawLine($previewInk, [single](141 * $scale), [single](166 * $scale), [single](177 * $scale), [single](166 * $scale))

    $mark = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::Black)
    $letter = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $letter.AddPolygon([System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(46 * $scale, 102 * $scale),
        [System.Drawing.PointF]::new(46 * $scale, 46 * $scale),
        [System.Drawing.PointF]::new(59 * $scale, 46 * $scale),
        [System.Drawing.PointF]::new(78 * $scale, 69 * $scale),
        [System.Drawing.PointF]::new(97 * $scale, 46 * $scale),
        [System.Drawing.PointF]::new(110 * $scale, 46 * $scale),
        [System.Drawing.PointF]::new(110 * $scale, 102 * $scale),
        [System.Drawing.PointF]::new(96 * $scale, 102 * $scale),
        [System.Drawing.PointF]::new(96 * $scale, 68 * $scale),
        [System.Drawing.PointF]::new(78 * $scale, 90 * $scale),
        [System.Drawing.PointF]::new(60 * $scale, 68 * $scale),
        [System.Drawing.PointF]::new(60 * $scale, 102 * $scale)))
    $arrow = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $arrow.AddPolygon([System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(177 * $scale, 158 * $scale),
        [System.Drawing.PointF]::new(193 * $scale, 158 * $scale),
        [System.Drawing.PointF]::new(193 * $scale, 196 * $scale),
        [System.Drawing.PointF]::new(208 * $scale, 196 * $scale),
        [System.Drawing.PointF]::new(185 * $scale, 227 * $scale),
        [System.Drawing.PointF]::new(162 * $scale, 196 * $scale),
        [System.Drawing.PointF]::new(177 * $scale, 196 * $scale)))

    if ($size -le 20)
    {
        # Pixel-aligned marks retain their shapes in the smallest icon frames.
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::None
        $circle = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $circle.AddEllipse($coin)
        $graphics.SetClip($circle)
        $letterRows = if ($size -eq 16) { @('101', '111') } else { @('101', '111', '101') }
        # Match the tiny M's height while keeping the arrow inside the circle.
        $arrowRows = if ($size -eq 16) { @('111', '010') } else { @('0100', '1111', '0110') }
        $arrowY = if ($size -eq 16) { $size - 4 } else { $size - 5 }
        $marks = @(
            @{ X = $size - 9; Y = $size - 4; Rows = $letterRows },
            @{ X = $size - 5; Y = $arrowY; Rows = $arrowRows }
        )

        foreach ($pixelMark in $marks)
        {
            for ($y = 0; $y -lt $pixelMark.Rows.Count; $y++)
            {
                for ($x = 0; $x -lt $pixelMark.Rows[$y].Length; $x++)
                {
                    if ($pixelMark.Rows[$y][$x] -eq '1')
                    {
                        $graphics.FillRectangle($mark, ($pixelMark.X + $x), ($pixelMark.Y + $y), 1, 1)
                    }
                }
            }
        }

        $graphics.ResetClip()
        $circle.Dispose()
    }
    else
    {
        $letterTransform = [System.Drawing.Drawing2D.Matrix]::new(0.52, 0, 0, 0.52, [single](116.08 * $scale), [single](156.58 * $scale))
        # Keep the marks aligned at the top and preserve their gap.
        $arrowScale = 0.52 * 56 / 63
        $arrowTransform = [System.Drawing.Drawing2D.Matrix]::new([single]$arrowScale, 0, 0, [single]$arrowScale, [single]((177.75 - 162 * $arrowScale) * $scale), [single]((180.5 - 158 * $arrowScale) * $scale))
        $letter.Transform($letterTransform)
        $arrow.Transform($arrowTransform)

        foreach ($shape in @($letter, $arrow))
        {
            $graphics.FillPath($mark, $shape)
        }

        $letterTransform.Dispose()
        $arrowTransform.Dispose()
    }

    $letter.Dispose()
    $arrow.Dispose()
    $mark.Dispose()
    $headingInk.Dispose()
    $previewInk.Dispose()
    $sourceInk.Dispose()
    $divider.Dispose()
    $previewPaper.Dispose()
    $paper.Dispose()
    $page.Dispose()
    $fill.Dispose()
    $graphics.Dispose()

    return $bitmap
}

New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null
$images = foreach ($size in $sizes)
{
    $bitmap = New-IconImage $size
    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)

    if ($size -eq 256)
    {
        $bitmap.Save((Join-Path $OutputFolder 'Obverse.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }

    $bitmap.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $stream.ToArray() }
}

# ICONDIR, then one ICONDIRENTRY per image, then the PNG data.
$output = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($output)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count

foreach ($image in $images)
{
    $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
    $writer.Write([byte]$dimension)
    $writer.Write([byte]$dimension)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$image.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $image.Bytes.Length
}

foreach ($image in $images)
{
    $writer.Write($image.Bytes)
}

$writer.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutputFolder 'Obverse.ico'), $output.ToArray())
$writer.Dispose()

Write-Host "Wrote Obverse.ico ($($sizes -join ', ')) and Obverse.png to $OutputFolder"
