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
        if (File.Exists(Path.Combine(profile, "wherefrom.db")) || File.Exists(Path.Combine(profile, "ui-language.txt")))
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
        }
        finally
        {
            fixture.Delete(recursive: true);
            // This harness runs in an initially clean, disposable profile only.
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