using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WhereFrom.Core;
using WhereFrom.Platform.Windows;
using static WhereFrom.App.UiLanguage;

namespace WhereFrom.App;

public partial class MainWindow
{
    private BatchRow[] batchRows = [];
    private CancellationTokenSource? batchSaveOperation;

    private void SetBatchRows(BatchRow[] rows)
    {
        foreach (var row in batchRows)
            row.PropertyChanged -= BatchRowSelectionChanged;
        batchRows = rows;
        foreach (var row in batchRows)
            row.PropertyChanged += BatchRowSelectionChanged;

        BatchResults.ItemsSource = rows;
        BatchSaveStatus.Text = "";
        BatchSaveStatus.Visibility = Visibility.Collapsed;
        BatchSaveControls.Visibility = rows.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RefreshBatchSaveControls();
    }

    private void BatchCheckChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: BatchRow { CanSave: true } row } checkBox
            || checkBox.IsChecked is not bool selected || selected == row.IsChecked)
            return;

        var binding = checkBox.GetBindingExpression(CheckBox.IsCheckedProperty);
        if (ReferenceEquals(binding?.DataItem, row))
            binding!.UpdateSource();
    }

    private void BatchRowSelectionChanged(object? sender, PropertyChangedEventArgs e) => RefreshBatchSaveControls();

    private void RefreshBatchSaveControls()
    {
        var eligible = batchRows.Count(row => row.CanSave);
        var selected = batchRows.Count(row => row.IsChecked);
        var saving = batchSaveOperation is not null;
        BatchSaveSelection.Text = T("BatchSaveSelection", selected, eligible);
        BatchSelectAllButton.IsEnabled = !saving && selected < eligible;
        BatchClearSelectionButton.IsEnabled = BatchSaveButton.IsEnabled = !saving && selected > 0;
    }

    private void BatchSelectAll_Click(object sender, RoutedEventArgs e) => SetAllBatchChecks(true);

    private void BatchClearSelection_Click(object sender, RoutedEventArgs e) => SetAllBatchChecks(false);

    private void SetAllBatchChecks(bool value)
    {
        // Refresh once even for large batches.
        foreach (var row in batchRows)
        {
            row.PropertyChanged -= BatchRowSelectionChanged;
            row.IsChecked = value;
            row.PropertyChanged += BatchRowSelectionChanged;
        }
        RefreshBatchSaveControls();
    }

    private async void BatchSave_Click(object sender, RoutedEventArgs e)
    {
        if (isProcessing)
            return;

        var selected = batchRows.Where(row => row.IsChecked)
            .Select(row => row.Lookup.Report!.Windows).ToArray();
        if (selected.Length == 0)
            return;

        using var operation = new CancellationTokenSource();
        batchSaveOperation = operation;
        isProcessing = true;
        ChangeBatchButton.IsEnabled = BatchResults.IsEnabled = ViewBatchDetailsButton.IsEnabled = LanguagePicker.IsEnabled = false;
        RefreshBatchSaveControls();
        BatchSaveStatus.Visibility = Visibility.Visible;
        BatchSaveStatus.Text = T("BatchSaveProgress", 0, selected.Length);

        var added = 0;
        var duplicates = 0;
        var changed = 0;
        var failed = 0;
        try
        {
            foreach (var windows in selected)
            {
                operation.Token.ThrowIfCancellationRequested();
                try
                {
                    var outcome = await Task.Run(async () =>
                    {
                        // Keep the same file open while rereading the metadata and hashing its contents.
                        await using var file = OpenSourceFile(windows.Path);
                        var metadata = new WindowsZoneProvider().Inspect(windows.Path);
                        if (metadata.Status is not (ProvenanceReadStatus.Read or ProvenanceReadStatus.NoMetadata))
                            return BatchSaveOutcome.Failed;
                        var current = SavableLinks(metadata);
                        if (current == (null, null) || current != SavableLinks(windows))
                            return BatchSaveOutcome.Changed;
                        var saved = await savedSources.SaveAsync(file, current.Download, current.Referrer,
                            operation.Token, fileName: Path.GetFileName(windows.Path));
                        return saved.Added ? BatchSaveOutcome.Added : BatchSaveOutcome.Duplicate;
                    }, operation.Token);

                    switch (outcome)
                    {
                        case BatchSaveOutcome.Added: added++; break;
                        case BatchSaveOutcome.Duplicate: duplicates++; break;
                        case BatchSaveOutcome.Changed: changed++; break;
                        case BatchSaveOutcome.Failed: failed++; break;
                    }
                }
                catch (Exception error) when (IsSavedSourceError(error))
                {
                    failed++;
                }
                BatchSaveStatus.Text = T("BatchSaveProgress", added + duplicates + changed + failed, selected.Length);
            }
            BatchSaveStatus.Text = T("BatchSaveSummary", added, duplicates, changed, failed);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        finally
        {
            batchSaveOperation = null;
            isProcessing = false;
            ChangeBatchButton.IsEnabled = BatchResults.IsEnabled = LanguagePicker.IsEnabled = true;
            ViewBatchDetailsButton.ClearValue(IsEnabledProperty);
            RefreshBatchSaveControls();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        batchSaveOperation?.Cancel();
        base.OnClosed(e);
    }

    private static bool IsBatchCheckBoxOrigin(DependencyObject? origin)
    {
        for (var element = origin as Visual; element is not null;
             element = VisualTreeHelper.GetParent(element) as Visual)
        {
            if (element is CheckBox)
                return true;
            if (element is DataGridCell cell)
                return cell.Column?.DisplayIndex == 0;
        }
        return false;
    }

    private enum BatchSaveOutcome { Added, Duplicate, Changed, Failed }

    private sealed record BatchRow(Lookup Lookup, string FileName, string Domain, string Status, string StatusKey)
        : INotifyPropertyChanged
    {
        private bool isChecked;
        public string Path => Lookup.Path;
        public string AccessibleName => $"{FileName}, {Domain}, {Status}";
        public string SaveAccessibleName => T("BatchSaveCheckName", FileName);
        public string SaveHint => T(CanSave ? "BatchSaveCheckName" : "BatchSaveIneligible", FileName);
        public bool CanSave { get; } = Lookup.Report?.Windows is { } windows && SavableLinks(windows) != (null, null);
        public bool IsChecked
        {
            get => isChecked;
            set
            {
                var newValue = value && CanSave;
                if (isChecked == newValue)
                    return;
                isChecked = newValue;
                PropertyChanged?.Invoke(this, new(nameof(IsChecked)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
