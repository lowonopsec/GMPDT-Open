// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using PaintClone.Updater;

namespace PaintClone;

public sealed partial class MainWindow
{
    private ProjectNotice projectNotice;
    private bool checkingProjectNotice;
    private string dismissedProjectNotice;
    private static string ProjectNoticeFile(string filename) =>
        StudioProfileStore.ResolveDirectory() is { } root ? Path.Combine(root, filename) : null;

    private static bool CheckProjectNoticesAtStartup => UpdateStartupPreference.Load(ProjectNoticeFile("notice-startup.txt"));

    private async Task CheckProjectNoticeAsync(bool automatic)
    {
        if (windowClosed || checkingProjectNotice) return;
        checkingProjectNotice = true;
        try
        {
            var assemblyVersion = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0, 0);
            var version = new Version(assemblyVersion.Major, assemblyVersion.Minor, Math.Max(assemblyVersion.Build, 0));
            var installed = InstalledUpdateBuild.TryRead(AppContext.BaseDirectory);
            if (automatic && installed == null) return;
            string platform = OperatingSystem.IsWindows() ? "windows" : "linux";
            projectNotice = await new ProjectNoticeFeed().CheckAsync(version, installed?.Commit, platform, updateUiLifetime.Token);
            if (windowClosed) return;
            var badge = this.FindControl<Button>("ProjectNoticeBadge");
            badge.IsVisible = CheckProjectNoticesAtStartup && projectNotice != null &&
                projectNotice.Id != (dismissedProjectNotice ?? ReadDismissedProjectNotice());
        }
        catch (Exception error) when (IsExpectedUpdateFailure(error))
        {
            if (automatic || windowClosed) return;
            throw;
        }
        finally { checkingProjectNotice = false; }
    }

    private static string ReadDismissedProjectNotice()
    {
        try
        {
            if (ProjectNoticeFile("notice-dismissed.txt") is not { } path) return "";
            using var stream = File.OpenRead(path);
            if (stream.Length is <= 0 or > 64) return "";
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (IsExpectedUpdateFailure(e)) { return ""; }
    }

    private async void OnShowProjectNotices(object sender, RoutedEventArgs e)
    {
        if (checkingProjectNotice || windowClosed) return;
        var heading = UpdateText("");
        heading.FontWeight = Avalonia.Media.FontWeight.Bold;
        var body = UpdateText("");
        var startup = new CheckBox { Content = "Check for project notices at startup", IsChecked = CheckProjectNoticesAtStartup };
        var refresh = UpdateButton("Check now");
        var dismiss = UpdateButton("Dismiss notice");
        var downloads = UpdateButton("Open GMPDT downloads");
        var close = UpdateButton("Close", cancel: true);
        var dialog = UpdateDialog("GMPDT project notices", heading, new ScrollViewer { Content = body, MaxHeight = 200 }, startup,
            UpdateText("Notices are public. GMPDT does not send your build version, files, or account details."),
            UpdateButtonRow(refresh, dismiss, close), downloads);
        downloads.HorizontalAlignment = HorizontalAlignment.Right;
        var owner = SettingsDialogOwner;

        void Render()
        {
            heading.Text = projectNotice?.Title ?? "No active project notice";
            body.Text = projectNotice?.Message ?? "Project notices can include update problems and important announcements.";
            dismiss.IsVisible = projectNotice != null && projectNotice.Id != (dismissedProjectNotice ?? ReadDismissedProjectNotice());
            downloads.IsVisible = projectNotice?.ShowDownloads == true;
        }
        async Task RefreshAsync()
        {
            refresh.IsEnabled = false;
            try
            {
                await CheckProjectNoticeAsync(automatic: false);
                if (dialog.IsVisible && !windowClosed) Render();
            }
            catch (Exception error) when (IsExpectedUpdateFailure(error))
            {
                if (dialog.IsVisible && !windowClosed)
                    body.Text = "Couldn’t check for project notices. Try again when you’re online.";
            }
            finally { refresh.IsEnabled = true; }
        }
        refresh.Click += async (_, _) => await RefreshAsync();
        close.Click += (_, _) => dialog.Close();
        startup.Click += async (_, _) =>
        {
            try
            {
                bool enabled = startup.IsChecked == true;
                UpdateStartupPreference.Save(ProjectNoticeFile("notice-startup.txt"), enabled);
                this.FindControl<Button>("ProjectNoticeBadge").IsVisible = enabled && dismiss.IsVisible;
            }
            catch (Exception error) when (IsExpectedUpdateFailure(error))
            {
                startup.IsChecked = CheckProjectNoticesAtStartup;
                await Dialogs.Info(dialog, "Project notices", "GMPDT couldn’t save the notice preference.");
            }
        };
        dismiss.Click += (_, _) =>
        {
            if (projectNotice is not { } notice) return;
            dismissedProjectNotice = notice.Id;
            this.FindControl<Button>("ProjectNoticeBadge").IsVisible = false;
            try
            {
                if (ProjectNoticeFile("notice-dismissed.txt") is { } path)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, notice.Id);
                }
            }
            catch (Exception error) when (IsExpectedUpdateFailure(error)) { }
            Render();
        };
        downloads.Click += async (_, _) => await OpenUpdatePageAsync(dialog, OfficialReleasesPage);
        Render();
        await dialog.ShowDialog(owner);
    }

    private async Task CheckProjectNoticeOnStartupAsync()
    {
        if (!CheckProjectNoticesAtStartup || Environment.GetEnvironmentVariable("GMPDT_DISABLE_UPDATE_CHECKS") == "1" ||
            Environment.GetEnvironmentVariable("GMPDT_DISABLE_NOTICES") == "1") return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), updateUiLifetime.Token);
            if (!windowClosed && CheckProjectNoticesAtStartup) await CheckProjectNoticeAsync(automatic: true);
        }
        catch (OperationCanceledException) when (updateUiLifetime.IsCancellationRequested) { }
    }
}