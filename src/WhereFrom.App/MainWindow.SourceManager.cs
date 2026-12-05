using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WhereFrom.Storage;
using static WhereFrom.App.UiLanguage;

namespace WhereFrom.App;

public partial class MainWindow
{
    private bool managingSources;
    private SavedSourceEntry? pendingSourceRemoval;

    private async void SavedSourceManager_VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement { IsVisible: true } && SavedSourceSearch is not null)
            await LoadManagedSourcesAsync();
        else if (SavedSourceRemoveConfirmation is not null)
            ResetSourceRemoval();
    }

    private async void SearchSavedSources_Click(object sender, RoutedEventArgs e) => await LoadManagedSourcesAsync();

    private async void SavedSourceSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        await LoadManagedSourcesAsync();
    }

    private async Task LoadManagedSourcesAsync()
    {
        if (managingSources)
            return;
        SetSourceManagerBusy(true);
        try
        {
            await RefreshManagedSourcesAsync();
        }
        catch (Exception error) when (IsSavedSourceError(error))
        {
            SavedSourceList.ItemsSource = null;
            ManagerStatus.Text = T("ManageSourcesReadError");
        }
        finally
        {
            SetSourceManagerBusy(false);
        }
    }

    private async Task RefreshManagedSourcesAsync()
    {
        var term = SavedSourceSearch.Text;
        var page = await Task.Run(() => savedSources.Search(term));
        SavedSourceList.ItemsSource = page.Entries;
        ManagerStatus.Text = page.HasMore ? T("ManageSourcesTooMany", SavedSourceStore.SearchLimit)
            : page.Entries.Count == 0 ? T("ManageSourcesEmpty") : T("ManageSourcesCount", page.Entries.Count);
    }

    private void SetSourceManagerBusy(bool enabled)
    {
        managingSources = enabled;
        ResetSourceRemoval();
        SavedSourceSearch.IsEnabled = SearchSavedSourcesButton.IsEnabled = SavedSourceList.IsEnabled = !enabled;
        RemoveSavedSourceButton.IsEnabled = !enabled && SavedSourceList.SelectedItem is SavedSourceEntry;
    }

    private void SavedSourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ResetSourceRemoval();
        var entry = SavedSourceList.SelectedItem as SavedSourceEntry;
        RemoveSavedSourceButton.IsEnabled = !managingSources && entry is not null;
        ManagedSourceDetail.Content = entry is null ? null : new EvidenceView(
            T("SavedSourceAt", FormatTime(entry.Source.SavedAt)),
            DescribeDomains(entry.Source.DownloadUrl, entry.Source.ReferrerUrl), null, false,
            GetUrls(true, (T("SourceUrl"), entry.Source.DownloadUrl), (T("ReferrerPage"), entry.Source.ReferrerUrl)));
    }

    private void RemoveSavedSource_Click(object sender, RoutedEventArgs e)
    {
        if (managingSources || SavedSourceList.SelectedItem is not SavedSourceEntry entry)
            return;
        pendingSourceRemoval = entry;
        SavedSourceRemoveConfirmation.Visibility = Visibility.Visible;
        ConfirmRemoveSavedSourceButton.Focus();
    }

    private void CancelRemoveSavedSource_Click(object sender, RoutedEventArgs e)
    {
        ResetSourceRemoval();
        RemoveSavedSourceButton.Focus();
    }

    private void ResetSourceRemoval()
    {
        pendingSourceRemoval = null;
        SavedSourceRemoveConfirmation.Visibility = Visibility.Collapsed;
    }

    private async void ConfirmRemoveSavedSource_Click(object sender, RoutedEventArgs e)
    {
        if (managingSources || pendingSourceRemoval is not { } entry)
            return;
        SetSourceManagerBusy(true);
        try
        {
            var removed = await Task.Run(() => savedSources.Delete(entry));
            await RefreshManagedSourcesAsync();
            ManagerStatus.Text = T(removed ? "ManageSourcesRemoved" : "ManageSourcesAlreadyRemoved");
        }
        catch (Exception error) when (IsSavedSourceError(error))
        {
            ManagerStatus.Text = T("ManageSourcesDeleteFailed");
        }
        finally
        {
            SetSourceManagerBusy(false);
            SavedSourceSearch.Focus();
        }
    }
}
