using System.Text;
using AppKit;
using DoableStack.Core;
using DoableStack.Infrastructure.Agent;
using Foundation;

namespace DoableStack.Poc;

internal sealed class AppDelegate : NSApplicationDelegate
{
    private readonly WorkStack _stack = new();
    private NSStatusItem _icon = null!;
    private NSMenu _menu = null!;
    private CapturePopup _capture = null!;
    private ReportWindow _window = null!;
    private TestFolder _folder = null!;
    private AgentPipeServer? _agent;

    public override void DidFinishLaunching(NSNotification notification)
    {
        _folder = new TestFolder(_stack);
        _window = new ReportWindow(_stack, _folder.Choose);
        _capture = new CapturePopup(title => Report.Ok($"Captured as T{_stack.Capture(title).Number}"));
        EditMenu();
        StatusIcon();
        Shortcuts();
        _folder.Reopen();
        ListenForDs();
        _window.Toggle();
    }

    public override void WillTerminate(NSNotification notification)
    {
        _agent?.Dispose();
        _folder.Close();
    }

    // Left-click opens the panel, right-click the menu (SPEC-macOS §5.2).
    private void StatusIcon()
    {
        _icon = NSStatusBar.SystemStatusBar.CreateStatusItem(NSStatusItemLength.Variable);
        _icon.Button!.Title = "DS";
        // AppKit takes a mask here, but the binding types it as NSEventType: LeftMouseUp | RightMouseUp as types is 6, which
        // as a mask means left down and left up, so a left-click fired twice and a right-click never.
        _icon.Button.SendActionOn((NSEventType)(ulong)(NSEventMask.LeftMouseUp | NSEventMask.RightMouseUp));
        _icon.Button.Activated += (_, _) => OnIconClick();
        _menu = new NSMenu();
        _menu.AddItem(new NSMenuItem("New task", (_, _) => _capture.Open()));
        _menu.AddItem(new NSMenuItem("Choose test folder…", (_, _) => _folder.Choose()));
        _menu.AddItem(NSMenuItem.SeparatorItem);
        _menu.AddItem(new NSMenuItem("Quit", (_, _) => NSApplication.SharedApplication.Terminate(this)));
        Report.Ok("Menu bar item created: left-click and right-click it");
    }

    private void OnIconClick()
    {
        var right = NSApplication.SharedApplication.CurrentEvent?.Type == NSEventType.RightMouseUp;
        Report.Ok(right ? "Right-click on the menu bar item" : "Left-click on the menu bar item");
        if (!right) { _window.Toggle(); return; }
        // A menu set for good would take the left-click too, so it is there only while it is open.
        _icon.Menu = _menu;
        _icon.Button!.PerformClick(this);
        _icon.Menu = null;
    }

    private void Shortcuts()
    {
        const uint mods = HotKeys.Control | HotKeys.Option | HotKeys.Command;
        Tell("⌃⌥⌘N (new task)", HotKeys.Register(HotKeys.KeyN, mods, () => _capture.Open()));
        Tell("⌃⌥⌘S (stack)", HotKeys.Register(HotKeys.KeyS, mods, () => { Report.Ok("Shortcut ⌃⌥⌘S arrived"); _window.Toggle(); }));

        static void Tell(string name, int status)
        {
            if (status == 0) Report.Ok($"Shortcut {name} registered"); else Report.Fail($"Shortcut {name}: OSStatus {status}");
        }
    }

    private void ListenForDs()
    {
        try
        {
            var group = GroupContainer.Find();
            var socket = GroupContainer.SocketPath(group);
            var length = Encoding.UTF8.GetByteCount(socket);
            var line = $"Socket path: {length} of {GroupContainer.MaxSocketPath} bytes: {socket}";
            if (length <= GroupContainer.MaxSocketPath) Report.Ok(line); else Report.Fail(line);

            var spooled = new Spool(GroupContainer.SpoolFolder(group)).Drain(r => AgentActions.Handle(_stack, AgentRequest.ForAdd(r)).Ok);
            if (spooled > 0) Report.Ok($"{spooled} task(s) taken from the spool that ds left while the app was not running");

            _agent = new AgentPipeServer(OnRequest, socket);
            NSTimer.CreateScheduledTimer(1, _ =>
            {
                if (File.Exists(socket)) Report.Ok("Listening for ds"); else Report.Fail("The socket for ds was not created");
            });
        }
        catch (Exception ex) { Report.Fail($"App group: {ex.Message}"); }
    }

    private AgentReply OnRequest(AgentRequest request)
    {
        AgentReply reply = new(false, "No answer.");
        InvokeOnMainThread(() => reply = AgentActions.Handle(_stack, request));
        Report.Ok($"ds asked: {request.Op}");
        return reply;
    }

    // An app without a Dock icon shows no menu, but ⌘V and the rest reach a text field only through one.
    private static void EditMenu()
    {
        var edit = new NSMenu("Edit");
        foreach (var (title, action, key) in new[] { ("Cut", "cut:", "x"), ("Copy", "copy:", "c"), ("Paste", "paste:", "v"), ("Select All", "selectAll:", "a") })
            edit.AddItem(new NSMenuItem(title, new ObjCRuntime.Selector(action), key));
        var main = new NSMenu();
        main.AddItem(new NSMenuItem());
        main.AddItem(new NSMenuItem("Edit") { Submenu = edit });
        NSApplication.SharedApplication.MainMenu = main;
    }
}
