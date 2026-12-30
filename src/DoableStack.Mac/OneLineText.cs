using AppKit;

namespace DoableStack.Mac;

/// <summary>Text boxes with one line, where the user can always see what they type.</summary>
internal static class OneLineText
{
    /// <summary>Long text scrolls sideways. AppKit would wrap it to a second line, which is out of view.</summary>
    public static void KeepOnOneLine(this NSTextField field)
    {
        field.Cell.UsesSingleLineMode = true;
        field.Cell.Scrollable = true;
    }

    /// <summary>Scrolls to the cursor, and leaves room for it after the last letter: AppKit draws it outside the box there.</summary>
    public static void ShowCursor(this NSText editor)
    {
        if (editor.Superview is NSClipView clip)
        {
            var insets = clip.ContentInsets;
            clip.AutomaticallyAdjustsContentInsets = false;
            clip.ContentInsets = new NSEdgeInsets(insets.Top, insets.Left, insets.Bottom, 6);
        }
        editor.ScrollRangeToVisible(editor.SelectedRange);
    }
}
