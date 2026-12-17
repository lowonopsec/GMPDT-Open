// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using System.Drawing.Imaging;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class TimelapseCancellationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stops_after_encoding_the_current_frame(bool appendSummary)
    {
        using var png = new MemoryStream();
        using (var bitmap = Px.Make(16, 16))
            bitmap.Save(png, ImageFormat.Png);
        byte[] frame = png.ToArray();
        byte[][] frames = appendSummary ? [frame] : [frame, frame];
        EditTimelapse.ProjectCard card = appendSummary ? new("Test", 16, 16, 1, 1, TimeSpan.Zero) : null;
        using var cancellation = new CancellationTokenSource();
        using var decoded = EditTimelapse.DecodeGifFrames(frames, new Size(16, 16), 10, card, cancellation.Token)
            .GetEnumerator();

        Assert.True(decoded.MoveNext());
        cancellation.Cancel();

        var exception = Assert.Throws<OperationCanceledException>(() => { decoded.MoveNext(); });
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }
}
