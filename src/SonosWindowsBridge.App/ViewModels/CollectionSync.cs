using System.Collections.ObjectModel;

namespace SonosWindowsBridge.App.ViewModels;

internal static class CollectionSync
{
    /// <summary>
    /// Gleicht eine Liste an Ort und Stelle ab. Vorhandene Einträge bleiben dieselben Objekte, damit
    /// Auswahl und Slider beim Aktualisieren nicht springen.
    /// </summary>
    public static void Apply<TItem, TSource>(
        ObservableCollection<TItem> target,
        IReadOnlyList<TSource> source,
        Func<TItem, string> itemKey,
        Func<TSource, string> sourceKey,
        Func<TSource, TItem> create,
        Action<TItem, TSource>? update = null)
    {
        var wanted = source.Select(sourceKey).ToHashSet(StringComparer.Ordinal);
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(itemKey(target[i])))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < source.Count; i++)
        {
            var key = sourceKey(source[i]);
            var found = -1;
            for (var j = i; j < target.Count; j++)
            {
                if (itemKey(target[j]) == key)
                {
                    found = j;
                    break;
                }
            }

            if (found < 0)
            {
                target.Insert(i, create(source[i]));
            }
            else if (found != i)
            {
                target.Move(found, i);
            }

            update?.Invoke(target[i], source[i]);
        }
    }
}
