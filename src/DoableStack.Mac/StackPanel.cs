using AppKit;
using CoreGraphics;
using DoableStack.Core;
using Foundation;

namespace DoableStack.Mac;

/// <summary>The panel (SPEC §5.4) with the same keys as on Windows, and ⌘ for Ctrl. While no folder is open it says why, and
/// offers to choose one.</summary>
internal sealed class StackPanel : NSPanel
{
    private const string PinnedKey = "pinned";
    private const string Help = "1 Now solo · 2 Now parallel · 3 Next · ⇧3 join Next · 4 Bottom · D done · ⇧D whole level · W wait · ⌫ drop · N or + add · E edit · O open link · ⌥↑↓ move · ⌘Z undo · ⌘Q quit · right-click for a menu · Esc close";

    private readonly WorkStack _stack;
    private readonly StackFolder _folder;
    private readonly TaskTable _table;
    private readonly NSScrollView _scroll;
    private readonly NSTextField _status = NSTextField.CreateWrappingLabel(Help);
    private readonly NSStackView _noStack;
    private readonly NSTextField _message = NSTextField.CreateWrappingLabel("");
    private readonly NSButton _retry;
    private readonly NSButton _pin = new();
    private IReadOnlyList<PanelRow> _rows = [];
    private bool _told; // _status holds a problem, not the help text

    public StackPanel(WorkStack stack, StackFolder folder) : base(new CGRect(0, 0, 420, 560),
        NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Resizable | NSWindowStyle.Utility, NSBackingStore.Buffered, false)
    {
        _stack = stack; _folder = folder;
        Title = "DoableStack";
        MinSize = new CGSize(300, 260);
        Level = NSWindowLevel.Floating;
        HidesOnDeactivate = false; // AppDelegate puts it away, or it would come back by itself with the app
        CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary;

        _table = new TaskTable(this)
        {
            HeaderView = null, RowHeight = 24, IntercellSpacing = new CGSize(0, 0), Style = NSTableViewStyle.FullWidth,
            AllowsEmptySelection = true, AllowsMultipleSelection = false, BackgroundColor = NSColor.Clear,
            Delegate = new Rows(this), DataSource = new Count(this), Menu = new NSMenu { Delegate = new RowMenu(this) },
        };
        _table.AddColumn(new NSTableColumn("task") { ResizingMask = NSTableColumnResizing.Autoresizing });
        _table.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform;
        _table.DoubleClick += (_, _) => { if (RowAt(_table.ClickedRow)?.Item is { } item) Edit(item); };
        _scroll = new NSScrollView { DocumentView = _table, HasVerticalScroller = true, DrawsBackground = false };

        _status.Font = NSFont.SystemFontOfSize(10)!;
        _status.TextColor = NSColor.SecondaryLabel;

        _retry = NSButton.CreateButton("Try Again", _folder.Reopen);
        _noStack = NSStackView.FromViews([_message, NSButton.CreateButton("Choose Folder…", _folder.Choose), _retry]);
        _noStack.Orientation = NSUserInterfaceLayoutOrientation.Vertical;
        _noStack.Spacing = 12;

        WindowShouldClose = _ => { Finish(); return false; }; // the close button only puts the panel away

        _pin.Title = "";
        _pin.Bordered = false;
        _pin.ImagePosition = NSCellImagePosition.ImageOnly;
        _pin.RefusesFirstResponder = true; // the list keeps the keys
        _pin.Activated += (_, _) => Pinned = !Pinned;
        _pin.SetFrameSize(new CGSize(32, 22));
        AddTitlebarAccessoryViewController(new NSTitlebarAccessoryViewController { View = _pin, LayoutAttribute = NSLayoutAttribute.Trailing });
        ShowPin();

        Layout();
        _stack.Changed += Refresh;
        _folder.Changed += Refresh;
        Refresh();

        if (!SetFrameUsingName("panel")) PlaceTopRight();
        FrameAutosaveName = "panel";
    }

    /// <summary>The user asked for the New task box.</summary>
    public event Action? AddRequested;

    /// <summary>The user closed the panel, as opposed to another app coming to the front.</summary>
    public event Action? Finished;

    public override bool CanBecomeKeyWindow => true;

    /// <summary>Stays open when the user clicks elsewhere (SPEC §5.4). Esc, the shortcut and the close button still close it.</summary>
    public bool Pinned
    {
        get => NSUserDefaults.StandardUserDefaults.BoolForKey(PinnedKey);
        private set
        {
            NSUserDefaults.StandardUserDefaults.SetBool(value, PinnedKey);
            ShowPin();
        }
    }

