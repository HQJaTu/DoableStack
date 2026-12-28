using System.Diagnostics;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

namespace DoableStack.Poc;

/// <summary>New task as a panel that activates the app while it is open and hides the app when it closes, so that macOS
/// itself gives the keys back to the previous app (SPEC-macOS §5.2). A non-activating panel took the keys, but on
/// macOS 27 the previous app's window did not get them back, not even after an explicit activation.</summary>
internal sealed class CapturePopup : NSPanel
{
    private readonly NSTextField _text;

    public CapturePopup(Action<string> captured) : base(new CGRect(0, 0, 560, 56),
        NSWindowStyle.NonactivatingPanel | NSWindowStyle.Titled | NSWindowStyle.FullSizeContentView, NSBackingStore.Buffered, false)
    {
        TitleVisibility = NSWindowTitleVisibility.Hidden;
        TitlebarAppearsTransparent = true;
        Level = NSWindowLevel.Floating;
        HidesOnDeactivate = true; // a click into another app puts the box away
        CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary;
        _text = new NSTextField(new CGRect(14, 14, 532, 28))
        {
            PlaceholderString = "New task: Enter saves, Esc cancels",
            Font = NSFont.SystemFontOfSize(18)!,
            Bordered = false, DrawsBackground = false, FocusRingType = NSFocusRingType.None,
            Delegate = new Keys(this, captured),
        };
        ContentView!.AddSubview(_text);
    }

    public override bool CanBecomeKeyWindow => true;

    public void Open()
    {
        var before = FrontApp();
        var clock = Stopwatch.StartNew();
        _text.StringValue = "";
        Center();
        NSApplication.SharedApplication.Activate();
        MakeKeyAndOrderFront(null);
        MakeFirstResponder(_text);
        var shown = clock.ElapsedMilliseconds;
        NSTimer.CreateScheduledTimer(0.3, _ =>
        {
            var now = FrontApp();
            var line = $"New task: shown in {shown} ms, takes keys: {IsKeyWindow}, app in front: {before} -> {now}";
            if (IsKeyWindow) Report.Ok(line); else Report.Fail(line);
        });
    }

    private void Close(string how)
    {
        OrderOut(null);
        NSApplication.SharedApplication.Hide(this); // macOS activates the app that was in front before
        NSTimer.CreateScheduledTimer(0.3, _ => Report.Info($"New task closed ({how}); app in front: {FrontApp()}. Type a letter: does it land there?"));
    }

    private static string FrontApp() => NSWorkspace.SharedWorkspace.FrontmostApplication?.LocalizedName ?? "(none)";

    private sealed class Keys(CapturePopup popup, Action<string> captured) : NSTextFieldDelegate
    {
        public override bool DoCommandBySelector(NSControl control, NSTextView textView, Selector commandSelector)
        {
            switch (commandSelector.Name)
            {
                case "insertNewline:":
                    var title = control.StringValue.Trim();
                    popup.Close("Enter");
                    if (title.Length > 0) captured(title);
                    return true;
                case "cancelOperation:":
                    popup.Close("Esc");
                    return true;
                default:
                    return false;
            }
        }
    }
}
