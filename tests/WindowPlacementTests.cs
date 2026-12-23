using System.Text.Json;

using NUnit.Framework;

using Squire.Obverse.App;

namespace Squire.Obverse.Tests;

/// <summary>
///   The suite of tests for the <see cref="WindowPlacement"/> class.
/// </summary>
///
[TestFixture]
public class WindowPlacementTests
{
    /// <summary>
    ///   Verifies serialization of window placement.
    /// </summary>
    ///
    [Test]
    public void PlacementRoundTripsThroughJson()
    {
        var placement = new WindowPlacement(-1000, 100, 800, 600, true);

        var restored = JsonSerializer.Deserialize<WindowPlacement>(JsonSerializer.Serialize(placement));

        Assert.That(restored, Is.EqualTo(placement), "The saved bounds and maximized state should survive serialization.");
    }

    /// <summary>
    ///   Verifies functionality of the FitToWorkArea method.
    /// </summary>
    ///
    [Test]
    public void FitKeepsPlacementThatFits()
    {
        var placement = new WindowPlacement(-1500, 100, 800, 600, false);

        Assert.That(placement.FitToWorkArea(-1920, 0, 1920, 1040), Is.EqualTo(placement), "Bounds already within the display should not change.");
    }

    /// <summary>
    ///   Verifies functionality of the FitToWorkArea method.
    /// </summary>
    ///
    [Test]
    public void FitMovesAnOffscreenWindowToTheWorkArea()
    {
        var placement = new WindowPlacement(-1600, 100, 800, 600, true);

        Assert.That(placement.FitToWorkArea(0, 0, 1920, 1040), Is.EqualTo(new WindowPlacement(0, 100, 800, 600, true)), "Offscreen bounds should move onto the display without changing their size or maximized state.");
    }

    /// <summary>
    ///   Verifies functionality of the FitToWorkArea method.
    /// </summary>
    ///
    [Test]
    public void FitShrinksAWindowLargerThanTheWorkArea()
    {
        var placement = new WindowPlacement(100, 100, 3000, 2000, false);

        Assert.That(placement.FitToWorkArea(0, 0, 1920, 1040), Is.EqualTo(new WindowPlacement(0, 0, 1920, 1040, false)), "Oversized bounds should shrink to the work area.");
    }

    /// <summary>
    ///   Verifies functionality of the IsValid property.
    /// </summary>
    ///
    /// <param name="width">The saved window width.</param>
    /// <param name="height">The saved window height.</param>
    /// <param name="x">The saved horizontal screen coordinate.</param>
    /// <param name="y">The saved vertical screen coordinate.</param>
    ///
    [TestCase(0, 600, 0, 0)]
    [TestCase(800, -1, 0, 0)]
    [TestCase(800, 600, int.MaxValue, 0)]
    [TestCase(800, 600, 0, int.MaxValue)]
    public void InvalidDimensionsOrOverflowAreRejected(int width, int height, int x, int y)
    {
        // Invalid persisted bounds must not reach the native window APIs.
        Assert.That(new WindowPlacement(x, y, width, height, false).IsValid, Is.False, $"Bounds at ({x}, {y}) with size {width} by {height} should be rejected.");
    }
}
