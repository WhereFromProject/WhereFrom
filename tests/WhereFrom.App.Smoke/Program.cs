using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using WhereFrom.App;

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
            var details = (Button)window.FindName("ViewBatchDetailsButton");
            details.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (((TextBlock)window.FindName("FileNameText")).Text != Path.GetFileName(paths[5])
                || ((TextBlock)window.FindName("ResultStatus")).Text != "Only the referring page was recorded. There is no direct download URL.")
                throw new InvalidOperationException("Expected existing single-file referrer detail.");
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
}