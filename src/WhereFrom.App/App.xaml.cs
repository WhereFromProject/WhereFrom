using System.Windows;

namespace WhereFrom.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UiLanguage.Initialize();
#if WHEREFROM_BRANDED
        var icon = new System.Windows.Media.Imaging.IconBitmapDecoder(
            new Uri("pack://application:,,,/BrandIcon.ico"),
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        Resources["WhereFromBrandIcon"] = icon.Frames.OrderBy(frame => frame.PixelWidth)
            .FirstOrDefault(frame => frame.PixelWidth >= 64) ?? icon.Frames[^1];
#endif
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (e.Args.Length == 1)
            window.OpenStartupFile(e.Args[0]);
    }
}
