using System.Globalization;
using System.IO;
using System.Windows;

namespace WhereFrom.App;

internal static class UiLanguage
{
    private const string English = "en";
    private const string SimplifiedChinese = "zh-CN";
    private static readonly string PreferenceFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WhereFrom", "ui-language.txt");
    private static ResourceDictionary? dictionary;

    internal static string Current { get; private set; } = English;

    internal static void Initialize()
    {
        var saved = English;
        try
        {
            saved = File.ReadAllText(PreferenceFile).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A new profile or an unreadable preference starts in English.
        }
        Apply(saved == SimplifiedChinese ? SimplifiedChinese : English);
    }

    internal static bool TryChange(string language)
    {
        if (language is not (English or SimplifiedChinese))
            return false;

        var pending = PreferenceFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferenceFile)!);
            File.WriteAllText(pending, language);
            File.Move(pending, PreferenceFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(pending); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }

        Apply(language);
        return true;
    }

    private static void Apply(string language)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        var localized = new ResourceDictionary
        {
            Source = new Uri($"Languages/{language}.xaml", UriKind.Relative)
        };
        Current = language;
        if (dictionary is null)
            merged.Add(localized);
        else
            merged[merged.IndexOf(dictionary)] = localized;
        dictionary = localized;
    }

    internal static string T(string key, params object[] arguments)
    {
        var value = (string)Application.Current.FindResource(key);
        return arguments.Length == 0 ? value : string.Format(CultureInfo.GetCultureInfo(Current), value, arguments);
    }
}
