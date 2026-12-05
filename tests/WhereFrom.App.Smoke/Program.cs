using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhereFrom.App;
using WhereFrom.Core;
using WhereFrom.Storage;

internal static class DropSmoke
{
    private static readonly string[] labels = ["Source URL found", "Referring page only", "Windows zone only", "No source clues found", "Read failed"];

    [STAThread]
    private static int Main()
    {
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WhereFrom");
        if (File.Exists(Path.Combine(profile, "wherefrom.db")) || File.Exists(Path.Combine(profile, "ui-language.txt"))
            || File.Exists(Path.Combine(profile, SavedSourceStore.FileName)))
        {
            Console.Error.WriteLine("Run this smoke test in a clean Windows Sandbox or profile with no browser data or language preference.");
            return 1;
        }

        // The packaged application's WPF resource paths normally resolve against its entry
        // assembly. Here the test harness is the entry assembly, so point WPF at the app.
        typeof(Application).GetField("_resourceAssembly", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, typeof(App).Assembly);
        var app = new App();
        app.InitializeComponent();
        int exitCode = 1;
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await VerifyAsync((MainWindow)app.MainWindow);
                await VerifyMotionAsync((MainWindow)app.MainWindow);
                await VerifySavedSourcesAsync((MainWindow)app.MainWindow);
                await VerifyBatchSaveAndManagementAsync((MainWindow)app.MainWindow);
                await VerifyOfflineUpdatesAsync((MainWindow)app.MainWindow);
                await VerifySelectorsAndHistoryAsync(app);
                exitCode = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(exitCode); }
        }));
        return app.Run();
    }

    private static void Drop(MainWindow window, string[] paths)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths);
        var ctor = typeof(DragEventArgs).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null,
            [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)], null)
            ?? throw new InvalidOperationException("Could not construct WPF drag args.");
        var drag = (DragEventArgs)ctor.Invoke([data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy, window, new Point(15, 15)]);
        drag.RoutedEvent = DragDrop.PreviewDropEvent;
        window.RaiseEvent(drag);
        if (!drag.Handled) throw new InvalidOperationException("Window did not handle routed drop.");
    }

    private static async Task UntilAsync(Func<bool> condition, string description)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new InvalidOperationException(description);
    }

    private static string Field(object row, string name) => (string)row.GetType().GetProperty(name)!.GetValue(row)!;

    private static async Task VerifyAsync(MainWindow window)
    {
        Capture(window, "01-check-file");
        var fixture = Directory.CreateTempSubdirectory("wf-drop-smoke-");
        var paths = new string[20];
        try
        {
            for (var i = 0; i < paths.Length; i++)
            {
                var path = paths[i] = Path.Combine(fixture.FullName, $"mixed-{i + 1:00}.txt");
                File.WriteAllText(path, "Test fixture");
                var zone = (i / 4) switch
                {
                    0 => $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://source-{i}.example.test/file\r\n",
                    1 => $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://ref-{i}.example.test/downloads\r\n",
                    2 => "[ZoneTransfer]\r\nZoneId=3\r\n",
                    3 => null,
                    _ => new string('x', 65537)
                };
                if (zone is not null) File.WriteAllText(path + ":Zone.Identifier", zone);
            }

            var grid = (DataGrid)window.FindName("BatchResults");
            var batchStatus = (TextBlock)window.FindName("BatchStatus");
            Drop(window, paths);
            await UntilAsync(() => grid.Items.Count == 20 && batchStatus.Text == "20 files checked", "Expected 20 routed-drop results.");
            for (var i = 0; i < paths.Length; i++)
            {
                var row = grid.Items[i];
                var domain = i < 4 ? $"source-{i}.example.test" : i < 8 ? $"ref-{i}.example.test" : "—";
                if (Field(row, "FileName") != Path.GetFileName(paths[i]) || Field(row, "Domain") != domain
                    || Field(row, "Status") != labels[i / 4])
                    throw new InvalidOperationException($"Wrong classification in row {i + 1}.");
            }

            grid.SelectedIndex = 5;
            grid.UpdateLayout();
            Console.WriteLine($"Batch width {grid.ActualWidth:0}; column widths: {string.Join(", ", grid.Columns.Select(c => c.ActualWidth.ToString("0")))}.");
            if (grid.Columns.Sum(c => c.ActualWidth) < grid.ActualWidth - 32)
                throw new InvalidOperationException("The batch columns leave unused space while truncating content.");
            Capture(window, "02-batch");
            if (grid.ColumnHeaderStyle is null || grid.GridLinesVisibility != DataGridGridLinesVisibility.Horizontal)
                throw new InvalidOperationException("The batch table is missing the flat table style.");
            var details = (Button)window.FindName("ViewBatchDetailsButton");
            details.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (((TextBlock)window.FindName("FileNameText")).Text != Path.GetFileName(paths[5])
                || ((TextBlock)window.FindName("ResultStatus")).Text != "Only the referring page was recorded. There is no direct download URL.")
                throw new InvalidOperationException("Expected existing single-file referrer detail.");
            Capture(window, "03-file-detail");
            ((Button)window.FindName("BackToBatchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!grid.IsVisible || grid.Items.Count != 20 || grid.SelectedIndex != 5)
                throw new InvalidOperationException("Batch results or selection were lost after Back.");

            var folder = Directory.CreateDirectory(Path.Combine(fixture.FullName, "folder"));
            File.WriteAllText(Path.Combine(folder.FullName, "ignored.txt"), "Not inspected");
            Drop(window, [paths[0], folder.FullName]);
            await UntilAsync(() => grid.Items.Count == 2 && batchStatus.Text == "2 files checked", "Folder drop should produce only two input rows.");
            if (Field(grid.Items[1], "Status") != "Read failed" || Field(grid.Items[1], "FileName") != folder.Name)
                throw new InvalidOperationException("A folder was not rejected without recursion.");
            Console.WriteLine("PASS: routed file drop, all 20 rows, five states, domains, cached detail/Back, and no folder recursion.");
        }
        finally { fixture.Delete(recursive: true); }
    }

    private static async Task VerifySavedSourcesAsync(MainWindow window)
    {
        var fixture = Directory.CreateTempSubdirectory("wf-saved-source-smoke-");
        try
        {
            var original = Path.Combine(fixture.FullName, "installer.bin");
            var second = Path.Combine(fixture.FullName, "second.bin");
            var archive = Directory.CreateDirectory(Path.Combine(fixture.FullName, "archive"));
            var copy = Path.Combine(archive.FullName, "renamed.bin");
            var different = Path.Combine(archive.FullName, Path.GetFileName(original));
            File.WriteAllText(original, "Sample A");
            File.WriteAllText(second, "Sample A");
            File.WriteAllText(different, "Sample B");
            File.WriteAllText(original + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"
                + "HostUrl=https://cdn.example/installer?token=hidden\r\nReferrerUrl=https://vendor.example/downloads\r\n");
            File.WriteAllText(second + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"
                + "ReferrerUrl=https://mirror.example/releases\r\n");

            var save = (Button)window.FindName("SaveSourceButton");
            var status = (TextBlock)window.FindName("SavedSourcesStatus");
            var entries = (ItemsControl)window.FindName("SavedSourceEntries");
            var selectedName = (TextBlock)window.FindName("FileNameText");
            var active = typeof(MainWindow).GetField("savedSourceOperation", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var sourceDb = Path.Combine(Path.GetDirectoryName(DownloadStore.DefaultPath)!, SavedSourceStore.FileName);
            if (window.FindName("BrowserLookupPanel") is not null)
                throw new InvalidOperationException("Browser profile lookup is still visible in the app.");

            Drop(window, [original]);
            await UntilAsync(() => save.IsVisible && save.IsEnabled, "Save source was not available.");
            if (File.Exists(sourceDb))
                throw new InvalidOperationException("Inspecting a file wrote a record before user consent.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => status.Text == "Source saved on this PC." && entries.Items.Count == 1, "Saving the first source failed.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => status.Text.StartsWith("This source is already saved", StringComparison.Ordinal),
                "Duplicate save was not recognized.");

            Drop(window, [second]);
            await UntilAsync(() => selectedName.Text == "second.bin" && save.IsVisible && save.IsEnabled,
                "Save source was not available for a referrer-only file.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => status.Text == "Source saved on this PC." && entries.Items.Count == 2, "Saving the second source failed.");

            // Copy just the primary stream, like a move via storage that drops Windows metadata.
            File.WriteAllBytes(copy, File.ReadAllBytes(original));
            File.Delete(original);
            Drop(window, [copy]);
            await UntilAsync(() => entries.Items.Count == 2, "A relocated copy with no metadata did not get both sources.");
            if (save.IsVisible || ((TextBlock)window.FindName("ResultStatus")).Text != "Saved source found for identical file contents")
                throw new InvalidOperationException("Saved evidence was not distinguished from live file metadata.");
            var urls = entries.Items.Cast<object>().SelectMany(item =>
                ((System.Collections.IEnumerable)item.GetType().GetProperty("Urls")!.GetValue(item)!).Cast<object>())
                .Select(item => Field(item, "Value")).OrderBy(url => url, StringComparer.Ordinal).ToArray();
            if (!urls.SequenceEqual(new[] { "https://cdn.example/installer", "https://mirror.example/releases", "https://vendor.example/downloads" }))
                throw new InvalidOperationException("Saved URLs were not separated, sanitized and restored.");
            Capture(window, "03b-saved-sources");

            Drop(window, [different]);
            await UntilAsync(() => selectedName.Text == "installer.bin" && active.GetValue(window) is null
                && ((Button)window.FindName("ChangeFileButton")).IsEnabled, "Same-name lookup did not complete.");
            if (entries.Items.Count != 0 || ((GroupBox)window.FindName("SavedSourcesPanel")).IsVisible)
                throw new InvalidOperationException("Different contents were incorrectly matched.");
            Console.WriteLine("PASS: manual local save, duplicate save, same-content multi-source lookup, lost metadata, and same-name mismatch.");
        }
        finally { fixture.Delete(recursive: true); }
    }


    private static async Task VerifyBatchSaveAndManagementAsync(MainWindow window)
    {
        var fixture = Directory.CreateTempSubdirectory("wf-batch-save-smoke-");
        try
        {
            var files = Enumerable.Range(0, 20).Select(i =>
            {
                var path = Path.Combine(fixture.FullName, $"batch-source-{i:00}.txt");
                File.WriteAllText(path, $"Unique batch contents {i:00}");
                var metadata = i switch
                {
                    < 4 => $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://batch.example/{i}?secret=1\r\n",
                    < 8 => $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://batch.example/ref/{i}\r\n",
                    < 12 => "[ZoneTransfer]\r\nZoneId=3\r\n",
                    < 16 => null,
                    _ => new string('x', 65537)
                };
                if (metadata is not null)
                    File.WriteAllText(path + ":Zone.Identifier", metadata);
                return path;
            }).ToArray();
            var grid = (DataGrid)window.FindName("BatchResults");
            var save = (Button)window.FindName("BatchSaveButton");
            var selection = (TextBlock)window.FindName("BatchSaveSelection");
            var status = (TextBlock)window.FindName("BatchSaveStatus");
            Drop(window, files);
            await UntilAsync(() => grid.Items.Count == 20 && selection.Text == "0 selected of 8 with savable links",
                "Batch should start with 8 eligible rows and no selections.");
            if (save.IsEnabled)
                throw new InvalidOperationException("Batch save was enabled without an explicit selection.");

            ((Button)window.FindName("BatchSelectAllButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => selection.Text.StartsWith("8 selected", StringComparison.Ordinal), "Could not select eligible batch rows.");
            grid.ScrollIntoView(grid.Items[0], grid.Columns[0]);
            grid.UpdateLayout();
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
            var box = FindVisual<CheckBox>(row);
            if (box is null || box.IsChecked != true)
                throw new InvalidOperationException("No selected checkbox was shown for the first eligible row.");
            var peer = new System.Windows.Automation.Peers.CheckBoxAutomationPeer(box);
            var toggle = (System.Windows.Automation.Provider.IToggleProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Toggle);
            toggle.Toggle();
            await UntilAsync(() => selection.Text.StartsWith("7 selected", StringComparison.Ordinal), "Individual checkbox did not change the set.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => status.Text.StartsWith("Saved: 7", StringComparison.Ordinal), "Expected 7 saved source records.");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => status.Text.Contains("Already saved: 7", StringComparison.Ordinal), "Repeated save did not deduplicate.");

            var moved = Path.Combine(fixture.FullName, "moved-batch.txt");
            File.WriteAllBytes(moved, File.ReadAllBytes(files[2]));
            File.Delete(files[2]);
            Drop(window, [moved]);
            var entries = (ItemsControl)window.FindName("SavedSourceEntries");
            await UntilAsync(() => entries.Items.Count == 1, "Batch-saved content did not match after relocation without metadata.");

            ((TabItem)window.FindName("SavedSourcesTab")).IsSelected = true;
            var search = (TextBox)window.FindName("SavedSourceSearch");
            var searchButton = (Button)window.FindName("SearchSavedSourcesButton");
            var list = (ListBox)window.FindName("SavedSourceList");
            await UntilAsync(() => list.Items.Count >= 7 && searchButton.IsEnabled, "Saved-sources tab did not load.");
            search.Text = "batch.example";
            searchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => list.Items.Count == 7 && searchButton.IsEnabled, "Domain search did not show the saved rows only.");
            search.Text = "batch-source-02";
            searchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => list.Items.Count == 1 && searchButton.IsEnabled, "File-name search did not find the moved record.");
            list.SelectedIndex = 0;
            var detail = (ContentControl)window.FindName("ManagedSourceDetail");
            if (detail.Content is null)
                throw new InvalidOperationException("Selected entry did not surface its links.");
            Capture(window, "03c-saved-source-manager");
            var remove = (Button)window.FindName("RemoveSavedSourceButton");
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)window.FindName("CancelRemoveSavedSourceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (list.Items.Count != 1)
                throw new InvalidOperationException("Cancelling removal altered the saved records.");
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)window.FindName("ConfirmRemoveSavedSourceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => list.Items.Count == 0 && searchButton.IsEnabled, "Confirmed removal did not clear this record.");
            Drop(window, [moved]);
            var active = typeof(MainWindow).GetField("savedSourceOperation", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await UntilAsync(() => active.GetValue(window) is null && ((Button)window.FindName("ChangeFileButton")).IsEnabled,
                "Post-deletion detail check did not complete.");
            if (entries.Items.Count > 0 || !File.Exists(moved))
                throw new InvalidOperationException("Deletion did not remove the record or modified the actual file.");
            Console.WriteLine("PASS: mixed batch opt-in, selection, deduplication, renamed recovery, name/domain search, confirmation, and record-only deletion.");
        }
        finally { fixture.Delete(recursive: true); }
    }


    private static async Task VerifyOfflineUpdatesAsync(MainWindow window)
    {
        if (Environment.GetEnvironmentVariable("WF_SMOKE_OFFLINE_UPDATE") != "1")
            return;
        ((TabItem)window.FindName("SettingsTab")).IsSelected = true;
        var check = (Button)window.FindName("CheckForUpdatesButton");
        var install = (Button)window.FindName("InstallUpdateButton");
        var status = (TextBlock)window.FindName("UpdateStatusText");
        var releases = (Button)window.FindName("OpenReleasesButton");
        if (!releases.IsVisible || install.IsVisible || !check.IsEnabled)
            throw new InvalidOperationException("Initial update controls were incorrect.");
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(35));
        while (!check.IsEnabled)
            await Task.Delay(50, timeout.Token);
        if (install.IsVisible || !status.Text.StartsWith("Could not check the official release.", StringComparison.Ordinal))
            throw new InvalidOperationException("Offline update should fail without offering an installer.");
        Console.WriteLine("PASS: manual Update check and safe offline failure.");
    }

    private static async Task VerifyMotionAsync(MainWindow window)
    {
        var expected = Environment.GetEnvironmentVariable("WF_SMOKE_MOTION");
        if (expected is not ("on" or "off"))
            return;
        var shouldAnimate = expected == "on";
        if (SystemParameters.ClientAreaAnimation != shouldAnimate || SystemParameters.HighContrast)
            throw new InvalidOperationException("The sandbox is not in the expected motion preference state.");

        var navigation = (TabControl)window.FindName("Navigation");
        ((TabItem)window.FindName("SettingsTab")).IsSelected = true;
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        var surface = (ContentPresenter)navigation.Template.FindName("PART_SelectedContentHost", navigation);
        if (surface.HasAnimatedProperties != shouldAnimate)
            throw new InvalidOperationException("Tab transitions ignored the Windows preference.");

        await Task.Delay(45);
        var slide = surface.RenderTransform as TranslateTransform;
        if (shouldAnimate ? slide is null || slide.X <= 1 || surface.Opacity >= 0.98
            : slide is not null || Math.Abs(surface.Opacity - 1) > 0.01)
            throw new InvalidOperationException("The next page did not actually move and fade as configured.");
        if (shouldAnimate)
            Capture(window, "04a-tab-transition");
        await Task.Delay(245);
        if (Math.Abs(surface.Opacity - 1) > 0.01 || slide is not null && Math.Abs(slide.X) > 0.1)
            throw new InvalidOperationException("The page transition did not settle.");

        var fixture = Directory.CreateTempSubdirectory("wf-motion-");
        try
        {
            var sample = Path.Combine(fixture.FullName, "motion.txt");
            File.WriteAllText(sample, "Synthetic motion test");
            var card = (FrameworkElement)window.FindName("ResultCard");
            Drop(window, [sample]);
            await UntilAsync(() => ((TextBlock)window.FindName("ResultStatus")).Text == "No source clues found",
                "Fixture did not reach result rendering.");
            if (card.HasAnimatedProperties != shouldAnimate ||
                (card.RenderTransform is TranslateTransform) != shouldAnimate)
                throw new InvalidOperationException("Result transitions ignored the Windows preference.");
            await Task.Delay(260);
            if (Math.Abs(card.Opacity - 1) > 0.01 ||
                card.RenderTransform is TranslateTransform t && Math.Abs(t.Y) > 0.1)
                throw new InvalidOperationException("Result animation did not settle at the original layout.");
        }
        finally { fixture.Delete(recursive: true); }
        Console.WriteLine($"PASS: tab and result motion with Windows animations {expected}.");
    }


    private static void Capture(Window window, string name)
    {
        var output = Environment.GetEnvironmentVariable("WF_SMOKE_SCREENSHOTS");
        if (string.IsNullOrEmpty(output)) return;
        window.UpdateLayout();
        var visual = (FrameworkElement)window.Content;
        var size = visual.RenderSize;
        var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * 1.5),
            (int)Math.Ceiling(size.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
        image.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(output, name + ".png"));
        png.Save(file);
    }

    private static T? FindVisual<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T item) return item;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindVisual<T>(VisualTreeHelper.GetChild(parent, i)) is { } result)
                return result;
        return null;
    }

    private static async Task VerifySelectorsAndHistoryAsync(App app)
    {
        var fixture = Directory.CreateTempSubdirectory("wf-history-smoke-");
        var preference = Path.Combine(Path.GetDirectoryName(DownloadStore.DefaultPath)!, "ui-language.txt");
        try
        {
            var window = (MainWindow)app.MainWindow;
            ((TabItem)window.FindName("SettingsTab")).IsSelected = true;
            window.UpdateLayout();
            var language = (ComboBox)window.FindName("LanguagePicker");
            Capture(window, "04-settings");
            await VerifyDropDownAsync(language);
            language.SelectedIndex = 1;
            await UntilAsync(() => app.MainWindow != window, "Language selector did not rebuild the app window.");
            window = (MainWindow)app.MainWindow;
            language = (ComboBox)window.FindName("LanguagePicker");
            if (language.SelectedIndex != 1 || File.ReadAllText(preference).Trim() != "zh-CN")
                throw new InvalidOperationException("Simplified Chinese selection was not persisted.");
            Capture(window, "05-settings-zh");
            language.SelectedIndex = 0;
            await UntilAsync(() => app.MainWindow != window, "Switching back to English did not rebuild the window.");
            window = (MainWindow)app.MainWindow;
            var store = new DownloadStore(DownloadStore.DefaultPath);
            string[] browsers = ["chrome", "edge", "chrome"];
            string[] names = ["WhereFrom-Setup.exe", "reference-pack.zip", "release-notes.pdf"];
            for (var n = 0; n < names.Length; n++)
            {
                var sample = Path.Combine(fixture.FullName, names[n]);
                File.WriteAllText(sample, "Synthetic download");
                var time = DateTimeOffset.Now.AddMinutes(-n);
                if (!store.Save(new BrowserDownload(browsers[n], n.ToString(), sample, time, time,
                    $"https://downloads.example/{n}", n == 1 ? "https://cdn.example/files" : null, null, false)))
                    throw new InvalidOperationException("Could not seed a synthetic browser download.");
            }
            var historyTab = (TabItem)window.FindName("HistoryTab");
            var refreshHistory = typeof(MainWindow).GetMethod("RefreshHistoryAvailabilityAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            for (var attempt = 0; attempt < 20 && historyTab.Visibility != Visibility.Visible; attempt++)
            {
                await (Task)refreshHistory.Invoke(window, null)!;
                if (historyTab.Visibility != Visibility.Visible) await Task.Delay(50);
            }
            if (historyTab.Visibility != Visibility.Visible)
                throw new InvalidOperationException("The app did not discover the seeded download history.");
            ((Button)window.FindName("OpenHistoryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var history = (DownloadHistoryView)window.FindName("HistoryView");
            var rows = (ListView)history.FindName("HistoryList");
            await UntilAsync(() => rows.IsVisible && rows.Items.Count == 3, "Expected three download records.");
            rows.UpdateLayout();
            if (rows.ItemContainerGenerator.ContainerFromIndex(0) is not ListViewItem row ||
                FindVisual<GridViewRowPresenter>(row) is not { } presenter || presenter.Columns?.Count != 4)
                throw new InvalidOperationException("The history row template did not render the four table columns.");
            Capture(window, "06-downloads");
            var filter = (ComboBox)history.FindName("BrowserFilter");
            await VerifyDropDownAsync(filter);
            filter.SelectedIndex = 2;
            await UntilAsync(() => rows.Items.Count == 1, "The Edge filter did not update the table.");
            var search = (TextBox)history.FindName("SearchBox");
            search.Text = "no matching fixture";
            await UntilAsync(() => rows.Items.Count == 0, "The search field did not update the table.");
            search.Clear();
            filter.SelectedIndex = 0;
            await UntilAsync(() => rows.Items.Count == 3, "Clearing the filters did not recover the three records.");
            Console.WriteLine("PASS: English/Chinese setting, styled dropdown popups, history row template, browser filter and search.");
            await VerifyChineseNavAsync(app);
        }
        finally
        {
            fixture.Delete(recursive: true);
            // This harness runs in an initially clean, disposable profile only.
        }
    }

    private static async Task VerifyChineseNavAsync(App app)
    {
        var prior = (MainWindow)app.MainWindow;
        ((TabItem)prior.FindName("SettingsTab")).IsSelected = true;
        ((ComboBox)prior.FindName("LanguagePicker")).SelectedIndex = 1;
        await UntilAsync(() => app.MainWindow != prior, "Could not switch to Chinese nav fixture.");
        var window = (MainWindow)app.MainWindow;
        var history = (TabItem)window.FindName("HistoryTab");
        await UntilAsync(() => history.IsVisible, "Chinese legacy history tab is missing.");
        history.IsSelected = true;
        window.Activate();
        history.Focus();
        await Task.Delay(270);
        AssertNavGeometry(window);
        Capture(window, "07-navigation-zh");
        window.Width = window.MinWidth;
        await window.Dispatcher.InvokeAsync(window.UpdateLayout, System.Windows.Threading.DispatcherPriority.Loaded);
        AssertNavGeometry(window);
        Capture(window, "08-navigation-zh-narrow");
        Console.WriteLine("PASS: four Chinese nav labels, no clipped borders or overlap at normal and minimum width.");
    }

    private static void AssertNavGeometry(MainWindow window)
    {
        var tabs = (TabControl)window.FindName("Navigation");
        var headers = (Panel)tabs.Template.FindName("NavigationHeaderItems", tabs);
        var bounds = tabs.Items.OfType<TabItem>().Where(tab => tab.IsVisible).Select(tab =>
        {
            tab.ApplyTemplate();
            var card = (FrameworkElement)tab.Template.FindName("ItemSurface", tab);
            return card.TransformToAncestor(headers).TransformBounds(new Rect(card.RenderSize));
        }).ToArray();
        if (bounds.Length != 4)
            throw new InvalidOperationException("Expected all four nav tabs.");
        foreach (var card in bounds)
            if (card.Width <= 0 || card.Left < -0.5 || card.Top < -0.5
                || card.Right > headers.ActualWidth + 0.5 || card.Bottom > headers.ActualHeight + 0.5)
                throw new InvalidOperationException($"Nav tab outside header bounds: {card} / {headers.RenderSize}.");
        for (var i = 0; i < bounds.Length; i++)
            for (var j = i + 1; j < bounds.Length; j++)
            {
                var overlap = Rect.Intersect(bounds[i], bounds[j]);
                if (!overlap.IsEmpty && overlap.Width > 0.5 && overlap.Height > 0.5)
                    throw new InvalidOperationException("Neighboring nav labels overlap.");
            }
    }

    private static async Task VerifyDropDownAsync(ComboBox selector)
    {
        selector.ApplyTemplate();
        var popup = selector.Template.FindName("PART_Popup", selector) as Popup;
        var toggle = selector.Template.FindName("DropToggle", selector) as ToggleButton;
        if (popup is null || toggle is null) throw new InvalidOperationException("Missing dropdown parts.");
        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        await UntilAsync(() => selector.IsDropDownOpen && popup.IsOpen, "Dropdown did not open.");
        selector.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
        await UntilAsync(() => !popup.IsOpen && toggle.IsChecked == false, "Dropdown did not close.");
    }
}