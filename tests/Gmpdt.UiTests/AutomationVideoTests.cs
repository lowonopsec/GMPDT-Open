// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationVideoTests
{
    [AvaloniaFact]
    public async Task ExportVideoJobsEncodeRealMp4AndWebMAndRefuseUnapprovedOverwrite()
    {
        Assert.SkipWhen(AnimationVideoExporter.FindTool("ffmpeg") == null, "Optional FFmpeg is unavailable.");
        var temp = Directory.CreateTempSubdirectory("gmpdt-mcp-video-");
        var window = new MainWindow();
        window.Show();
        try
        {
            JsonElement Call(object args) => JsonSerializer.SerializeToElement(
                window.ExecuteAutomation("animation", JsonSerializer.SerializeToElement(args)));
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 32, height = 24 }));
            Call(new { action = "capture", delayMs = 90 });
            Call(new { action = "capture", delayMs = 110 });
            string existing = Path.Combine(temp.FullName, "existing.mp4");
            File.WriteAllText(existing, "must remain unchanged");
            Assert.Throws<IOException>(() => Call(new { action = "export_video", path = existing }));
            Assert.Equal("must remain unchanged", File.ReadAllText(existing));
            Assert.Throws<ArgumentException>(() => Call(new { action = "export_video", path = existing, executable = "/tmp/ffmpeg" }));
            Assert.Throws<ArgumentException>(() => Call(new { action = "export_video", path = existing, format = "webm" }));
            foreach (string format in new[] { "mp4", "webm" })
            {
                string path = Path.Combine(temp.FullName, "output." + format);
                var response = Call(new { action = "export_video", path });
                var jobId = response.GetProperty("jobId").GetString();
                string state = null;
                for (int i = 0; i < 300; i++)
                {
                    response = Call(new { action = "video_status", jobId });
                    state = response.GetProperty("status").GetString();
                    if (state is "failed" or "completed" or "canceled") break;
                    await Task.Delay(40, TestContext.Current.CancellationToken);
                }
                Assert.True(state == "completed", response.ToString());
                var data = File.ReadAllBytes(path);
                Assert.True(data.Length > 16);
                if (format == "mp4") Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(data, 4, 4));
                else Assert.Equal(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }, data[..4]);
            }
            Assert.Equal(2, Call(new { action = "status" }).GetProperty("count").GetInt32());
        }
        finally
        {
            window.AnimationFrames.MarkSaved();
            window.CloseAnimationTimeline();
            window.Close();
            temp.Delete(true);
        }
    }
}
