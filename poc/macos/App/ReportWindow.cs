using AppKit;
using CoreGraphics;
using DoableStack.Core;
using DoableStack.Infrastructure.Agent;

namespace DoableStack.Poc;

/// <summary>Stands in for the panel: the stack as text, and the report.</summary>
internal sealed class ReportWindow : NSPanel
{
    private readonly WorkStack _stack;
    private readonly NSTextView _text;

    public ReportWindow(WorkStack stack, Action chooseFolder) : base(new CGRect(0, 0, 820, 520),
        NSWindowStyle.NonactivatingPanel | NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
    {
        _stack = stack;
        Title = "DoableStack PoC";
        HidesOnDeactivate = false;
        Level = NSWindowLevel.Floating;

        var scroll = new NSScrollView(new CGRect(0, 48, 820, 472))
        {
            HasVerticalScroller = true,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
        };
        _text = new NSTextView(scroll.Bounds)
        {
            Editable = false,
            Font = NSFont.MonospacedSystemFont(11, NSFontWeight.Regular)!,
            AutoresizingMask = NSViewResizingMask.WidthSizable,
        };
        scroll.DocumentView = _text;
        ContentView!.AddSubview(scroll);
        ContentView.AddSubview(Button("Choose test folder…", 12, chooseFolder));
        ContentView.AddSubview(Button("Copy report", 192, CopyReport));

        Report.Added += () => NSApplication.SharedApplication.BeginInvokeOnMainThread(Render);
        stack.Changed += Render;
        Center();
        Render();
    }

    public override bool CanBecomeKeyWindow => true;

    public void Toggle()
    {
        if (IsVisible) OrderOut(null); else MakeKeyAndOrderFront(null);
    }

    private void Render()
    {
        _text.Value = $"{QueueReport.Render(_stack, QueueScope.Stack)}\n\n---- report ----\n{Report.Text()}";
        _text.ScrollRangeToVisible(new Foundation.NSRange(_text.Value.Length, 0));
    }

    private static void CopyReport()
    {
        var board = NSPasteboard.GeneralPasteboard;
        board.ClearContents();
        board.SetStringForType(Report.Text(), NSPasteboardType.String.GetConstant()!);
    }

    private static NSButton Button(string title, nfloat x, Action action)
    {
        var b = NSButton.CreateButton(title, action);
        b.Frame = new CGRect(x, 10, 170, 28);
        return b;
    }
}
