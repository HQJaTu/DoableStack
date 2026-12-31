using AppKit;
using DoableStack.Core;
using DoableStack.Infrastructure;
using Foundation;
using ObjCRuntime;
using ServiceManagement;

namespace DoableStack.Mac;

/// <summary>Owns the menu bar icon, the global shortcuts and the two windows (SPEC-macOS §5.2).</summary>
internal sealed class AppDelegate : NSApplicationDelegate
{
    private readonly WorkStack _stack = new();
    private StackFolder _folder = null!;
    private AgentDoor _door = null!;
    private StackPanel _panel = null!;
    private NewTaskWindow _newTask = null!;
    private SettingsWindow _settings = null!;
    private NSStatusItem _icon = null!;
    private NSMenu _menu = null!;
    private NSImage? _logo;
    private bool _problem;
    private bool _justOpened;
    private bool _backToPanel; // New task was opened from the panel, so the panel gets the keys back
    private bool _settingsFromPanel; // the same for Settings

    public override void DidFinishLaunching(NSNotification notification)
    {
        ThemeSetting.Apply();
        _folder = new StackFolder(_stack);
        _door = new AgentDoor(_stack, _folder);
        _panel = new StackPanel(_stack, _folder);
        _newTask = new NewTaskWindow(_stack);
        _settings = new SettingsWindow(_folder);
        _settings.Finished += OnSettingsFinished;
        _settings.EraseRequested += () => _ = EraseAllData();
        // The panel floats above ordinary windows, but a pinned one must not cover Settings while the user is in it.
        _settings.DidBecomeKey += (_, _) => { _panel.Level = NSWindowLevel.Normal; _settings.OrderFront(null); };
        _settings.DidResignKey += (_, _) => _panel.Level = NSWindowLevel.Floating;
        _panel.AddRequested += AddTask;
        _panel.Finished += GiveFocusBack;
        _newTask.Finished += OnNewTaskFinished;
        _newTask.CommandEntered += OnCommand;
        _folder.Problem += Tell;
        _door.Problem += Tell;

        MenuBarIcon();
        MainMenu();
        Register(Shortcut.NewTask, "New task", AddTask);
        Register(Shortcut.ShowStack, "Open stack", TogglePanel);

        _stack.Changed += ShowState;
        _folder.Changed += ShowState;
        _folder.Changed += KeepPanelInView;
        _folder.Changed += _door.Follow;
        // A task added while no stack is open would be lost. What is typed stays in the box.
        _folder.Changed += () => { if (_folder.State != FolderState.Open) _newTask.OrderOut(null); };
        _folder.Reopen();
        // The stack on screen shows the user that the app runs: the menu bar can hide the icon (SPEC §10.34). At login the
        // app starts quietly, unless there is still a folder to choose.
        if (!StartedAtLogin() || _folder.State == FolderState.NotChosen) _panel.Open();
    }

    // macOS says so in the event that launched the app, which is there only during DidFinishLaunching. The binding has no
    // names for the two codes: keyAEPropData and keyAELaunchedAsLogInItem.
    private static bool StartedAtLogin()
    {
        const uint propData = 0x70726474; // 'prdt'
        const uint launchedAsLogInItem = 0x6C676974; // 'lgit'
        var launch = NSAppleEventManager.SharedAppleEventManager.CurrentAppleEvent;
        return launch?.EventID == AEEventID.OpenApplication && launch.ParamDescriptorForKeyword(propData)?.EnumCodeValue() == launchedAsLogInItem;
    }

    public override void WillTerminate(NSNotification notification)
    {
        _door.Dispose();
        _folder.Close();
    }

    // Opened again from Finder or Launchpad: the way in when the menu bar hides the icon.
    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
    {
        _panel.Open();
        return false;
    }

    // A click into another app puts both windows away, except a pinned panel. A New task draft stays in its box. Until a stack is
    // open the panel stays: it is all a new user has to go by, and macOS itself may be asking for access.
    public override void DidResignActive(NSNotification notification)
    {
        if (Dialogs.IsOpen || _justOpened || _folder.State != FolderState.Open) return;
        if (!_panel.Pinned) _panel.OrderOut(null);
        _newTask.OrderOut(null);
    }

