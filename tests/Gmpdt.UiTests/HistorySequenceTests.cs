// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class HistorySequenceTests
{
    private sealed record State(int[] Pixels, byte[] Mask, float Opacity, int Revision);

    [Theory]
    [InlineData(1771)]
    [InlineData(4017)]
    public void MixedEditsSurviveBranchingTrimmingAndReopeningAtAnUndoCursor(int seed)
    {
        const int width = 17, height = 11;
        var random = new Random(seed);
        var directory = Directory.CreateTempSubdirectory("gmpdt-history-sequence-");
        string path = Path.Combine(directory.FullName, "journal.gmpdt");
        var document = new Document(width, height, white: false);
        try
        {
            // Track expected state independently, never deriving expected pixels from the editor.
            document.Timelapse.Recording = false;
            var states = new List<State> { new(new int[width * height], null, 1f, 0) };
            int cursor = 0, saved = 0;
            for (int step = 1; step <= 1024; step++)
            {
                State state = states[cursor];
                switch (random.Next(7))
                {
                    case 0:
                    case 1:
                        document.Undo();
                        cursor = Math.Max(cursor - 1, 0);
                        break;
                    case 2:
                        document.Redo();
                        cursor = Math.Min(cursor + 1, states.Count - 1);
                        break;
                    case 3:
                        var mask = new byte[width * height];
                        random.NextBytes(mask);
                        document.SetSelection((byte[])mask.Clone(), SelMode.Replace);
                        document.Commit("Select", pixels: false, selectionOnly: true);
                        Record(state with { Mask = mask });
                        break;
                    case 4:
                        float opacity = random.Next(101) / 100f;
                        document.Active.Opacity = opacity;
                        document.Commit("Opacity", pixels: false);
                        Record(state with { Opacity = opacity, Revision = step });
                        break;
                    default:
                        var pixels = (int[])state.Pixels.Clone();
                        pixels[random.Next(pixels.Length)] = (int)random.NextInt64(int.MinValue, int.MaxValue);
                        Px.Set(document.Active.Bmp, pixels);
                        document.Commit("Paint");
                        Record(state with { Pixels = pixels, Revision = step });
                        break;
                }
                Check();
                if (step % 128 != 0) continue;

                // Save with redo entries, walk both ways after reopening, then keep editing.
                cursor = Math.Max(0, cursor - 3);
                document.Goto(cursor);
                DocumentIo.Save(document, path);
                saved = states[cursor].Revision;
                document.Dispose();
                document = DocumentIo.Open(path);
                document.Timelapse.Recording = false;
                Check();
                int atSave = cursor;
                while (cursor > 0) { cursor--; document.Undo(); Check(); }
                while (cursor < states.Count - 1) { cursor++; document.Redo(); Check(); }
                document.Goto(cursor = atSave);
                Check();
            }

            void Record(State next)
            {
                states.RemoveRange(cursor + 1, states.Count - cursor - 1);
                states.Add(next);
                if (states.Count > 60) states.RemoveAt(0);
                cursor = states.Count - 1;
            }

            void Check()
            {
                Assert.Equal(cursor, document.HI);
                Assert.Equal(states.Count, document.Hist.Count);
                Assert.Equal(states[cursor].Opacity, document.Active.Opacity);
                Assert.Equal(states[cursor].Pixels, Px.Get(document.Active.Bmp));
                Assert.Equal(states[cursor].Mask, document.Mask);
                Assert.Equal(states[cursor].Revision != saved, document.Dirty);
            }
        }
        finally
        {
            document.Dispose();
            directory.Delete(recursive: true);
        }
    }
}
