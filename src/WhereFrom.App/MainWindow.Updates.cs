using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using WhereFrom.Core;
using static WhereFrom.App.UiLanguage;

namespace WhereFrom.App;

public partial class MainWindow
{
    private static readonly HttpClient updateHttp = ReleaseUpdates.CreateHttpClient();
    private static readonly ReleaseUpdates releaseUpdates = new(updateHttp);
    private static Version CurrentVersion => typeof(MainWindow).Assembly.GetName().Version!;
    private WindowsUpdate? pendingUpdate;
    private bool updateInProgress;

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (updateInProgress)
            return;
        SetUpdateBusy(true);
        pendingUpdate = null;
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = T("UpdateChecking");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        EventHandler cancel = (_, _) => timeout.Cancel();
        Closed += cancel;
        try
        {
            pendingUpdate = await releaseUpdates.CheckAsync(CurrentVersion, timeout.Token);
            if (pendingUpdate is null)
            {
                UpdateStatusText.Text = T("UpdateCurrent", CurrentVersion.ToString(3));
                return;
            }
            var eligible = pendingUpdate.HasInstaller && IsCurrentInstallerManaged();
            UpdateStatusText.Text = T(eligible ? "UpdateAvailable" : "UpdateBrowserOnly", pendingUpdate.Version);
            InstallUpdateButton.Visibility = eligible ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception error) when (IsUpdateError(error))
        {
            UpdateStatusText.Text = T("UpdateCheckFailed");
        }
        finally
        {
            Closed -= cancel;
            SetUpdateBusy(false);
        }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (updateInProgress || pendingUpdate is not { HasInstaller: true } available)
            return;
        if (!IsCurrentInstallerManaged())
        {
            UpdateStatusText.Text = T("UpdateBrowserOnly", available.Version);
            InstallUpdateButton.Visibility = Visibility.Collapsed;
            return;
        }

        SetUpdateBusy(true);
        UpdateStatusText.Text = T("UpdateDownloading");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        EventHandler cancel = (_, _) => timeout.Cancel();
        Closed += cancel;
        string? updateFile = null;
        try
        {
            var temporary = Directory.CreateTempSubdirectory("wherefrom-update-");
            updateFile = Path.Combine(temporary.FullName, $"WhereFrom-{available.Version}-win-x64-Setup.exe");
            byte[] expectedDigest;
            await using (var stream = new FileStream(updateFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                expectedDigest = await releaseUpdates.PrepareInstallerAsync(CurrentVersion, available.Version, stream, timeout.Token);
            }
            if (!IsVisible || timeout.IsCancellationRequested)
                return;

            // Keep the Internet zone mark that a browser would apply. Do not bypass Windows prompts.
            await File.WriteAllTextAsync(updateFile + ":Zone.Identifier",
                "[ZoneTransfer]\r\nZoneId=3\r\n", timeout.Token);
            using var keepVerifiedBytes = new FileStream(updateFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            var lockedDigest = await SHA256.HashDataAsync(keepVerifiedBytes, timeout.Token);
            if (!CryptographicOperations.FixedTimeEquals(lockedDigest, expectedDigest))
                throw new InvalidDataException("The staged installer no longer matches the verified download.");
            if (!IsVisible || !IsCurrentInstallerManaged())
                return;
            if (MessageBox.Show(this, T("UpdateConfirm", available.Version), T("UpdateTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                UpdateStatusText.Text = T("UpdateCancelled");
                return;
            }

            timeout.Token.ThrowIfCancellationRequested();
            if (!IsCurrentInstallerManaged())
                throw new InvalidOperationException("The matching WhereFrom installation is no longer present.");
            using var installer = Process.Start(new ProcessStartInfo(updateFile)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(updateFile)!
            }) ?? throw new InvalidOperationException("The update installer did not start.");
            UpdateStatusText.Text = T("UpdateInstallerOpened");
            await keepVerifiedBytes.DisposeAsync();
            // Do not stall the GUI or force it closed while setup runs.
            await installer.WaitForExitAsync();
            if (IsVisible)
                UpdateStatusText.Text = T("UpdateInstallerFinished");
        }
        catch (Exception error) when (IsUpdateError(error))
        {
            if (IsVisible)
                UpdateStatusText.Text = T("UpdateInstallFailed");
        }
        finally
        {
            Closed -= cancel;
            if (updateFile is not null)
            {
                try
                {
                    File.Delete(updateFile);
                    Directory.Delete(Path.GetDirectoryName(updateFile)!);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            SetUpdateBusy(false);
        }
    }

    private void OpenReleases_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(ReleaseUpdates.ReleasesPage) { UseShellExecute = true });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            UpdateStatusText.Text = T("UpdateOpenFailed");
        }
    }

    private void SetUpdateBusy(bool busy)
    {
        updateInProgress = busy;
        CheckForUpdatesButton.IsEnabled = InstallUpdateButton.IsEnabled = !busy;
    }

    private static bool IsCurrentInstallerManaged()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return false;
        try
        {
            var guiDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            var appDir = Directory.GetParent(guiDir)?.FullName;
            if (appDir is null || !Path.GetFileName(guiDir).Equals("GUI", StringComparison.OrdinalIgnoreCase))
                return false;
            var process = Environment.ProcessPath;
            if (!StringComparer.OrdinalIgnoreCase.Equals(process, Path.Combine(appDir, "WhereFrom Desktop.exe")) &&
                !StringComparer.OrdinalIgnoreCase.Equals(process, Path.Combine(guiDir, "WhereFrom.App.exe")))
                return false;

            var registryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WhereFrom_is1";
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var installed = hive.OpenSubKey(registryPath);
            if (installed?.GetValue("InstallLocation") is not string location ||
                !StringComparer.OrdinalIgnoreCase.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(location)), appDir))
                return false;
            var uninstaller = (installed.GetValue("UninstallString") as string)?.Trim('"');
            if (string.IsNullOrEmpty(uninstaller) ||
                !StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(uninstaller), appDir) ||
                !Path.GetFileName(uninstaller).StartsWith("unins", StringComparison.OrdinalIgnoreCase) ||
                !uninstaller.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(uninstaller))
                return false;

            // A junction or symbolic link is not proof that this running copy is the registered installation.
            for (DirectoryInfo? directory = new(guiDir); directory is not null; directory = directory.Parent)
            {
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    return false;
            }
            return (File.GetAttributes(process!) & FileAttributes.ReparsePoint) == 0 &&
                (File.GetAttributes(uninstaller) & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            System.Security.SecurityException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsUpdateError(Exception error) => error is IOException or UnauthorizedAccessException or
        HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or
        InvalidOperationException or ArgumentException or Win32Exception or System.Collections.Generic.KeyNotFoundException
        or NotSupportedException;
}
