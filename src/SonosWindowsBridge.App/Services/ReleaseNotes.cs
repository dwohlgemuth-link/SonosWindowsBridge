using System.Text.RegularExpressions;

namespace SonosWindowsBridge.App.Services;

public enum NoteKind
{
    Text,
    Heading,
    Bullet,
}

public sealed record NoteBlock(NoteKind Kind, string Text);

/// <summary>Zerlegt das Markdown der Release-Notes in Absätze ohne Auszeichnungszeichen.</summary>
public static partial class ReleaseNotes
{
    public static IReadOnlyList<NoteBlock> Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = Comment().Replace(markdown, string.Empty).ReplaceLineEndings("\n").Split('\n');
        var blocks = new List<NoteBlock>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim().TrimStart('>').TrimStart();

            // Trennlinien, Sprungmarken-Leisten und Tabellenköpfe tragen im Dialog keine Information.
            if (Rule().IsMatch(line) || AnchorBar().IsMatch(line)
                || (line.StartsWith('|') && i + 1 < lines.Length && IsTableRule(lines[i + 1])))
            {
                continue;
            }

            if (ToBlock(line) is { Text.Length: > 0 } block)
            {
                blocks.Add(block);
            }
        }

        return blocks;
    }

    private static bool IsTableRule(string line) => line.TrimStart().StartsWith('|') && Rule().IsMatch(line.Trim());

    private static NoteBlock ToBlock(string line)
    {
        if (line.StartsWith('#'))
        {
            return new NoteBlock(NoteKind.Heading, Clean(line.TrimStart('#').TrimEnd('#')));
        }

        if (line.StartsWith('|'))
        {
            var cells = line.Trim('|').Split('|').Select(Clean).Where(cell => cell.Length > 0).ToArray();
            var text = cells.Length > 1 ? $"{cells[0]}: {string.Join(", ", cells[1..])}" : string.Concat(cells);
            return new NoteBlock(NoteKind.Bullet, text);
        }

        if (ListMarker().Match(line) is { Success: true } marker)
        {
            return new NoteBlock(NoteKind.Bullet, Clean(line[marker.Length..]));
        }

        // Eine komplett fett gesetzte Zeile dient als Zwischenüberschrift.
        var kind = BoldLine().IsMatch(line) ? NoteKind.Heading : NoteKind.Text;
        return new NoteBlock(kind, Clean(line));
    }

    private static string Clean(string text) => Emphasis().Replace(Link().Replace(text, "$1"), "$1").Trim();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    /// <summary>Waagerechte Linie oder Trennzeile einer Tabelle.</summary>
    [GeneratedRegex(@"^(?=.*(--|\*\*\*|___))[|:\-*_ ]+$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^\[[^\]]*\]\(#[^)]*\)(\s*[·|]\s*\[[^\]]*\]\(#[^)]*\))*$")]
    private static partial Regex AnchorBar();

    [GeneratedRegex(@"^([-*+]|\d+\.)\s+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"^\*\*[^*]+\*\*:?$")]
    private static partial Regex BoldLine();

    /// <summary>Links und Bilder; nur der Text bleibt.</summary>
    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    /// <summary>Fett, kursiv und Code; Unterstriche in Dateinamen bleiben stehen.</summary>
    [GeneratedRegex(@"\*\*|__(?!\w)|(?<!\w)__|`|(?<![\w*])\*(?=\S)([^*]+)(?<=\S)\*(?![\w*])")]
    private static partial Regex Emphasis();
}
