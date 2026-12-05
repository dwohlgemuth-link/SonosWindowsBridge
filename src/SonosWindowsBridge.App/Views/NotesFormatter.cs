using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using SonosWindowsBridge.App.Services;

namespace SonosWindowsBridge.App.Views;

/// <summary>Angehängte Eigenschaft: zeigt Release-Notes gegliedert in einem <see cref="RichTextBlock"/>.</summary>
public static class NotesFormatter
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.RegisterAttached(
        "Markdown", typeof(string), typeof(NotesFormatter), new PropertyMetadata(string.Empty, OnMarkdownChanged));

    public static string GetMarkdown(RichTextBlock target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return (string)target.GetValue(MarkdownProperty);
    }

    public static void SetMarkdown(RichTextBlock target, string value)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.SetValue(MarkdownProperty, value);
    }

    private static void OnMarkdownChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not RichTextBlock target)
        {
            return;
        }

        target.Blocks.Clear();
        foreach (var block in ReleaseNotes.Parse(args.NewValue as string ?? string.Empty))
        {
            var bullet = block.Kind == NoteKind.Bullet;
            var heading = block.Kind == NoteKind.Heading;
            var paragraph = new Paragraph
            {
                // Hängender Einzug: Folgezeilen eines Aufzählungspunkts stehen unter dem Text.
                Margin = new Thickness(bullet ? 12 : 0, heading && target.Blocks.Count > 0 ? 8 : 2, 0, 0),
                TextIndent = bullet ? -10 : 0,
                FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
            };
            paragraph.Inlines.Add(new Run { Text = bullet ? $"• {block.Text}" : block.Text });
            target.Blocks.Add(paragraph);
        }
    }
}
