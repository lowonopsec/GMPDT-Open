// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

public sealed partial class MainWindow
{
    private AutomationVideoJob automationVideoJob;
    private bool automationVideoCloseHooked;

    private sealed class AutomationVideoJob(string path, string format)
    {
        private sealed record State(string Status, string Error = null);
        private readonly CancellationTokenSource cancellation = new();
        private volatile State current = new("queued");
        internal string Id { get; } = Guid.NewGuid().ToString("N");
        internal bool Finished => current.Status is "completed" or "failed" or "canceled";
        internal void Cancel()
        {
            if (!Finished) cancellation.Cancel();
        }
        internal void Dispose() => cancellation.Dispose();
        internal object Report()
        {
            var state = current;
            return new { jobId = Id, status = state.Status, path, format, error = state.Error,
                cancelRequested = cancellation.IsCancellationRequested };
        }

        internal async Task Run(AnimationTimeline snapshot, AnimationVideoFormat codec, string audio, bool overwrite)
        {
            State result;
            try
            {
                using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, budget.Token);
                current = new("probing_encoder");
                string executable = await AnimationVideoExporter.FindEncoderAsync(codec, audio != null,
                    explicitPath: null, token: linked.Token).ConfigureAwait(false);
                if (executable == null) throw new IOException("No suitable FFmpeg encoder found on PATH.");
                current = new("encoding");
                await AnimationVideoExporter.EncodeAsync(path, snapshot, executable, audio, codec,
                    linked.Token, overwrite).ConfigureAwait(false);
                result = new("completed");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { result = new("canceled"); }
            catch (OperationCanceledException) { result = new("failed", "Video export timed out."); }
            catch (Exception error) { result = new("failed", error.Message); }
            finally { snapshot.Dispose(); }
            current = result;
        }
    }

    private object BeginAutomationVideoExport(JsonElement args)
    {
        if (automationVideoJob?.Finished == false) throw new InvalidOperationException("A video export is still running.");
        if (args.TryGetProperty("executable", out _)) throw new ArgumentException("MCP uses FFmpeg from PATH only.");
        string path = LocalPath(args);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        string format = String(args, "format", extension.TrimStart('.')).ToLowerInvariant();
        var codec = format switch
        {
            "mp4" when extension == ".mp4" => AnimationVideoFormat.Mp4,
            "webm" when extension == ".webm" => AnimationVideoFormat.WebM,
            _ => throw new ArgumentException("Use a matching .mp4 or .webm destination."),
        };
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new DirectoryNotFoundException("Choose an existing output folder.");
        bool overwrite = Boolean(args, "overwrite", false);
        if (!overwrite && File.Exists(path)) throw new IOException("Choose a new destination or authorize overwrite.");
        string audio = null;
        if (args.TryGetProperty("audioPath", out _))
        {
            audio = AutomationFilePath.Normalize(String(args, "audioPath"));
            _ = AnimationVideoExporter.AudioDemuxer(audio);
            if (!File.Exists(audio)) throw new FileNotFoundException("Audio file was not found.");
            if (string.Equals(audio, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new ArgumentException("Audio and video destinations must differ.");
        }
        if (AnimationFrames.Count == 0) throw new InvalidOperationException("Create at least one animation frame.");
        EndInteractions();
        CommitLayerOpacity();
        SyncEditedAnimationCel();
        var snapshot = AnimationVideoExporter.Capture(AnimationFrames);
        automationVideoJob?.Dispose();
        var job = new AutomationVideoJob(path, format);
        automationVideoJob = job;
        if (!automationVideoCloseHooked)
        {
            automationVideoCloseHooked = true;
            Closed += (_, _) => automationVideoJob?.Cancel();
        }
        _ = Task.Run(() => job.Run(snapshot, codec, audio, overwrite));
        return job.Report();
    }

    private object AutomationVideoControl(JsonElement args, bool cancel)
    {
        if (automationVideoJob is not { } job ||
            !string.Equals(job.Id, String(args, "jobId"), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Unknown video export job ID.");
        if (cancel) job.Cancel();
        return job.Report();
    }
}
