using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using WhereFrom.Core;
using WhereFrom.Platform.Windows;
using WhereFrom.Storage;
using static WhereFrom.App.UiLanguage;

namespace WhereFrom.App;

public partial class MainWindow : Window
{
    private readonly DownloadStore store;
    private readonly UnifiedProvenanceQuery query;
    private readonly string browserGuidePath = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "BROWSER-SETUP.txt"));
    private bool isProcessing;
    private bool isCheckingHistory;
    private Lookup[]? batch;
    private Lookup? openResult;

    public MainWindow() : this(new DownloadStore(DownloadStore.DefaultPath))
    {
    }

    internal MainWindow(DownloadStore store)
    {
        this.store = store;
        query = new(new WindowsZoneProvider(), store);
        InitializeComponent();
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(UiLanguage.Current);
        LanguagePicker.SelectedIndex = UiLanguage.Current == "zh-CN" ? 1 : 0;
        if (File.Exists(browserGuidePath))
            BrowserGuideButton.Visibility = Visibility.Visible;
        else
            BrowserGuideStatus.Text = T("GuideMissing");
        HistoryView.Configure(store, query);
        Loaded += async (_, _) => await RefreshHistoryAvailabilityAsync();
        Activated += async (_, _) => await RefreshHistoryAvailabilityAsync();
        HistoryView.FileTabRequested += (_, _) =>
        {
            FileTab.IsSelected = true;
            if (ResultScroll.Visibility == Visibility.Visible)
                ChangeFileButton.Focus();
            else if (BatchPanel.Visibility == Visibility.Visible)
                BatchResults.Focus();
            else
                SelectFileButton.Focus();
        };
        Closed += (_, _) => HistoryView.CancelSearch();
    }

    private void LanguagePicker_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || LanguagePicker.SelectedItem is not ComboBoxItem { Tag: string selected }
            || selected == UiLanguage.Current)
            return;

        if (!UiLanguage.TryChange(selected))
        {
            LanguagePicker.SelectedIndex = UiLanguage.Current == "zh-CN" ? 1 : 0;
            LanguageStatus.Text = T("LanguageSaveFailed");
            LanguageStatus.Visibility = Visibility.Visible;
            return;
        }

        // Rebuild from the selected dictionary, preserving position, the open file and the settings tab.
        var app = Application.Current;
        var replacement = new MainWindow(store)
        {
            Left = RestoreBounds.Left,
            Top = RestoreBounds.Top,
            Width = RestoreBounds.Width,
            Height = RestoreBounds.Height,
            WindowState = WindowState,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        replacement.SettingsTab.IsSelected = true;
        app.MainWindow = replacement;
        replacement.Show();
        if (batch is not null)
        {
            replacement.ShowBatch(batch);
            replacement.BatchResults.SelectedIndex = BatchResults.SelectedIndex;
        }
        if (openResult is not null)
            replacement.ShowDetail(openResult);
        Close();
    }

    public void OpenStartupFile(string path) => _ = InspectPathsAsync([path]);

    private void Navigation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Navigation || HistoryView is null)
            return;
        if (HistoryTab.IsSelected)
            HistoryView.Open();
        else
            HistoryView.CancelSearch();
    }

    private async Task RefreshHistoryAvailabilityAsync()
    {
        if (isCheckingHistory)
            return;
        isCheckingHistory = true;
        try
        {
            var hasRecords = await Task.Run(store.HasHistory);
            if (hasRecords || !HistoryTab.IsSelected)
                HistoryTab.Visibility = hasRecords ? Visibility.Visible : Visibility.Collapsed;
            OpenHistoryButton.Visibility = hasRecords ? Visibility.Visible : Visibility.Collapsed;
            HistoryAvailabilityStatus.Text = hasRecords
                ? T("HistoryPresent") : T("HistoryEmptyLocal");
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
        {
            HistoryAvailabilityStatus.Text = T("HistoryLocalError");
        }
        finally
        {
            isCheckingHistory = false;
        }
    }

    private async void RefreshHistory_Click(object sender, RoutedEventArgs e) => await RefreshHistoryAvailabilityAsync();

    private void OpenHistory_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryTab.Visibility == Visibility.Visible)
            HistoryTab.IsSelected = true;
    }

    private void BrowserGuide_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(browserGuidePath) { UseShellExecute = true });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            BrowserGuideStatus.Text = T("GuideOpenFailed");
        }
    }

    private async void SelectFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (isProcessing)
            return;
        try
        {
            var picker = new OpenFileDialog { Filter = T("FileDialogFilter"), Multiselect = true };
            if (picker.ShowDialog(this) == true)
                await InspectPathsAsync(picker.FileNames);
        }
        catch (ExternalException)
        {
            ActionStatus.Text = T("FilePickerFailed");
        }
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !isProcessing && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (isProcessing)
            return;
        FileTab.IsSelected = true;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)
            || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths)
        {
            ActionStatus.Text = T("BatchLocalFiles");
            return;
        }
        await InspectPathsAsync(paths);
    }

    private async Task InspectPathsAsync(string[] paths)
    {
        if (isProcessing || paths.Length == 0)
            return;

        isProcessing = true;
        SelectFileButton.IsEnabled = ChangeFileButton.IsEnabled = ChangeBatchButton.IsEnabled = LanguagePicker.IsEnabled = false;
        FileTab.IsSelected = true;
        ActionStatus.Text = "";
        batch = null;
        openResult = null;
        if (paths.Length == 1)
        {
            PrepareDetail(paths[0]);
            ResultStatus.Text = T("ReadingSource");
        }
        else
        {
            ShowBatchPanel();
            BatchResults.ItemsSource = null;
            BatchStatus.Text = T("BatchChecking", paths.Length);
        }

        try
        {
            // Use the same read-only query for each path; it reports individual errors.
            // There is no directory traversal and no browser extension requirement.
            var results = await Task.Run(() => paths.Select(ReadLookup).ToArray());
            if (results.Length == 1)
                ShowDetail(results[0]);
            else
                ShowBatch(results);
        }
        finally
        {
            SelectFileButton.IsEnabled = ChangeFileButton.IsEnabled = ChangeBatchButton.IsEnabled = LanguagePicker.IsEnabled = true;
            isProcessing = false;
        }
    }

    private Lookup ReadLookup(string path)
    {
        try
        {
            var (report, raw) = query.InspectWithWindowsMetadata(path);
            return new(path, report, raw);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return new(path, null, null);
        }
    }

    private void PrepareDetail(string path)
    {
        DropPanel.Visibility = BatchPanel.Visibility = Visibility.Collapsed;
        ResultScroll.Visibility = Visibility.Visible;
        BackToBatchButton.Visibility = batch is null ? Visibility.Collapsed : Visibility.Visible;
        ResultScroll.ScrollToTop();
        EvidencePanel.Visibility = Visibility.Collapsed;
        FileNameText.Text = Path.GetFileName(path) is { Length: > 0 } name ? name : T("FileCheck");
        SourceSummary.Text = TimeSummary.Text = "";
    }

    private void ShowDetail(Lookup lookup)
    {
        openResult = lookup;
        PrepareDetail(lookup.Path);
        if (lookup.Report is { } report)
            DisplayResult(report, lookup.Raw);
        else
            ResultStatus.Text = T("FileReadError");
    }

    private void ShowBatchPanel()
    {
        DropPanel.Visibility = ResultScroll.Visibility = Visibility.Collapsed;
        BatchPanel.Visibility = Visibility.Visible;
    }

    private void ShowBatch(Lookup[] results)
    {
        batch = results;
        openResult = null;
        ShowBatchPanel();
        BatchResults.ItemsSource = results.Select(DescribeBatchRow).ToArray();
        BatchStatus.Text = T("BatchChecked", results.Length);
    }

    private static BatchRow DescribeBatchRow(Lookup lookup)
    {
        var domain = "";
        var status = "ReadFailed";
        if (lookup.Report is { } report && report.Windows.Status is not (
            ProvenanceReadStatus.FileNotFound or ProvenanceReadStatus.AccessDenied
            or ProvenanceReadStatus.InvalidPath or ProvenanceReadStatus.NotAFile))
        {
            var source = ProvenanceUrlSanitizer.GetHttpDomain(report.Windows.SourceUrl)
                ?? ProvenanceUrlSanitizer.GetHttpDomain(report.BrowserSourceUrl);
            var referrer = ProvenanceUrlSanitizer.GetHttpDomain(report.Windows.ReferrerUrl)
                ?? ProvenanceUrlSanitizer.GetHttpDomain(report.LatestBrowserDownload?.ReferrerUrl);
            if (source is not null)
                (domain, status) = (source, report.HasConflict ? "BatchSourceConflict" : "SourceFound");
            else if (referrer is not null)
                (domain, status) = (referrer, "BatchReferrerOnly");
            else if (report.Windows.Zone is not null)
                status = "BatchZoneOnly";
            else if (report.PossibleBrowserDownloads.Count > 0)
                status = "BatchPossible";
            else if (report.Windows.Status != ProvenanceReadStatus.ReadFailed && report.BrowserError is null)
                status = "NoEvidence";
        }

        var fileName = Path.GetFileName(Path.TrimEndingDirectorySeparator(lookup.Path));
        return new(lookup, string.IsNullOrEmpty(fileName) ? lookup.Path : fileName,
            domain.Length == 0 ? "—" : domain, T(status), status);
    }

    private void BackToBatch_Click(object sender, RoutedEventArgs e)
    {
        if (batch is null)
            return;
        openResult = null;
        ActionStatus.Text = "";
        ShowBatchPanel();
        BatchResults.Focus();
    }

    private void ViewBatchDetails_Click(object sender, RoutedEventArgs e) => OpenSelectedBatchRow();

    private void BatchResults_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || sender is not DataGrid { Columns.Count: 3 } table)
            return;

        // Fit the three visible columns to the table, leaving room for the vertical scrollbar.
        var available = Math.Floor(e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 2);
        var minimum = table.Columns.Sum(column => column.MinWidth);
        var extra = Math.Max(0, available - minimum);
        double[] shares = [0.40, 0.30, 0.30];
        for (var i = 0; i < shares.Length; i++)
            table.Columns[i].Width = new DataGridLength(table.Columns[i].MinWidth + Math.Floor(extra * shares[i]));
    }

    private void BatchResults_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin
            && ItemsControl.ContainerFromElement(BatchResults, origin) is DataGridRow { Item: BatchRow row })
        {
            ShowDetail(row.Lookup);
            e.Handled = true;
        }
    }

    private void BatchResults_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && BatchResults.SelectedItem is BatchRow)
        {
            e.Handled = true;
            OpenSelectedBatchRow();
        }
    }

    private void OpenSelectedBatchRow()
    {
        if (BatchResults.SelectedItem is BatchRow row)
            ShowDetail(row.Lookup);
    }

    private sealed record Lookup(string Path, ProvenanceReport? Report, string? Raw);

    private sealed record BatchRow(Lookup Lookup, string FileName, string Domain, string Status, string StatusKey)
    {
        public string Path => Lookup.Path;
        public string AccessibleName => $"{FileName}, {Domain}, {Status}";
    }

    private void DisplayResult(ProvenanceReport report, string? raw)
    {
        var windows = report.Windows;
        var windowsDomain = ProvenanceUrlSanitizer.GetHttpDomain(windows.SourceUrl);
        var browserDomains = report.BrowserDownloads.Select(download =>
            ProvenanceUrlSanitizer.GetHttpDomain(download.FinalUrl ?? download.InitialUrl));
        var domains = browserDomains.Prepend(windowsDomain).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        SourceSummary.Text = domains.Length == 0 ? "" : T("SourceDomainsFormat", string.Join("  ·  ", domains));
        TimeSummary.Text = report.LatestBrowserDownload is { } latest
            ? T("DownloadTimeFormat", FormatTime(latest.CompletedAt))
            : report.PossibleBrowserDownloads.FirstOrDefault() is { } possible
                ? T("PossibleTimeFormat", FormatTime(possible.CompletedAt)) : "";
        ResultStatus.Text = windows.Status switch
        {
            ProvenanceReadStatus.FileNotFound => T("FileNotFound"),
            ProvenanceReadStatus.NotAFile => T("NotAFile"),
            ProvenanceReadStatus.InvalidPath => T("InvalidPath"),
            ProvenanceReadStatus.AccessDenied => T("AccessDenied"),
            _ when report.HasConflict => T("SourceConflict"),
            _ => report.Completeness switch
            {
                "sourceUrl" => T("SourceFound"),
                _ when report.ReferrerUrl is not null => T("ReferrerOnly"),
                _ when windows.Status == ProvenanceReadStatus.ReadFailed => T("SourceReadFailed"),
                "zoneOnly" => T("ZoneOnly"),
                "possible" => T("PossibleSource"),
                "readFailed" => T("PartialReadFailed"),
                _ => T("NoEvidence")
            }
        };

        var windowsSummary = windows.Status switch
        {
            ProvenanceReadStatus.ReadFailed or ProvenanceReadStatus.AccessDenied => T("ReadFailed"),
            ProvenanceReadStatus.Read when windows.HasProvenance => T("ReadOk"),
            ProvenanceReadStatus.FileNotFound or ProvenanceReadStatus.NotAFile
                or ProvenanceReadStatus.InvalidPath => T("FileUnavailable"),
            _ => T("NoWindowsMetadata")
        };
        if (windows.Zone is { } zone)
            windowsSummary += $" · {GetZoneName(zone.Id)} ({zone.Id})";
        if (windows.Issues.Count > 0)
            windowsSummary += " · " + T("MetadataIssues", windows.Issues.Count);
        WindowsEvidence.Content = new EvidenceView(windowsSummary,
            DescribeDomains(windows.SourceUrl, windows.ReferrerUrl), null, true,
            GetUrls(true, (T("SourceUrl"), windows.SourceUrl), (T("ReferrerPage"), windows.ReferrerUrl)));

        BrowserEvidence.ItemsSource = report.BrowserDownloads.Select(download => DescribeBrowser(download, direct: true))
            .Concat(report.PossibleBrowserDownloads.Select(download => DescribeBrowser(download, direct: false))).ToArray();
        var browserStatus = report.BrowserError is not null ? T("BrowserReadFailed")
            : report.BrowserDownloads.Count + report.PossibleBrowserDownloads.Count == 0 ? T("NoBrowserMatches") : "";
        if (report.HistoricalBrowserRecords > 0)
            browserStatus = T("HistoricalCount", report.HistoricalBrowserRecords);
        BrowserStatus.Text = browserStatus;
        BrowserStatus.Visibility = browserStatus.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (report.BrowserDownloads.Count + report.PossibleBrowserDownloads.Count + report.HistoricalBrowserRecords > 0)
            HistoryTab.Visibility = Visibility.Visible;
        BrowserEvidenceGroup.Visibility = HistoryTab.Visibility;

        RawMetadataExpander.IsExpanded = false;
        RawMetadataText.Text = raw ?? "";
        RawMetadataExpander.Visibility = raw is null ? Visibility.Collapsed : Visibility.Visible;
        FilePathExpander.IsExpanded = false;
        FilePathText.Text = Path.IsPathFullyQualified(windows.Path)
            || windows.Status == ProvenanceReadStatus.InvalidPath ? windows.Path : Path.GetFullPath(windows.Path);
        EvidencePanel.Visibility = Visibility.Visible;
    }

    private static EvidenceView DescribeBrowser(StoredDownload download, bool direct)
    {
        var match = direct ? T("DirectMatch")
            : download.MatchBasis == "sha256" ? T("PossibleContentMatch")
            : T("PossibleMetadataMatch");
        var browser = download.Browser switch { "chrome" => "Chrome", "edge" => "Edge", _ => download.Browser };
        return new($"{match} · {browser} · {FormatTime(download.CompletedAt)}",
            DescribeDomains(download.FinalUrl ?? download.InitialUrl, download.ReferrerUrl), download.Path, false,
            GetUrls(direct, (T("InitialUrl"), download.InitialUrl), (T("FinalUrl"), download.FinalUrl),
                (T("ReferrerPage"), download.ReferrerUrl)));
    }

    private static string DescribeDomains(string? source, string? referrer)
    {
        var sourceDomain = ProvenanceUrlSanitizer.GetHttpDomain(source);
        var referrerDomain = ProvenanceUrlSanitizer.GetHttpDomain(referrer);
        return string.Join("  ·  ", new[]
        {
            sourceDomain is null ? null : T("SourceDomainLabel", sourceDomain),
            referrerDomain is null ? null : T("ReferrerDomainLabel", referrerDomain)
        }.OfType<string>());
    }

    private static UrlField[] GetUrls(bool allowOpen, params (string Label, string? Value)[] fields) =>
        fields.Where(field => field.Value is not null)
            .Select(field => new UrlField(field.Label, field.Value!, allowOpen ? GetLaunchInfo(field.Value!) : null))
            .ToArray();

    private static ProcessStartInfo? GetLaunchInfo(string url)
    {
        try
        {
            return BrowserLauncher.CreateStartInfo(url);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: UrlField field })
            return;
        try
        {
            Clipboard.SetText(field.Value);
            ActionStatus.Text = T("Copied", field.Label);
        }
        catch (ExternalException)
        {
            ActionStatus.Text = T("ClipboardError");
        }
    }

    private void OpenUrl_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: UrlField { LaunchInfo: { } info } })
            return;
        try
        {
            Process.Start(info);
            ActionStatus.Text = T("RequestedOpen", ProvenanceUrlSanitizer.GetHttpDomain(info.FileName) ?? "");
        }
        catch (Win32Exception)
        {
            ActionStatus.Text = T("BrowserLaunchFailed");
        }
    }

    private static string FormatTime(DateTimeOffset time) => time.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    private static string GetZoneName(int id) => id switch
    {
        0 => T("LocalMachineZone"), 1 => T("IntranetZone"), 2 => T("TrustedZone"), 3 => "Internet", 4 => T("RestrictedZone"),
        _ => T("UnknownZone")
    };

    private sealed record EvidenceView(string Heading, string Summary, string? Path, bool IsWindows,
        IReadOnlyList<UrlField> Urls)
    {
        public bool HasPath => Path is not null;
        public bool HasDetails => HasPath || Urls.Count > 0;
        public string DetailsLabel => IsWindows ? T("FullUrls") : T("PathAndFullUrls");
    }

    private sealed record UrlField(string Label, string Value, ProcessStartInfo? LaunchInfo)
    {
        public bool CanOpen => LaunchInfo is not null;
        public string CopyLabel => T("CopyField", Label);
        public string OpenLabel => T("OpenDomain", ProvenanceUrlSanitizer.GetHttpDomain(Value) ?? "");
    }
}
