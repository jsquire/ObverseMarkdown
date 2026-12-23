using System.Text.Json.Serialization;

namespace Squire.Obverse.App;

internal sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized)
{
    [JsonIgnore]
    public bool IsValid =>
        Width > 0 && Height > 0
        && (long)X + Width <= int.MaxValue
        && (long)Y + Height <= int.MaxValue;

    public WindowPlacement FitToWorkArea(int x, int y, int width, int height)
    {
        var fittedWidth = Math.Min(Width, width);
        var fittedHeight = Math.Min(Height, height);
        var fittedX = (int)Math.Clamp((long)X, x, (long)x + width - fittedWidth);
        var fittedY = (int)Math.Clamp((long)Y, y, (long)y + height - fittedHeight);
        return this with { X = fittedX, Y = fittedY, Width = fittedWidth, Height = fittedHeight };
    }
}