    // The user watches the panel while a folder opens. When macOS closes its question about access, it moves the focus for a
    // moment, which looks like a click into another app and would put the panel away just when the stack appears in it.
    private void KeepPanelInView()
    {
        if (_folder.State != FolderState.Open || !_panel.IsVisible) return;
        _justOpened = true;
        NSTimer.CreateScheduledTimer(1, _ =>
        {
            _justOpened = false;
            if (_panel.IsVisible && !_settings.IsVisible) _panel.Open(); // not closed by the user meanwhile
        });
    }

    // Without an open folder a new task would be lost, so the panel says what is missing instead.
    private void AddTask()
    {
        if (_folder.State != FolderState.Open) { _panel.Open(); return; }
        if (!_newTask.IsVisible) _backToPanel = _panel.IsKeyWindow;
        _newTask.Open();
    }

    private void OnNewTaskFinished()
    {
        // A pinned panel can be in view while the user works in another app: then that app gets the keys back.
        if (_backToPanel && _panel.IsVisible) _panel.Open(); else GiveFocusBack();
    }

    // Not over a question that waits for its answer.
    private void OpenSettings()
    {
        if (NSApplication.SharedApplication.ModalWindow is not null) return;
        if (!_settings.IsVisible) _settingsFromPanel = _panel.IsKeyWindow;
        _settings.Open();
    }

    private void OnSettingsFinished()
    {
        if (_settingsFromPanel && _panel.IsVisible) _panel.Open(); else GiveFocusBack();
    }

    // PRIVACY.md §8: everything DoableStack keeps, in the folder and on this Mac.
    private async Task EraseAllData()
    {
        if (_folder.Busy) return;
        var (state, path) = (_folder.State, _folder.Path);
        var where = state switch
        {
            FolderState.Open => $"Every task, note and the archive in\n{_folder.Path}\nand this Mac's DoableStack settings are deleted permanently. Undo cannot bring them back.\n\n{StackFolder.SyncWarning}",
            FolderState.Failed => "Only this Mac's DoableStack settings are deleted, because the folder with your stack cannot be opened. The stack stays there.",
            _ => "No folder is open, so only this Mac's DoableStack settings are deleted.",
        };
        if (!Dialogs.ConfirmDelete("Delete all your DoableStack data?", $"{where}\n\nDoableStack quits when it is done.", "Delete All My Data")) return;
        // The app goes on behind the question, and what is deleted must be what the user was asked about.
        if (_folder.Busy || _folder.State != state || _folder.Path != path) return;

        List<string> problems = [];
        try
        {
            problems.AddRange((await _folder.Erase()).Problems);
            _door.Dispose();
            var spool = GroupContainer.Find().Spool; // tasks from ds that no stack has taken yet
            if (Directory.Exists(spool)) Directory.Delete(spool, recursive: true);
        }
        catch (Exception ex) { problems.Add(ex.Message); } // the rest is still to be deleted
        if (SMAppService.MainApp.Status is SMAppServiceStatus.Enabled or SMAppServiceStatus.RequiresApproval
            && !SMAppService.MainApp.Unregister(out var error)) problems.Add($"Start at login: {error?.LocalizedDescription}");
        NSUserDefaults.StandardUserDefaults.RemovePersistentDomain(NSBundle.MainBundle.BundleIdentifier!);

        if (problems.Count == 0) Dialogs.Tell("Your DoableStack data was deleted.", "DoableStack now quits.");
        else Dialogs.Tell("Not everything was deleted.", $"{StackFolder.DeleteByHand(new EraseResult(problems))}\n\nDoableStack now quits.");
        NSApplication.SharedApplication.Terminate(this);
    }

    // Only ever after a key or click of the user. The newer Activate() is a request that macOS refuses after a click on the menu
    // bar icon: the panel was in view, but the keys still went to the other app.
#pragma warning disable CA1422 // obsolete since macOS 14, but there is no other way that works here (tried on 27.3)
    public static void ComeToFront()
    {
        var app = NSApplication.SharedApplication;
        // macOS would bring Settings along from behind the other app, but it is there only when the user asks for it.
        if (!app.Active) foreach (var settings in app.DangerousWindows.OfType<SettingsWindow>()) settings.OrderOut(null);
        app.ActivateIgnoringOtherApps(true);
    }
#pragma warning restore CA1422

    // Hiding the app makes macOS activate the previous one and give its window the keys.
    private void GiveFocusBack() => NSApplication.SharedApplication.Hide(this);

    private void TogglePanel()
    {
        _panel.Toggle();
        _problem = false;
        ShowState();
    }

