using AppKit;
using CoreGraphics;
using DoableStack.Core;
using Foundation;
using ObjCRuntime;

namespace DoableStack.Mac;

/// <summary>New task (SPEC §5.3): one line, Enter saves to the Inbox. It activates the app while it is open; closing it hides the
/// app, and macOS then gives the keys back to the previous one (SPEC-macOS §5.2).</summary>
internal sealed class NewTaskWindow : NSPanel
{
    private const float BoxWidth = 560;
    private readonly WorkStack _stack;
    private readonly NSTextField _text;
    private readonly NSTextField _hint;
    private string? _source;

    public NewTaskWindow(WorkStack stack) : base(new CGRect(0, 0, BoxWidth, 84),
        NSWindowStyle.Titled | NSWindowStyle.FullSizeContentView, NSBackingStore.Buffered, false)
    {
        _stack = stack;
        TitleVisibility = NSWindowTitleVisibility.Hidden;
        TitlebarAppearsTransparent = true;
        Level = NSWindowLevel.Floating;
        HidesOnDeactivate = false; // AppDelegate puts it away, or it would come back by itself with the app
        CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary;
        _text = new NSTextField(new CGRect(14, 40, BoxWidth - 28, 28))
        {
            PlaceholderString = "New task",
            Font = NSFont.SystemFontOfSize(18)!,
            Bordered = false, DrawsBackground = false, FocusRingType = NSFocusRingType.None,
            Delegate = new Keys(this),
        };
        _text.KeepOnOneLine();
        _hint = NSTextField.CreateLabel("");
        _hint.Frame = new CGRect(16, 12, BoxWidth - 32, 16);
        _hint.Font = NSFont.SystemFontOfSize(11)!;
        _hint.TextColor = NSColor.SecondaryLabel;
        _hint.LineBreakMode = NSLineBreakMode.TruncatingTail;
        ContentView!.AddSubview(_text);
        ContentView.AddSubview(_hint);
    }

    public override bool CanBecomeKeyWindow => true;

    /// <summary>The box closed because the user was done with it, not because another app came to the front.</summary>
    public event Action? Finished;

    /// <summary>The box held a command (/exit, /restart, /compact) instead of a task.</summary>
    public event Action<AppCommand>? CommandEntered;

    public void Open()
    {
        // A draft survives a click elsewhere, and keeps the app it was started from as its source.
        if (_text.StringValue.Length == 0)
        {
            var front = NSWorkspace.SharedWorkspace.FrontmostApplication;
            _source = front is null || front.ProcessIdentifier == Environment.ProcessId ? null : front.LocalizedName;
        }
        ShowHint();
        if (!IsVisible) Center();
        AppDelegate.ComeToFront();
        MakeKeyAndOrderFront(null);
        MakeFirstResponder(_text);
        // AppKit selects all the text, and the next letter would replace a draft: go on at its end instead.
        if (_text.CurrentEditor is not { } editor) return;
        editor.SelectedRange = new NSRange(_text.StringValue.Length, 0);
        editor.ShowCursor();
    }

    private void ShowHint()
    {
        var from = _source is null ? "" : $"  ·  📎 {_source}";
        _hint.StringValue = AppCommands.Parse(_text.StringValue) switch
        {
            AppCommand.Exit => "Enter = quit DoableStack · Esc = cancel",
            AppCommand.Restart => "Enter = open your stack again · Esc = cancel",
            AppCommand.Compact => "Enter = compact the data (remove finished tasks older than 30 days) · Esc = cancel",
            _ when LinkDetector.FindHttps(_text.StringValue) is { } url => $"🔗 {url}{from}",
            _ => $"Enter = save to Inbox · Esc = cancel · /exit quits{from}",
        };
    }

    private void Save()
    {
        var text = _text.StringValue.Trim();
        var command = AppCommands.Parse(text);
        if (command == AppCommand.None && text.Length > 0) _stack.Capture(text, _source);
        Finish();
        if (command != AppCommand.None) CommandEntered?.Invoke(command);
    }

    private void Finish()
    {
        _text.StringValue = "";
        OrderOut(null);
        Finished?.Invoke();
    }

    private sealed class Keys(NewTaskWindow window) : NSTextFieldDelegate
    {
        public override void Changed(NSNotification notification) => window.ShowHint();

        public override bool DoCommandBySelector(NSControl control, NSTextView textView, Selector commandSelector)
        {
            switch (commandSelector.Name)
            {
                case "insertNewline:": window.Save(); return true;
                case "cancelOperation:": window.Finish(); return true;
                default: return false;
            }
        }
    }
}
