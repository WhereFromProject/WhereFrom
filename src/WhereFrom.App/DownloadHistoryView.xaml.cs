using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using WhereFrom.Platform.Windows;
using WhereFrom.Storage;
using static WhereFrom.App.UiLanguage;

namespace WhereFrom.App;

public partial class DownloadHistoryView : UserControl
{
    private readonly ObservableCollection<HistoryRow> rows = [];
    private DownloadStore? store;
    private UnifiedProvenanceQuery? query;
    private CancellationTokenSource? searchRequest;
    private DownloadHistoryCursor? next;
    private DownloadHistoryFilter currentFilter = new();
    private object? pathCheck;

    public DownloadHistoryView()
    {
        InitializeComponent();
        HistoryList.ItemsSource = rows;
    }

    internal event EventHandler? FileTabRequested;

    internal void Configure(DownloadStore downloads, UnifiedProvenanceQuery provenance)
    {
        store = downloads;
        query = provenance;
    }

    internal void Open()
    {
        if (DetailPanel.Visibility != Visibility.Visible)
        {
            _ = LoadAsync(reset: true);
            SearchBox.Focus();
        }
    }

    internal void CancelSearch()
    {
        var request = searchRequest;
        searchRequest = null;
        request?.Cancel();
    }

    private async Task LoadAsync(bool reset, bool debounce = false)
    {
        if (store is null)
            return;

        CancelSearch();
        using var request = new CancellationTokenSource();
        searchRequest = request;
        var token = request.Token;
        if (reset)
        {
            var browser = (BrowserFilter.SelectedItem as ComboBoxItem)?.Tag as string;
            DateTimeOffset? since = int.TryParse((TimeFilter.SelectedItem as ComboBoxItem)?.Tag as string, out var days)
                ? new DateTimeOffset(DateTime.Today.AddDays(1 - days)) : null;
            currentFilter = new(SearchBox.Text.Trim(), browser, since);
            rows.Clear();
            next = null;
        }
        var filter = currentFilter;
        LoadMoreButton.IsEnabled = false;
        FileTabButton.Visibility = Visibility.Collapsed;
        ListStatus.Text = T("HistoryLoading");

        try
        {
            if (debounce)
                await Task.Delay(180, token);
            var cursor = next;
            var page = await Task.Run(() => store.ReadHistory(filter, cursor, token), token);
            token.ThrowIfCancellationRequested();
            foreach (var entry in page.Entries)
                rows.Add(new(entry));
            next = page.Next;
            var isFiltered = filter.Search.Length > 0 || filter.Browser is not null || filter.Since is not null;
            ListStatus.Text = rows.Count > 0 ? T("RecordsShown", rows.Count)
                : isFiltered ? T("NoHistoryMatches")
                : T("EmptyHistory");
            FileTabButton.Visibility = rows.Count == 0 && !isFiltered
                ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
            or InvalidDataException or FormatException)
        {
            if (!token.IsCancellationRequested)
                ListStatus.Text = T("HistoryReadFailed");
        }
        finally
        {
            if (searchRequest == request)
            {
                searchRequest = null;
                LoadMoreButton.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
                LoadMoreButton.IsEnabled = true;
            }
        }
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
        await LoadAsync(reset: true, debounce: true);

    private async void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        await LoadAsync(reset: true);

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || rows.Count == 0)
            return;
        e.Handled = true;
        HistoryList.SelectedIndex = 0;
        FocusSelectedRow();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(reset: true);

    private async void LoadMore_Click(object sender, RoutedEventArgs e) => await LoadAsync(reset: false);

    private void FileTab_Click(object sender, RoutedEventArgs e) => FileTabRequested?.Invoke(this, EventArgs.Empty);

    private async void HistoryRow_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListViewItem { Content: HistoryRow row })
            await ShowDetailAsync(row);
    }

    private async void HistoryList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && HistoryList.SelectedItem is HistoryRow row)
        {
            e.Handled = true;
            await ShowDetailAsync(row);
        }
    }

    private async Task ShowDetailAsync(HistoryRow row)
    {
        if (query is null)
            return;
        HistoryList.SelectedItem = row;
        var download = row.Entry.Download;
        DetailName.Text = row.FileName;
        DetailSummary.Text = $"{row.Domain}  ·  {row.Browser}  ·  {row.Completed}";
        DetailPathStatus.Text = T("CheckingOriginalPath");
        DetailFields.IsExpanded = false;
        DetailValues.Text = string.Join(Environment.NewLine,
            $"{T("OriginalPathLabel")}: {download.Path}",
            $"{T("InitialUrl")}: {download.InitialUrl ?? T("NotRecorded")}",
            $"{T("FinalUrl")}: {download.FinalUrl ?? T("NotRecorded")}",
            $"{T("ReferrerPage")}: {download.ReferrerUrl ?? T("NotRecorded")}");
        ListPanel.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        BackButton.Focus();

        var request = new object();
        pathCheck = request;
        var status = await Task.Run(() => query.CheckOriginalDownloadPath(download));
        if (pathCheck != request)
            return;
        DetailPathStatus.Text = status switch
        {
            OriginalDownloadPathStatus.Unavailable => T("PathUnavailable"),
            OriginalDownloadPathStatus.DifferentFile => T("PathDifferent"),
            OriginalDownloadPathStatus.DirectMatch => T("PathDirectMatch"),
            OriginalDownloadPathStatus.Possible => T("PathPossible"),
            _ => T("PathUnknown")
        };
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        pathCheck = null;
        DetailPanel.Visibility = Visibility.Collapsed;
        ListPanel.Visibility = Visibility.Visible;
        FocusSelectedRow();
    }

    private void FocusSelectedRow()
    {
        if (HistoryList.SelectedItem is HistoryRow row)
        {
            HistoryList.ScrollIntoView(row);
            HistoryList.UpdateLayout();
            if (HistoryList.ItemContainerGenerator.ContainerFromItem(row) is ListViewItem item)
            {
                item.Focus();
                return;
            }
        }
        Keyboard.Focus(HistoryList);
    }

    private sealed record HistoryRow(DownloadHistoryEntry Entry)
    {
        public string FileName => Entry.FileName;
        public string Domain => Entry.SourceDomain ?? T("NotRecorded");
        public string Browser => Entry.Download.Browser switch
        {
            "chrome" => "Chrome",
            "edge" => "Edge",
            var browser => browser
        };
        public string Completed => Entry.Download.CompletedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        public string AccessibleName => $"{FileName}, {Domain}, {Browser}, {Completed}";
    }
}
