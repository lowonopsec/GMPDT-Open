// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SelectionOutlineLifetimeTests
{
    [Fact]
    public void ClearingSelectionDiscardsItsOutlineEvenWhenTheMaskBufferIsReused()
    {
        using var doc = new Document(3, 1, false);
        doc.SelectAll();
        var buffer = doc.Mask;
        var original = doc.Outline();
        int rectanglePoints = original.PointCount;
        Assert.Same(original, doc.Outline());

        doc.Mask = null;
        Assert.Null(doc.Outline());
        Assert.Null(doc.Outline());

        // No snapshot retains this uncommitted buffer. Reuse it for two islands.
        buffer[1] = 0;
        doc.Mask = buffer;
        var islands = doc.Outline();
        Assert.NotSame(original, islands);
        Assert.Equal(2 * rectanglePoints, islands.PointCount);
        Assert.Same(islands, doc.Outline());
    }
}
