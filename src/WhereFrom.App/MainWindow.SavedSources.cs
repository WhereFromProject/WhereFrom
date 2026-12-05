using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Data.Sqlite;
using WhereFrom.Core;
using WhereFrom.Platform.Windows;
using WhereFrom.Storage;
using static WhereFrom.App.UiLanguage;

namespace WhereFrom.App;

public partial class MainWindow
{
    private readonly SavedSourceStore savedSources;
    private CancellationTokenSource? savedSourceOperation;

    private void ResetSavedSources()
    {
        var previous = savedSourceOperation;
        savedSourceOperation = null;
        previous?.Cancel();
        SavedSourcesPanel.Visibility = SaveSourceButton.Visibility = SavedSourcesStatus.Visibility = Visibility.Collapsed;
        SavedSourcesCaution.Visibility = Visibility.Collapsed;
        SavedSourcesStatus.Text = "";
        SavedSourceEntries.ItemsSource = null;
    }

    private static (string? Download, string? Referrer) SavableLinks(ProvenanceResult windows) =>
        windows.Status == ProvenanceReadStatus.Read
            ? (ProvenanceUrlSanitizer.Sanitize(windows.SourceUrl), ProvenanceUrlSanitizer.Sanitize(windows.ReferrerUrl))
            : (null, null);

    private static FileStream OpenSourceFile(string path) => new(path, new FileStreamOptions
    {
        Mode = FileMode.Open,
        Access = FileAccess.Read,
        Share = FileShare.Read,
        Options = FileOptions.Asynchronous | FileOptions.SequentialScan
    });

    private async Task FindSavedSourcesAsync(Lookup selected)
    {
        if (selected.Report?.Windows is not { } windows ||
            windows.Status is ProvenanceReadStatus.FileNotFound or ProvenanceReadStatus.NotAFile
            or ProvenanceReadStatus.AccessDenied or ProvenanceReadStatus.InvalidPath)
            return;
        if (SavableLinks(windows) != (null, null))
            SavedSourcesPanel.Visibility = SaveSourceButton.Visibility = Visibility.Visible;
        SaveSourceButton.IsEnabled = true;

        using var request = new CancellationTokenSource();
        savedSourceOperation = request;
        try
        {
            var records = await Task.Run(async () =>
            {
                if (!savedSources.HasRecords)
                    return (IReadOnlyList<SavedSource>)Array.Empty<SavedSource>();
                await using var file = OpenSourceFile(windows.Path);
                return await savedSources.FindAsync(file, request.Token);
            }, request.Token);
            if (ReferenceEquals(savedSourceOperation, request))
                ShowSavedSources(records);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (IsSavedSourceError(error))
        {
            if (ReferenceEquals(savedSourceOperation, request))
                ShowSavedSourceStatus("SavedSourcesReadFailed");
        }
        finally
        {
            if (ReferenceEquals(savedSourceOperation, request))
                savedSourceOperation = null;
        }
    }

    private async void SaveSource_Click(object sender, RoutedEventArgs e)
    {
        if (openResult?.Report?.Windows is not { } windows || !SaveSourceButton.IsEnabled)
            return;
        var expected = SavableLinks(windows);
        if (expected == (null, null))
            return;

        savedSourceOperation?.Cancel();
        using var request = new CancellationTokenSource();
        savedSourceOperation = request;
        SaveSourceButton.IsEnabled = false;
        ShowSavedSourceStatus("SavingSource");
        try
        {
            var outcome = await Task.Run(async () =>
            {
                // Hold the same file open while rechecking links and computing its fingerprint.
                await using var file = OpenSourceFile(windows.Path);
                var current = SavableLinks(new WindowsZoneProvider().Inspect(windows.Path));
                if (current != expected)
                    return (Status: "SaveSourceChanged", Records: (IReadOnlyList<SavedSource>?)null);
                var result = await savedSources.SaveAsync(file, current.Download, current.Referrer, request.Token,
                    fileName: Path.GetFileName(windows.Path));
                return (Status: result.Added ? "SaveSourceDone" : "SaveSourceDuplicate",
                    Records: (IReadOnlyList<SavedSource>?)result.Records);
            }, request.Token);

            if (!ReferenceEquals(savedSourceOperation, request))
                return;
            if (outcome.Records is not null)
                ShowSavedSources(outcome.Records);
            ShowSavedSourceStatus(outcome.Status);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (IsSavedSourceError(error))
        {
            if (ReferenceEquals(savedSourceOperation, request))
                ShowSavedSourceStatus("SaveSourceFailed");
        }
        finally
        {
            if (ReferenceEquals(savedSourceOperation, request))
            {
                savedSourceOperation = null;
                SaveSourceButton.IsEnabled = true;
            }
        }
    }

    private static bool IsSavedSourceError(Exception error) => error is IOException or UnauthorizedAccessException
        or SqliteException or ArgumentException or NotSupportedException;

    private void ShowSavedSources(IReadOnlyList<SavedSource> records)
    {
        if (records.Count == 0)
            return;
        SavedSourcesPanel.Visibility = Visibility.Visible;
        SavedSourceEntries.ItemsSource = records.Select(record => new EvidenceView(
            T("SavedSourceAt", FormatTime(record.SavedAt)),
            DescribeDomains(record.DownloadUrl, record.ReferrerUrl), null, false,
            GetUrls(true, (T("SourceUrl"), record.DownloadUrl), (T("ReferrerPage"), record.ReferrerUrl)))).ToArray();
        SavedSourcesCaution.Visibility = Visibility.Visible;
        if (ResultStatus.Text == T("NoEvidence"))
            ResultStatus.Text = T("SavedSourceFound");
    }

    private void ShowSavedSourceStatus(string key)
    {
        SavedSourcesPanel.Visibility = Visibility.Visible;
        SavedSourcesStatus.Visibility = Visibility.Visible;
        SavedSourcesStatus.Text = T(key);
    }
}
