using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge;

/// <summary>New-version notice and the "Update" button.</summary>
public partial class App
{
    private const string AppTitle = "Husnexa Live Gauge";
    private Updater.Release? _update;
    private bool _updating;
    private UpdateWindow? _notice;
    private DateTime _noticeShown;

    /// <summary>The newer version that is waiting, or null.</summary>
    public Version? PendingUpdate => _update?.Version;
    public bool Updating => _updating;

    private async Task UpdateLoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Run(() => Updater.CleanUp(AutoStart.InstallDir), ct);
            await Task.Delay(TimeSpan.FromSeconds(20), ct);
            while (true)
            {
                if (Settings.CheckUpdates) await CheckForUpdateAsync(askedByUser: false);
                await Task.Delay(TimeSpan.FromHours(1), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckForUpdateAsync(bool askedByUser)
    {
        try
        {
            var found = await Updater.CheckAsync();
            if (found == null)
            {
                if (askedByUser) MessageBox.Show($"You have the latest version ({Updater.Current}).", AppTitle);
                return;
            }
            bool isNew = _update?.Version != found.Version;
            _update = found;
            _main?.ShowUpdate(found.Version, _updating);
            if (askedByUser) await InstallUpdateAsync();
            // show the card as soon as a version is seen; after "Later", remind once a day
            else if (_notice == null && !_updating && (isNew || DateTime.Now - _noticeShown > TimeSpan.FromHours(24))) ShowNotice(found);
        }
        catch (Exception ex)
        {
            Safe.Log("update check", ex);
            if (askedByUser) MessageBox.Show("Could not check for updates. Please check your internet connection and try again.", AppTitle);
        }
    }

    private void ShowNotice(Updater.Release release)
    {
        _noticeShown = DateTime.Now;
        _notice = new UpdateWindow(release.Version, Updater.Current, () => _ = InstallUpdateAsync(confirmed: true));
        _notice.Closed += (_, _) => _notice = null;
        _notice.Show();
    }

    public async Task InstallUpdateAsync(bool confirmed = false)
    {
        var release = _update;
        if (release == null || _updating) return;
        if (!confirmed && MessageBox.Show($"Version {release.Version} is available (you have {Updater.Current}).\n\nDownload and install it now? The app will restart.",
                AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _updating = true;
        _main?.ShowUpdate(release.Version, true);
        try
        {
            if (!AutoStart.IsElevated()) throw new InvalidOperationException("Administrator rights are needed.");
            string exe = await Task.Run(() => Updater.InstallAsync(release, AutoStart.InstallDir));
            if (Settings.StartWithWindows) await Task.Run(() => AutoStart.EnableFor(exe));
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });   // waits for this copy to close
            ExitApp();
        }
        catch (Exception ex)
        {
            Safe.Log("update", ex);
            _updating = false;
            _main?.ShowUpdate(release.Version, false);
            MessageBox.Show("The update could not be installed. Your current version is unchanged.\n\n" + ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
