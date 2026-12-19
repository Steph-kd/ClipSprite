using ClipSprite.Core.History;

namespace ClipSprite.Core.Clipboard;

/// <summary>What the clipboard snapshot offered, in the terms the classifier needs.</summary>
/// <param name="HasFileList">A file list (CF_HDROP) was present.</param>
/// <param name="HasImage">An image format (PNG or DIB) was present.</param>
/// <param name="Text">The text, when the clipboard carried any.</param>
public readonly record struct ClipboardClassificationInput(bool HasFileList, bool HasImage, string? Text);

/// <summary>
/// Decides which <see cref="ClipItemKind"/> one clipboard snapshot is.
/// </summary>
/// <remarks>
/// <para>
/// The order is FileList, then Image, then Link, then Text, then Unknown, and
/// each step exists for a reason:
/// </para>
/// <list type="bullet">
/// <item>FileList beats text because Explorer puts the copied file names on the
/// clipboard as text alongside CF_HDROP. Classifying that as text would throw
/// away the ability to paste the files back, which is the action the user
/// meant.</item>
/// <item>Image beats text for the same reason: an image copied from a browser
/// also carries its alt text or URL.</item>
/// <item>Link is only for a single absolute http/https URL - see
/// <see cref="LinkDetector"/> for why the rule is that narrow.</item>
/// <item>Blank text is not an item: it is what an empty clipboard looks
/// like.</item>
/// </list>
/// </remarks>
public static class ClipboardClassifier
{
    /// <summary>Classifies one snapshot.</summary>
    public static ClipItemKind Classify(ClipboardClassificationInput input)
    {
        if (input.HasFileList)
        {
            return ClipItemKind.FileList;
        }

        if (input.HasImage)
        {
            return ClipItemKind.Image;
        }

        if (LinkDetector.IsSingleAbsoluteUrl(input.Text))
        {
            return ClipItemKind.Link;
        }

        if (!string.IsNullOrWhiteSpace(input.Text))
        {
            return ClipItemKind.Text;
        }

        return ClipItemKind.Unknown;
    }
}
