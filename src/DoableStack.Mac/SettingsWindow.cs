using AppKit;
using CoreGraphics;
using DoableStack.Infrastructure;
using Foundation;
using ServiceManagement;

namespace DoableStack.Mac;

/// <summary>Settings (SPEC-macOS §5.6). As usual on a Mac there is nothing to save: every choice counts at once.</summary>
internal sealed class SettingsWindow : NSWindow
{
    private const float TextWidth = 460;
    private readonly StackFolder _folder;
    private readonly NSStackView _content = new();
    private readonly List<(ThemeChoice Choice, NSButton Button)> _themes = [];
    private readonly NSTextField _path = Note("");
    private readonly NSTextField _problem = Note("");
    private readonly NSButton _login;
    private readonly NSTextField _loginNote = Note("");
    private readonly NSButton _loginSettings;
    private readonly NSButton _compact;
    private readonly NSTextField _compactNote = Note("");
    private readonly NSButton _copy;
    private readonly NSButton _erase;

    public SettingsWindow(StackFolder folder) : base(new CGRect(0, 0, TextWidth + 40, 400),
        NSWindowStyle.Titled | NSWindowStyle.Closable, NSBackingStore.Buffered, false)
    {
        _folder = folder;
        Title = "DoableStack Settings";
        ReleaseWhenClosed(false);
        // The app hides itself to give the keys back to the previous one. This window goes only when the user closes it.
        CanHide = false;
        WindowShouldClose = _ => { Finish(); return false; };

        _login = NSButton.CreateCheckbox("Start DoableStack when I log in", SetLogin);
        _loginSettings = NSButton.CreateButton("Open Login Items…", SMAppService.OpenSystemSettingsLoginItems);
        _compact = NSButton.CreateButton("Compact Now", () => _ = CompactNow());
        _copy = NSButton.CreateButton("Copy Command", CopyCommand);
        _erase = NSButton.CreateButton("Delete All My Data…", () => EraseRequested?.Invoke());

        _content.Orientation = NSUserInterfaceLayoutOrientation.Vertical;
        _content.Alignment = NSLayoutAttribute.Leading;
        _content.Spacing = 20;
        _content.EdgeInsets = new NSEdgeInsets(18, 20, 20, 20);

        Section("Appearance", ThemeButtons());
        Section("Folder", _path, _problem, NSButton.CreateButton("Choose Another Folder…", _folder.Choose),
            Note("Your stack is copied to the new folder. If that folder already has a stack, you can open that one instead."));
        Section("Start", _login, _loginNote, _loginSettings);
        Section("Claude Code", Note("Run this once in Terminal. Claude Code can then read your stack and add to it:"), Command(), _copy);
        Section("Compaction", Note($"Removes finished tasks older than {Core.Retention.PurgeAfterDays} days and old log files. It runs by itself once a month."), _compact, _compactNote);
        Section("Your Data", Note("Deletes your stack (every task, note and the archive) and this Mac's settings. DoableStack then quits. Deleting the app does not do this."),
            _erase);
        _content.AddArrangedSubview(Note($"DoableStack {NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")}"));

        ContentView = _content;
        _folder.Changed += () => { _problem.StringValue = ""; ShowState(); };
        _folder.Problem += m => { _problem.StringValue = "⚠️ " + m; ShowState(); };
    }

    /// <summary>The user closed the window.</summary>
    public event Action? Finished;

    public event Action? EraseRequested;

    public void Open()
    {
        _copy.Title = "Copy Command";
        _compactNote.StringValue = "";
        ShowState();
        if (!IsVisible) Center();
        AppDelegate.ComeToFront();
        MakeKeyAndOrderFront(null);
    }

    // The user can have been in System Settings meanwhile.
    public override void BecomeKeyWindow()
    {
        base.BecomeKeyWindow();
        ShowState();
    }

    [Export("cancelOperation:")]
    public void CancelOperation(NSObject? sender) => Finish();

    public override void OrderOut(NSObject? sender)
    {
        base.OrderOut(sender);
        // Read by now: they must not be there again the next time. A problem that comes while the window is closed still is.
        _problem.StringValue = "";
        _loginNote.StringValue = "";
    }

    private void Finish()
    {
        OrderOut(null);
        Finished?.Invoke();
    }

