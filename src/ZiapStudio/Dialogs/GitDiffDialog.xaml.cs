using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Dialogs;

/// <summary>Prima e dopo affiancati, per testo, JSON e immagini.</summary>
public sealed partial class GitDiffDialog : ContentDialog
{
    private static readonly SolidColorBrush Removed = new(Windows.UI.Color.FromArgb(70, 248, 81, 73));
    private static readonly SolidColorBrush Added = new(Windows.UI.Color.FromArgb(70, 46, 160, 67));
    private static readonly SolidColorBrush Gap = new(Windows.UI.Color.FromArgb(40, 128, 128, 128));
    private static readonly SolidColorBrush None = new(Microsoft.UI.Colors.Transparent);

    private GitDiffDialog(string title, XamlRoot root)
    {
        InitializeComponent();
        Title = title;
        Root.Width = Math.Clamp(root.Size.Width - 160, 420, 1400);
        Root.Height = Math.Clamp(root.Size.Height - 260, 260, 700);
    }

    public static SolidColorBrush LeftBrush(GitDiffKind kind) => kind switch
    {
        GitDiffKind.Removed or GitDiffKind.Changed => Removed,
        GitDiffKind.Gap => Gap,
        _ => None,
    };

    public static SolidColorBrush RightBrush(GitDiffKind kind) => kind switch
    {
        GitDiffKind.Added or GitDiffKind.Changed => Added,
        GitDiffKind.Gap => Gap,
        _ => None,
    };

    public static GitDiffDialog Changes(string path, string beforeTitle, string afterTitle, GitFileVersions versions, XamlRoot root)
    {
        var dialog = new GitDiffDialog(path, root);
        dialog.LeftTitle.Text = versions.Before is null ? beforeTitle + ": il file non esisteva" : beforeTitle;
        dialog.RightTitle.Text = versions.After is null ? afterTitle + ": file cancellato" : afterTitle;

        if (IsImage(path))
        {
            dialog.ShowImage(dialog.LeftImage, versions.Before);
            dialog.ShowImage(dialog.RightImage, versions.After);
            return dialog;
        }

        var before = GitTextDiff.Decode(versions.Before);
        var after = GitTextDiff.Decode(versions.After);
        if (before is null || after is null)
        {
            dialog.ShowNotice($"File binario o troppo grande per il confronto. Prima: {Size(versions.Before)}, dopo: {Size(versions.After)}.");
            return dialog;
        }

        var rows = GitTextDiff.Compare(before, after, Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase));
        if (rows is null)
        {
            dialog.ShowNotice("Le due versioni sono troppo diverse per un confronto riga per riga.");
        }
        else if (rows.All(r => r.Kind == GitDiffKind.Gap))
        {
            dialog.ShowNotice("Il testo è identico: sono cambiati solo gli a capo o la codifica.");
        }
        else
        {
            dialog.Rows.ItemsSource = rows;
            dialog.Rows.Visibility = Visibility.Visible;
        }

        return dialog;
    }

    public static GitDiffDialog Saved(string path, byte[] content, XamlRoot root)
    {
        var dialog = new GitDiffDialog(path, root);
        dialog.LeftTitle.Text = "Versione salvata nell'ultimo commit (sola lettura)";
        dialog.RightColumn.Width = new GridLength(0);
        if (IsImage(path))
        {
            dialog.ShowImage(dialog.LeftImage, content);
        }
        else if (GitTextDiff.Decode(content) is { } text)
        {
            dialog.SavedText.Text = text.Length > 200_000 ? text[..200_000] + "\n… (file troncato)" : text;
            dialog.SavedText.Visibility = Visibility.Visible;
        }
        else
        {
            dialog.ShowNotice($"File binario o troppo grande da mostrare ({Size(content)}).");
        }

        return dialog;
    }

    private static bool IsImage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp";

    private static string Size(byte[]? content) => content is null ? "assente" : $"{content.Length / 1024.0:N1} KB";

    private void ShowNotice(string text)
    {
        Notice.Text = text;
        Notice.Visibility = Visibility.Visible;
    }

    private async void ShowImage(Image target, byte[]? content)
    {
        if (content is null) return;
        target.Visibility = Visibility.Visible;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(content);
                await writer.StoreAsync();
            }

            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            target.Source = image;
        }
        catch (Exception exception)
        {
            // Immagine non leggibile (per esempio cifrata da RPG Maker): si mostra il motivo.
            ShowNotice("Immagine non leggibile: " + exception.Message);
        }
    }
}
