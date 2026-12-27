using System.Globalization;
using System.Windows;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal static class AppResources
{
    private static readonly string SystemLanguage = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    private static ResourceDictionary? strings;
    private static ResourceDictionary? palette;
    private static string? locale;
    private static MixerTheme? activeTheme;

    public static void Apply(MixerPreferences preferences)
    {
        var language = preferences.Language switch
        {
            LanguageChoice.Spanish => "es",
            LanguageChoice.English => "en",
            _ => SystemLanguage == "es" ? "es" : "en"
        };
        if (locale != language)
        {
            strings = Replace(strings, $"Strings.{language}");
            locale = language;
        }
        if (activeTheme != preferences.Theme)
        {
            palette = Replace(palette, preferences.Theme == MixerTheme.Light ? "Light" : "Dark");
            activeTheme = preferences.Theme;
        }
    }

    public static string Text(string key, params object[] args)
    {
        var value = Application.Current.TryFindResource(key) as string ?? key;
        return args.Length == 0 ? value : string.Format(CultureInfo.CurrentCulture, value, args);
    }

    private static ResourceDictionary Replace(ResourceDictionary? previous, string name)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var dictionary = new ResourceDictionary { Source = new Uri($"Resources/{name}.xaml", UriKind.Relative) };
        if (previous is null)
            dictionaries.Add(dictionary);
        else
            dictionaries[dictionaries.IndexOf(previous)] = dictionary;
        return dictionary;
    }
}