    private void ShowPin()
    {
        // The app hides itself to give the keys back to the previous one, and would take a pinned panel along.
        CanHide = !Pinned;
        // The colour is part of the image: in the title bar macOS draws the button in black whatever its ContentTintColor.
        _pin.Image = NSImage.GetSystemSymbol(Pinned ? "pin.fill" : "pin", "Pin")?
            .GetImage(NSImageSymbolConfiguration.Create(Pinned ? NSColor.ControlAccent : NSColor.SecondaryLabel));
        _pin.ToolTip = Pinned ? "Pinned: the panel stays open when you click elsewhere" : "Pin: keep the panel open when you click elsewhere";
    }

    public void Toggle()
    {
        if (IsVisible && IsKeyWindow) Finish(); else Open();
    }

    public void Open()
    {
        AppDelegate.ComeToFront();
        MakeKeyAndOrderFront(null);
        MakeFirstResponder(_table);
    }

    /// <summary>Shows a problem in place of the help text, until the next one.</summary>
    public void Tell(string message)
    {
        _told = true;
        _status.Hidden = false;
        _status.StringValue = "⚠️ " + message;
        _status.TextColor = NSColor.Label;
    }

    private void Finish()
    {
        OrderOut(null);
        Finished?.Invoke();
    }

    // Esc while there is no list to take it. The binding has no method for it to override.
    [Export("cancelOperation:")]
    public void CancelOperation(NSObject? sender) => Finish();

