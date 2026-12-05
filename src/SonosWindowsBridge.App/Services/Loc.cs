using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;

namespace SonosWindowsBridge.App.Services;

/// <summary>Texte aus Strings/&lt;Sprache&gt;/Resources.resw für Code (XAML nutzt x:Uid).</summary>
internal static class Loc
{
    private static readonly ResourceLoader Loader = new();

    public static string Get(string key) => Loader.GetString(key);

    public static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), arguments);
}
