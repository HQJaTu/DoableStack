using AppKit;
using CoreGraphics;
using Foundation;

namespace DoableStack.Mac;

/// <summary>Small questions. They run inside the app, so the panel must know not to close itself meanwhile.</summary>
internal static class Dialogs
{
    public static bool IsOpen { get; private set; }

    /// <summary>One line of text; null when cancelled.</summary>
    public static string? Ask(string question, string initial = "")
    {
        var text = new TextLine(new CGRect(0, 0, 420, 24)) { StringValue = initial };
        using var alert = new NSAlert { MessageText = question, AccessoryView = text };
        alert.AddButton("OK");
        alert.AddButton("Cancel");
        alert.Window.InitialFirstResponder = text;
        return Run(alert) ? text.StringValue : null;
    }

    public static bool Confirm(string message, string details, string yes, string no = "Cancel")
    {
        using var alert = new NSAlert { MessageText = message, InformativeText = details };
        alert.AddButton(yes);
        alert.AddButton(no);
        return Run(alert);
    }

    /// <summary>For what cannot be undone: Return does nothing, so the button has to be clicked.</summary>
    public static bool ConfirmDelete(string message, string details, string delete)
    {
        using var alert = new NSAlert { MessageText = message, InformativeText = details, AlertStyle = NSAlertStyle.Critical };
        var button = alert.AddButton(delete);
        button.HasDestructiveAction = true;
        button.KeyEquivalent = "";
        alert.AddButton("Cancel");
        return Run(alert);
    }

    public static void Tell(string message, string details)
    {
        using var alert = new NSAlert { MessageText = message, InformativeText = details };
        Run(alert);
    }

    private static bool Run(NSAlert alert)
    {
        IsOpen = true;
        try { return alert.RunModal() == (nint)(long)NSAlertButtonReturn.First; }
        finally { IsOpen = false; }
    }

    /// <summary>Starts with the cursor at the end. AppKit selects all the text, and one stray key would replace a task's title.</summary>
    private sealed class TextLine(CGRect frame) : NSTextField(frame)
    {
        public override bool BecomeFirstResponder()
        {
            var became = base.BecomeFirstResponder();
            if (became && CurrentEditor is { } editor) editor.SelectedRange = new NSRange(StringValue.Length, 0);
            return became;
        }
    }
}