    private void ShowState()
    {
        foreach (var (choice, button) in _themes) button.State = choice == ThemeSetting.Choice ? NSCellStateValue.On : NSCellStateValue.Off;

        _path.StringValue = _folder.State switch
        {
            FolderState.NotChosen => "No folder is chosen yet.",
            FolderState.Opening => $"Opening {_folder.Path}…",
            FolderState.Failed => $"⚠️ {_folder.Error}",
            _ => _folder.Path ?? "",
        };
        _problem.Hidden = _problem.StringValue.Length == 0;

        var login = SMAppService.MainApp.Status;
        _login.State = login is SMAppServiceStatus.Enabled or SMAppServiceStatus.RequiresApproval ? NSCellStateValue.On : NSCellStateValue.Off;
        if (login == SMAppServiceStatus.RequiresApproval) _loginNote.StringValue = "macOS does not allow it yet. Turn DoableStack on under Login Items in System Settings.";
        else if (login == SMAppServiceStatus.Enabled) _loginNote.StringValue = "";
        _loginNote.Hidden = _loginNote.StringValue.Length == 0;
        _loginSettings.Hidden = login != SMAppServiceStatus.RequiresApproval;

        _compactNote.Hidden = _compactNote.StringValue.Length == 0;
        _compact.Enabled = _folder.State == FolderState.Open;
        _erase.Enabled = _folder.State != FolderState.Opening;
        FitContent();
    }

    // Grows and shrinks at the bottom, so that what the user looks at stays in its place.
    private void FitContent()
    {
        var top = Frame.Y + Frame.Height;
        SetContentSize(new CGSize(TextWidth + 40, _content.FittingSize.Height));
        SetFrameOrigin(new CGPoint(Frame.X, top - Frame.Height));
    }

    // App Store rule: never without the user's consent, so it is off until the box is ticked (SPEC-macOS §6).
    private void SetLogin()
    {
        var wanted = _login.State == NSCellStateValue.On;
        NSError? error;
        var done = wanted ? SMAppService.MainApp.Register(out error) : SMAppService.MainApp.Unregister(out error);
        _loginNote.StringValue = done ? "" : $"⚠️ macOS did not change it: {error?.LocalizedDescription ?? "no reason given"}";
        ShowState();
    }

    private async Task CompactNow()
    {
        _compact.Enabled = false;
        _compactNote.StringValue = await _folder.Compact();
        ShowState();
    }

    private void CopyCommand()
    {
        var clipboard = NSPasteboard.GeneralPasteboard;
        clipboard.ClearContents();
        clipboard.SetStringForType(ClaudeCommand, NSPasteboardType.String.GetConstant()!);
        _copy.Title = "Copied";
    }

    // The path is quoted because the app can be in a folder with a space in its name.
    private static string ClaudeCommand =>
        $"claude mcp add --scope user doablestack -- \"{NSBundle.MainBundle.BundlePath}/Contents/Helpers/ds.app/Contents/MacOS/ds\" mcp";

    private NSStackView ThemeButtons()
    {
        foreach (var (choice, label) in new[] { (ThemeChoice.System, "Follow macOS"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark") })
            _themes.Add((choice, NSButton.CreateRadioButton(label, () => { ThemeSetting.Choice = choice; ShowState(); })));
        var row = NSStackView.FromViews([.. _themes.Select(t => t.Button)]);
        row.Spacing = 16;
        return row;
    }

    private static NSTextField Command()
    {
        var text = Note(ClaudeCommand);
        text.Font = NSFont.MonospacedSystemFont(11, NSFontWeight.Regular)!;
        text.TextColor = NSColor.Label;
        return text;
    }

    // A stack of its own: the gap under a section must not go away when the last view in it is hidden.
    private void Section(string title, params NSView[] views)
    {
        var heading = NSTextField.CreateLabel(title);
        heading.Font = NSFont.SystemFontOfSize(13, NSFontWeight.Semibold)!;
        var section = NSStackView.FromViews([heading, .. views]);
        section.Orientation = NSUserInterfaceLayoutOrientation.Vertical;
        section.Alignment = NSLayoutAttribute.Leading;
        section.Spacing = 8;
        _content.AddArrangedSubview(section);
    }

    private static NSTextField Note(string text)
    {
        var note = NSTextField.CreateWrappingLabel(text);
        note.Font = NSFont.SystemFontOfSize(12)!;
        note.TextColor = NSColor.SecondaryLabel;
        note.PreferredMaxLayoutWidth = TextWidth;
        return note;
    }
}
