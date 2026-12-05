using System.Globalization;
using Microsoft.Windows.Globalization;

namespace SonosWindowsBridge.App.Services;

/// <summary>Oberflächensprache: Deutsch für de-*, sonst Englisch; in den Einstellungen übersteuerbar.</summary>
internal static class Language
{
    public const string German = "de-DE";
    public const string English = "en-US";

    /// <summary>Muss vor dem ersten Zugriff auf Texte und Fenster laufen.</summary>
    public static void Apply(string? chosen) => ApplicationLanguages.PrimaryLanguageOverride =
        chosen is German or English ? chosen
        : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? German
        : English;
}