    private void Layout()
    {
        var content = ContentView!;
        foreach (var view in new NSView[] { _scroll, _status, _noStack })
        {
            view.TranslatesAutoresizingMaskIntoConstraints = false;
            content.AddSubview(view);
        }
        _status.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal); // wrap, do not widen the panel
        NSLayoutConstraint.ActivateConstraints([
            _scroll.TopAnchor.ConstraintEqualTo(content.TopAnchor),
            _scroll.LeadingAnchor.ConstraintEqualTo(content.LeadingAnchor),
            _scroll.TrailingAnchor.ConstraintEqualTo(content.TrailingAnchor),
            _scroll.BottomAnchor.ConstraintEqualTo(_status.TopAnchor, -6),
            _status.LeadingAnchor.ConstraintEqualTo(content.LeadingAnchor, 10),
            _status.TrailingAnchor.ConstraintEqualTo(content.TrailingAnchor, -10),
            _status.BottomAnchor.ConstraintEqualTo(content.BottomAnchor, -8),
            _noStack.CenterYAnchor.ConstraintEqualTo(content.CenterYAnchor),
            _noStack.LeadingAnchor.ConstraintEqualTo(content.LeadingAnchor, 24),
            _noStack.TrailingAnchor.ConstraintEqualTo(content.TrailingAnchor, -24),
        ]);
    }

    private void PlaceTopRight()
    {
        if (NSScreen.MainScreen?.VisibleFrame is { } screen) SetFrameTopLeftPoint(new CGPoint(screen.Right - Frame.Width - 12, screen.Bottom - 8));
    }

    private void Refresh()
    {
        var open = _folder.State == FolderState.Open;
        _scroll.Hidden = !open;
        _status.Hidden = !open && !_told; // the help is about the list, but a problem must be seen without one too
        _noStack.Hidden = open;
        _retry.Hidden = _folder.State != FolderState.Failed;
        var refused = _folder.Error is { } error ? $"⚠️ {error}\n\n" : "";
        _message.StringValue = _folder.State switch
        {
            FolderState.NotChosen => refused + "Choose the folder for your stack.\n\nPut it in iCloud Drive or OneDrive to share the stack with your other computers.",
            FolderState.Opening => refused + $"Opening {_folder.Path}…\n\nmacOS may ask for access to the folder. Files that are only in the cloud are downloaded first.",
            FolderState.Failed => _folder.Error ?? "The folder could not be opened.",
            _ => "",
        };

        var before = _rows;
        var at = (int)_table.SelectedRow;
        _rows = open ? PanelRows.Build(_stack, $"empty: press N, or {Shortcut.NewTask.Label} anywhere") : [];
        _table.ReloadData();
        var select = Nearest(before, at);
        if (select < 0) select = IndexOf(r => r.Item is not null);
        if (select >= 0) Select(select); else _table.DeselectAll(null);
    }

    // The selection stays with its task. When that is gone, it goes to the next one below that is still listed, or else above:
    // a jump to the top would let the next key hit a task in Now that nobody chose.
    private int Nearest(IReadOnlyList<PanelRow> before, int at)
    {
        if (at < 0 || at >= before.Count) return -1;
        foreach (var row in before.Skip(at).Concat(before.Take(at).Reverse()))
        {
            var now = row.Item is { } item ? IndexOf(r => r.Item?.Id == item.Id) : -1;
            if (now >= 0) return now;
        }
        return -1;
    }

    private int IndexOf(Func<PanelRow, bool> match)
    {
        for (int i = 0; i < _rows.Count; i++) if (match(_rows[i])) return i;
        return -1;
    }

    private PanelRow? RowAt(nint i) => i >= 0 && i < _rows.Count ? _rows[(int)i] : null;

    private void Select(int row)
    {
        _table.SelectRow(row, byExtendingSelection: false);
        _table.ScrollRowToVisible(row);
    }

    private void Step(int direction)
    {
        for (int i = (int)_table.SelectedRow + direction; i >= 0 && i < _rows.Count; i += direction)
            if (_rows[i].Item is not null) { Select(i); return; }
    }

    // ---- what the keys and the right-click menu do ----

    // Before the menu bar's own shortcuts, whose Undo is for text.
    public override bool PerformKeyEquivalent(NSEvent theEvent)
    {
        if (Modifiers(theEvent) != NSEventModifierMask.CommandKeyMask || theEvent.CharactersIgnoringModifiers != "z") return base.PerformKeyEquivalent(theEvent);
        _stack.Undo();
        return true;
    }

    private static NSEventModifierMask Modifiers(NSEvent e) => e.ModifierFlags &
        (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask | NSEventModifierMask.AlternateKeyMask | NSEventModifierMask.ShiftKeyMask);

    private bool OnKey(NSEvent e)
    {
        const ushort escape = 53, up = 126, down = 125;
        var modifiers = Modifiers(e);
        if (e.KeyCode == escape) { Finish(); return true; }
        if (_folder.State != FolderState.Open) return false;

        var row = RowAt(_table.SelectedRow);
        if (e.KeyCode is up or down)
        {
            var direction = e.KeyCode == up ? -1 : 1;
            if (modifiers == NSEventModifierMask.AlternateKeyMask) { if (row?.Item is { } moved) _stack.Move(moved.Id, direction); }
            else Step(direction);
            return true;
        }
        var shift = modifiers == NSEventModifierMask.ShiftKeyMask;
        if (modifiers != 0 && !shift) return false;
        if (e.CharactersIgnoringModifiers?.ToLowerInvariant() is "n" or "+") { AddRequested?.Invoke(); return true; }
        return row?.Item is { } item && OnTaskKey(e, shift, row, item);
    }

    private bool OnTaskKey(NSEvent e, bool shift, PanelRow row, WorkItem item)
    {
        const ushort one = 18, two = 19, three = 20, four = 21, backspace = 51, delete = 117; // places on the keyboard
        switch (e.KeyCode)
        {
            case one: NowSolo(item); return true;
            case two: NowParallel(item); return true;
            case three when shift: JoinNext(item); return true;
            case three: _stack.NextUp(item.Id); return true;
            case four: _stack.Bottom(item.Id); return true;
            case backspace or delete: _stack.Drop(item.Id); return true;
        }
        switch (e.CharactersIgnoringModifiers?.ToLowerInvariant())
        {
            case "d" when shift && row.Level >= 0: _stack.DoneLevel(row.Level); return true;
            case "d": _stack.Done(item.Id); return true;
            case "w": Wait(item); return true;
            case "e": Edit(item); return true;
            case "o": OpenLink(item); return true;
            default: return false;
        }
    }

    private void NowSolo(WorkItem item) => _stack.NowSolo(item.Id);

    // The hard limit (SPEC §4.3): offer the recommended action instead of refusing silently.
    private void NowParallel(WorkItem item)
    {
        if (_stack.NowParallel(item.Id) == PlaceResult.LevelFull &&
            Dialogs.Confirm("#1 already has 3 tasks.", "Make this #1 alone? The current three move to #2 together.", "Make It #1")) _stack.NowSolo(item.Id);
        MakeKeyAndOrderFront(null);
    }

    private void JoinNext(WorkItem item)
    {
        if (_stack.JoinNext(item.Id) == PlaceResult.LevelFull &&
            Dialogs.Confirm("#2 already has 3 tasks.", "Put this task in its own level just below it?", "Put It Below")) _stack.PlaceBetween(item.Id, 2);
        MakeKeyAndOrderFront(null);
    }

    private void Wait(WorkItem item)
    {
        if (Dialogs.Ask("Waiting on whom?") is { } who && who.Trim().Length > 0) _stack.Wait(item.Id, who.Trim());
        MakeKeyAndOrderFront(null);
    }

    private void Edit(WorkItem item)
    {
        if (Dialogs.Ask("Edit task", item.Title) is { } title) _stack.Edit(item.Id, title); // the model refuses an empty title
        MakeKeyAndOrderFront(null);
    }

    // Only https links are ever opened (SPEC §10.20).
    private static void OpenLink(WorkItem item)
    {
        if (LinkDetector.IsHttps(item.SourceLink) && NSUrl.FromString(item.SourceLink!) is { } url) NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    // ---- the parts AppKit asks for ----

    private sealed class TaskTable(StackPanel panel) : NSTableView
    {
        public override void KeyDown(NSEvent theEvent)
        {
            if (!panel.OnKey(theEvent)) base.KeyDown(theEvent);
        }
    }

    private sealed class Count(StackPanel panel) : NSTableViewDataSource
    {
        public override nint GetRowCount(NSTableView tableView) => panel._rows.Count;
    }

    private sealed class Rows(StackPanel panel) : NSTableViewDelegate
    {
        public override bool ShouldSelectRow(NSTableView tableView, nint row) => panel.RowAt(row)?.Item is not null;

        // The title on the left, cut with "…" so that the task's short number at the right is always in view.
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn? tableColumn, nint row)
        {
            var r = panel._rows[(int)row];
            var title = NSTextField.CreateLabel(r.Text);
            title.LineBreakMode = NSLineBreakMode.TruncatingTail;
            title.ToolTip = r.Text;
            title.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
            var tag = NSTextField.CreateLabel(r.Tag);
            tag.Font = NSFont.SystemFontOfSize(11)!;
            tag.TextColor = NSColor.SecondaryLabel;
            if (r.Item is null)
            {
                title.Font = NSFont.SystemFontOfSize(12, NSFontWeight.Semibold)!;
                title.TextColor = NSColor.SecondaryLabel;
            }
            var cell = new NSTableCellView { TextField = title };
            foreach (var view in new[] { title, tag }) { view.TranslatesAutoresizingMaskIntoConstraints = false; cell.AddSubview(view); }
            NSLayoutConstraint.ActivateConstraints([
                title.LeadingAnchor.ConstraintEqualTo(cell.LeadingAnchor, 6),
                title.CenterYAnchor.ConstraintEqualTo(cell.CenterYAnchor),
                tag.LeadingAnchor.ConstraintGreaterThanOrEqualTo(title.TrailingAnchor, 8),
                tag.TrailingAnchor.ConstraintEqualTo(cell.TrailingAnchor, -6),
                tag.CenterYAnchor.ConstraintEqualTo(cell.CenterYAnchor),
            ]);
            return cell;
        }
    }

    // Every entry has a key too, shown beside it. Right-clicking a task selects it first.
    private sealed class RowMenu(StackPanel panel) : NSMenuDelegate
    {
        public override void MenuWillHighlightItem(NSMenu menu, NSMenuItem? item) { }

        public override void NeedsUpdate(NSMenu menu)
        {
            menu.RemoveAllItems();
            menu.AutoEnablesItems = false;
            void Add(string title, Action run, bool enabled = true) => menu.AddItem(new NSMenuItem(title, (_, _) => run()) { Enabled = enabled });

            var stack = panel._stack;
            if (panel.RowAt(panel._table.ClickedRow) is { Item: { } item } row)
            {
                panel._table.SelectRow(panel._table.ClickedRow, byExtendingSelection: false);
                Add("Now, alone  (1)", () => panel.NowSolo(item));
                Add("Now, in parallel  (2)", () => panel.NowParallel(item));
                Add("Next  (3)", () => stack.NextUp(item.Id));
                Add("Join Next  (⇧3)", () => panel.JoinNext(item));
                Add("Bottom of the stack  (4)", () => stack.Bottom(item.Id));
                menu.AddItem(NSMenuItem.SeparatorItem);
                Add("Done  (D)", () => stack.Done(item.Id));
                Add("Done, whole level  (⇧D)", () => stack.DoneLevel(row.Level), row.Level >= 0);
                Add("Waiting on…  (W)", () => panel.Wait(item));
                Add("Drop  (⌫)", () => stack.Drop(item.Id));
                menu.AddItem(NSMenuItem.SeparatorItem);
                Add("Edit…  (E)", () => panel.Edit(item));
                Add("Open link  (O)", () => OpenLink(item), LinkDetector.IsHttps(item.SourceLink));
                Add("Move up  (⌥↑)", () => stack.Move(item.Id, -1));
                Add("Move down  (⌥↓)", () => stack.Move(item.Id, 1));
                menu.AddItem(NSMenuItem.SeparatorItem);
            }
            Add("New task…  (N)", () => panel.AddRequested?.Invoke());
            Add("Undo  (⌘Z)", () => stack.Undo(), stack.CanUndo);
            Add(panel.Pinned ? "Unpin the panel" : "Pin: keep the panel open", () => panel.Pinned = !panel.Pinned);
        }
    }
}