    private void OnCommand(AppCommand command)
    {
        if (command == AppCommand.Exit) NSApplication.SharedApplication.Terminate(this);
        else if (command == AppCommand.Restart) _folder.Reopen(); // the sandbox does not let an app start itself again
        else if (command == AppCommand.Compact) _ = CompactAndTell();
    }

    private async Task CompactAndTell() => Tell(await _folder.Compact());

    // Shown in the panel; the icon says that there is something to read, without taking the keys from another app.
    private void Tell(string message)
    {
        _panel.Tell(message);
        _problem = true;
        ShowState();
    }

    private void Register(Shortcut shortcut, string what, Action action)
    {
        var status = HotKeys.Register(shortcut, action);
        if (status != 0) Tell($"The shortcut {shortcut.Label} ({what}) could not be registered (error {status}). Use the menu bar icon.");
    }

    // Left-click opens the panel, right-click the menu.
    private void MenuBarIcon()
    {
        _logo = NSImage.ImageNamed("MenuBarIcon");
        if (_logo is not null) { _logo.Template = true; _logo.AccessibilityDescription = "DoableStack"; } // macOS colours a template for light and dark
        _icon = NSStatusBar.SystemStatusBar.CreateStatusItem(NSStatusItemLength.Square);
        // AppKit takes a mask here, but the binding types it as NSEventType: LeftMouseUp | RightMouseUp as types is 6, which
        // as a mask means left down and left up, so a left-click fired twice and a right-click never.
        _icon.Button!.SendActionOn((NSEventType)(ulong)(NSEventMask.LeftMouseUp | NSEventMask.RightMouseUp));
        _icon.Button.Activated += (_, _) => OnIconClick();
        _menu = new NSMenu();
        _menu.AddItem(new NSMenuItem($"New task  ({Shortcut.NewTask.Label})", (_, _) => AddTask()));
        _menu.AddItem(new NSMenuItem($"Open stack  ({Shortcut.ShowStack.Label})", (_, _) => _panel.Open()));
        _menu.AddItem(NSMenuItem.SeparatorItem);
        _menu.AddItem(new NSMenuItem("Choose folder…", (_, _) => { _panel.Open(); _folder.Choose(); }));
        _menu.AddItem(new NSMenuItem("Settings…", (_, _) => OpenSettings()));
        _menu.AddItem(new NSMenuItem("Quit DoableStack", (_, _) => NSApplication.SharedApplication.Terminate(this)));
        ShowState();
    }

    private void OnIconClick()
    {
        if (NSApplication.SharedApplication.CurrentEvent?.Type != NSEventType.RightMouseUp) { TogglePanel(); return; }
        // A menu set for good would take the left-click too, so it is there only while it is open.
        _icon.Menu = _menu;
        _icon.Button!.PerformClick(this);
        _icon.Menu = null;
    }

    private void ShowState()
    {
        var wrong = _problem || _folder.State == FolderState.Failed;
        _icon.Button!.Image = wrong ? NSImage.GetSystemSymbol("exclamationmark.triangle", "DoableStack: problem") : _logo;
        var now = _stack.Now.Count > 0 ? $"\nNow: {string.Join(" · ", _stack.Now.Select(x => x.Title))}" : "";
        var inbox = _stack.Inbox.Count > 0 ? $"\n{_stack.Inbox.Count} in Inbox" : "";
        _icon.Button.ToolTip = $"DoableStack{now}{inbox}";
    }

    // An app without a Dock icon shows no menu, but ⌘V, ⌘Q and the rest work only through one.
    private void MainMenu()
    {
        var app = new NSMenu();
        app.AddItem(new NSMenuItem("Settings…", (_, _) => OpenSettings()) { KeyEquivalent = "," });
        app.AddItem(new NSMenuItem("Close", new Selector("performClose:"), "w"));
        app.AddItem(new NSMenuItem("Quit DoableStack", new Selector("terminate:"), "q"));
        var edit = new NSMenu("Edit");
        foreach (var (title, action, key) in new[] { ("Undo", "undo:", "z"), ("Cut", "cut:", "x"), ("Copy", "copy:", "c"), ("Paste", "paste:", "v"), ("Select All", "selectAll:", "a") })
            edit.AddItem(new NSMenuItem(title, new Selector(action), key));
        var main = new NSMenu();
        main.AddItem(new NSMenuItem { Submenu = app });
        main.AddItem(new NSMenuItem("Edit") { Submenu = edit });
        NSApplication.SharedApplication.MainMenu = main;
    }
}
