// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

[Collection("Plugin catalog trust")]
public sealed class McpAnimatePluginOptInTests
{
    [AvaloniaFact]
    public void AnimateEffectRejectsUnapprovedPluginWithoutAppendingFrames()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-plugin-opt-in-" + Guid.NewGuid().ToString("N"));
        string id = "test." + Guid.NewGuid().ToString("N");
        string package = Path.Combine(root, id);
        Directory.CreateDirectory(package);
        string assembly = "fixture.dll";
        File.WriteAllText(Path.Combine(package, "plugin.json"), JsonSerializer.Serialize(new
        {
            id,
            name = "Inert, unapproved fixture",
            version = "1",
            apiVersion = PluginHost.ApiVersion,
            assembly,
            entryType = "Fixture.Plugin",
            description = "Metadata-only test fixture; never loaded or executed."
        }));
        File.WriteAllText(Path.Combine(package, assembly), "inert placeholder, not a DLL");

        MainWindow window = null;
        try
        {
            // The test fixture has no consent record and its DLL is inert placeholder data.
            PluginHost.Start(root, preferences: true, noPlugins: false, sessionEnabled: null);
            var discovered = Assert.Single(PluginHost.Packages);
            Assert.False(discovered.Enabled);
            Assert.Empty(discovered.Effects);

            window = new MainWindow();
            window.Show();
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 8, height = 8 }));
            window.ExecuteAutomation("animation", JsonSerializer.SerializeToElement(new { action = "capture" }));
            int before = window.AnimationFrames.Count;
            string effectKey = id + "/effect";

            Assert.Throws<ArgumentException>(() => window.ExecuteAutomation("animation",
                JsonSerializer.SerializeToElement(new { action = "animate_effect", effect = effectKey, plugin = true,
                    start = 0, end = 100, frameCount = 2 })));
            Assert.Throws<InvalidDataException>(() => window.ExecuteAutomation("animation",
                JsonSerializer.SerializeToElement(new { action = "animate_effect", effect = effectKey,
                    start = 0, end = 100, frameCount = 2 })));
            Assert.Throws<ArgumentException>(() => window.ExecuteAutomation("animation",
                JsonSerializer.SerializeToElement(new { action = "animate_effect", effect = "Invert Colors", plugin = true,
                    start = 0, end = 100, frameCount = 2 })));

            Assert.Equal(before, window.AnimationFrames.Count);
        }
        finally
        {
            // Do not leave a test catalog active for later tests or inspect the user's plugin folder.
            window?.AnimationFrames.MarkSaved();
            window?.CloseAnimationTimeline();
            window?.Close();
            PluginHost.Load(Path.Combine(root, "disabled"), noPlugins: true, sessionEnabled: null);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ApprovedHarmlessPluginRequiresOptInAndRendersActualFrames()
    {
        using var folder = new FixtureFolder();
        var packagePath = Path.Combine(folder.Path, "example.starter");
        Directory.CreateDirectory(packagePath);
        foreach (string file in new[] { "plugin.json", "PaintClone.Example.dll" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, "PluginFixtures", file), Path.Combine(packagePath, file));
        PluginHost.Start(folder.Path, preferences: true, noPlugins: false, sessionEnabled: null);
        var package = Assert.Single(PluginHost.Packages);
        package.ReviewDigest = PluginHost.Review(package);
        PluginHost.SaveEnabled(new[] { "example.starter" }, new[] { "example.starter" });
        PluginHost.Refresh();
        var loaded = Assert.Single(PluginHost.Packages);
        Assert.True(loaded.Enabled, loaded.Status);
        var window = new MainWindow();
        window.Show();
        try
        {
            object Call(object args) => window.ExecuteAutomation("animation", JsonSerializer.SerializeToElement(args));
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 8, height = 8 }));
            const string key = "example.starter/tint";
            Assert.Throws<InvalidOperationException>(() => Call(new { action = "animate_effect", effect = key,
                start = 0, end = 100, frameCount = 2 }));
            Assert.Equal(0, window.AnimationFrames.Count);
            Call(new { action = "animate_effect", effect = key, plugin = true, start = 0, end = 100, frameCount = 2 });
            Assert.Equal(2, window.AnimationFrames.Count);
            Assert.NotEqual(window.AnimationFrames[0].Image.GetPixel(1, 1).ToArgb(),
                window.AnimationFrames[1].Image.GetPixel(1, 1).ToArgb());
        }
        finally
        {
            window.AnimationFrames.MarkSaved();
            window.CloseAnimationTimeline();
            window.Close();
        }
    }

    private sealed class FixtureFolder : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-mcp-approved-plugin-");
        internal string Path => directory.FullName;
        public void Dispose()
        {
            PluginHost.Load(System.IO.Path.Combine(Path, "disabled"), noPlugins: true, sessionEnabled: null);
            directory.Delete(recursive: true);
        }
    }

}
