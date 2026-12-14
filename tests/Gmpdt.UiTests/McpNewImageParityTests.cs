using System;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class McpNewImageParityTests
{
    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal Session()
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }
        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
        }
    }

    private static JsonElement Execute(MainWindow window, string command, object args) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args)));

    [AvaloniaFact]
    public void New_Image_Accepts_Custom_Background_And_Dpi_Without_Changing_Old_Dimension_Calls()
    {
        using var session = new Session();
        JsonElement created = Execute(session.Window, "new_image", new
        {
            name = "proof", width = 64, height = 48, background = "#80402010", dpi = 240
        });

        Assert.Equal(64, created.GetProperty("width").GetInt32());
        Assert.Equal(48, created.GetProperty("height").GetInt32());
        Assert.Equal("#80402010", created.GetProperty("background").GetString());
        Assert.Equal(240, created.GetProperty("dpi").GetInt32());
        Assert.Equal("#80402010", Execute(session.Window, "sample_pixel", new { x = 0, y = 0 })
            .GetProperty("color").GetString());

        JsonElement legacy = Execute(session.Window, "new_image", new { width = 32, height = 24, transparent = true });
        Assert.Equal(32, legacy.GetProperty("width").GetInt32());
        Assert.Equal(24, legacy.GetProperty("height").GetInt32());
        Assert.Equal("#00000000", Execute(session.Window, "sample_pixel", new { x = 0, y = 0 })
            .GetProperty("color").GetString());
    }

    [AvaloniaFact]
    public void New_Image_Uses_Desktop_Print_Preset_Dpi_And_Landscape_Orientation()
    {
        using var session = new Session();
        JsonElement created = Execute(session.Window, "new_image", new
        {
            preset = "A4", dpi = 150, orientation = "landscape", background = "#F4E9D8", name = "print"
        });

        Assert.Equal(1754, created.GetProperty("width").GetInt32());
        Assert.Equal(1240, created.GetProperty("height").GetInt32());
        Assert.Equal("A4", created.GetProperty("preset").GetString());
        Assert.Equal("landscape", created.GetProperty("orientation").GetString());
        Assert.Equal(150, created.GetProperty("dpi").GetInt32());
        Assert.Equal("#FFF4E9D8", created.GetProperty("background").GetString());
    }

    [AvaloniaFact]
    public void New_Image_Rejects_Missing_Dimensions_And_Invalid_Dpi_Or_Preset()
    {
        using var session = new Session();
        Assert.Throws<ArgumentException>(() => Execute(session.Window, "new_image", new { width = 40 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Execute(session.Window, "new_image", new { width = 40, height = 30, dpi = 1201 }));
        Assert.Throws<ArgumentException>(() => Execute(session.Window, "new_image", new { preset = "imaginary" }));
    }
}
