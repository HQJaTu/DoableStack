using AppKit;
using CoreGraphics;
using DoableStack.Core;
using Foundation;

namespace DoableStack.Mac;

/// <summary>The panel (SPEC §5.4) with the same keys as on Windows, and ⌘ for Ctrl. While no folder is open it says why, and
/// offers to choose one.</summary>
internal sealed class StackPanel : NSPanel
{
    private const string DragType = "com.hqcodeshop.doablestack.task"; // the task's id
    private const string PinnedKey = "pinned";
    private const string Help = "1 Now solo · 2 Now parallel · 3 Next · ⇧3 join Next · 4 Bottom · D done · ⇧D whole level · W wait · ⌫ drop · N or + add · E edit · O open link · ⌥↑↓ move · ⌘Z undo · ⌘, settings · ⌘Q quit · right-click for a menu · Esc close";

    private readonly WorkStack _stack;
    private readonly StackFolder _folder;
    private readonly TaskTable _table;
    private readonly NSScrollView _scroll;
    private readonly NSTextField _status = NSTextField.CreateWrappingLabel(Help);
    private readonly NSStackView _noStack;
    private readonly NSTextField _message = NSTextField.CreateWrappingLabel("");
    private readonly NSButton _retry;
    private readonly NSButton _pin = new();
    private readonly DropMarkView _mark = new();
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
            Delegate = new Rows(this), DataSource = new Tasks(this), DraggingDestinationFeedbackStyle = NSTableViewDraggingDestinationFeedbackStyle.None, Menu = new NSMenu { Delegate = new RowMenu(this) },
        };
        _table.AddColumn(new NSTableColumn("task") { ResizingMask = NSTableColumnResizing.Autoresizing });
        _table.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform;
        _table.RegisterForDraggedTypes([DragType]);
        _table.SetDraggingSourceOperationMask(NSDragOperation.Move, isLocal: true);
        _table.SetDraggingSourceOperationMask(NSDragOperation.None, isLocal: false);
        _table.Activated += (_, _) => OnClick();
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
        _folder.Changed += () => { if (_folder.State == FolderState.Opening) ShowHelp(); Refresh(); };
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

    /// <summary>Shows a problem in place of the help text, until the user closes the panel or a folder opens.</summary>
    public void Tell(string message)
    {
        _told = true;
        _status.Hidden = false;
        _status.StringValue = "⚠️ " + message;
        _status.TextColor = NSColor.Label;
    }

    private void ShowHelp()
    {
        _told = false;
        _status.StringValue = Help;
        _status.TextColor = NSColor.SecondaryLabel;
    }

    // Not when another app comes to the front: the message can be about something to do there.
    private void Finish()
    {
        OrderOut(null);
        ShowHelp();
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
        content.AddSubview(_mark);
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
        var select = PanelRows.KeepSelection(before, at, _rows);
        if (select >= 0) Select(select); else _table.DeselectAll(null);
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
        MakeRoom(_stack.NowParallel(item.Id), item, 0);
        MakeKeyAndOrderFront(null);
    }

    private void JoinNext(WorkItem item)
    {
        MakeRoom(_stack.JoinNext(item.Id), item, 1);
        MakeKeyAndOrderFront(null);
    }

    private void MakeRoom(PlaceResult result, WorkItem item, int level)
    {
        if (result != PlaceResult.LevelFull) return;
        if (level == 0)
        {
            if (Dialogs.Confirm("#1 already has 3 tasks.", "Make this #1 alone? The current three move to #2 together.", "Make It #1")) _stack.NowSolo(item.Id);
        }
        else if (Dialogs.Confirm($"#{level + 1} already has 3 tasks.", "Put this task in its own level just below it?", "Put It Below")) _stack.PlaceBetween(item.Id, level + 1);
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

    // The first click of a double-click counts too, as on Windows. A drag is not a click.
    private void OnClick()
    {
        var row = _table.ClickedRow;
        if (RowAt(row)?.Item is not { } item || NSApplication.SharedApplication.CurrentEvent is not { } click) return;
        if (_table.GetView(0, row, makeIfNecessary: false) is NSTableCellView { TextField: TaskLabel title }
            && title.IsLinkAt(title.ConvertPointFromView(click.LocationInWindow, null))) OpenLink(item);
    }

    // ---- drag and drop (SPEC §4.2, §5.4): PanelDrop has the rules ----

    private PanelDrop? DropAt(INSDraggingInfo info)
    {
        var p = _table.ConvertPointFromView(info.DraggingLocation, null); // the table counts from the top down
        var row = _table.GetRow(p);
        if (row < 0) return _rows.Count > 0 && p.Y > _table.RectForRow(_rows.Count - 1).Bottom ? PanelDrop.At(_rows, _rows.Count, 0) : null;
        var bounds = _table.RectForRow(row);
        return PanelDrop.At(_rows, (int)row, (p.Y - bounds.Top) / bounds.Height);
    }

    // Dragged by its id, because the rows can change under the drag when another device writes.
    private WorkItem? Dragged(INSDraggingInfo info) =>
        Guid.TryParse(info.DraggingPasteboard.GetStringForType(DragType), out var id) ? _rows.FirstOrDefault(r => r.Item?.Id == id)?.Item : null;

    private void ShowMark(PanelDrop? drop)
    {
        if (drop is null) { _mark.Hidden = true; return; }
        CGRect first = _table.RectForRow(drop.First), last = _table.RectForRow(drop.Last);
        var line = drop.Mark != DropMark.Frame;
        var top = drop.Mark switch { DropMark.LineAbove => first.Top - 1, DropMark.LineBelow => last.Bottom - 2, _ => first.Top };
        var rows = new CGRect(0, top, _table.Bounds.Width, line ? 3 : last.Bottom - first.Top);
        _mark.Show(CGRect.Intersect(ContentView!.ConvertRectFromView(rows, _table), _scroll.Frame), line);
    }

    private bool OnDrop(INSDraggingInfo info)
    {
        ShowMark(null);
        if (DropAt(info) is not { } drop || Dragged(info) is not { } item) return false;

        // The highlight goes along with the task, as when it is moved with a key.
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].Item?.Id == item.Id) { Select(i); break; }
        var result = drop.Action == DropAction.Wait ? PlaceResult.Ok : drop.Run(_stack, item.Id);
        // Questions only after macOS has finished the drag.
        if (drop.Action == DropAction.Wait || result == PlaceResult.LevelFull)
            NSTimer.CreateScheduledTimer(0, _ =>
            {
                if (drop.Action == DropAction.Wait) { Wait(item); return; }
                MakeRoom(result, item, drop.Level);
                MakeKeyAndOrderFront(null);
            });
        return true;
    }

    // ---- the parts AppKit asks for ----

    private sealed class TaskTable(StackPanel panel) : NSTableView
    {
        public override void KeyDown(NSEvent theEvent)
        {
            if (!panel.OnKey(theEvent)) base.KeyDown(theEvent);
        }

        public override void DraggingExited(INSDraggingInfo? sender)
        {
            base.DraggingExited(sender);
            panel.ShowMark(null);
        }
    }

    private sealed class Tasks(StackPanel panel) : NSTableViewDataSource
    {
        public override nint GetRowCount(NSTableView tableView) => panel._rows.Count;

        public override INSPasteboardWriting GetPasteboardWriterForRow(NSTableView tableView, nint row)
        {
            if (panel.RowAt(row)?.Item is not { } task) return null!; // a header stays where it is
            var data = new NSPasteboardItem();
            data.SetStringForType(task.Id.ToString(), DragType);
            return data;
        }

        public override NSDragOperation ValidateDrop(NSTableView tableView, INSDraggingInfo info, nint row, NSTableViewDropOperation dropOperation)
        {
            var drop = panel.Dragged(info) is null ? null : panel.DropAt(info);
            panel.ShowMark(drop);
            return drop is null ? NSDragOperation.None : NSDragOperation.Move;
        }

        public override bool AcceptDrop(NSTableView tableView, INSDraggingInfo info, nint row, NSTableViewDropOperation dropOperation) => panel.OnDrop(info);

        // Also when the drag was given up with Esc.
        public override void DraggingSessionEnded(NSTableView tableView, NSDraggingSession draggingSession, CGPoint endedAtScreenPoint, NSDragOperation operation) =>
            panel.ShowMark(null);
    }

    /// <summary>Shows where the dragged task would land. It lies over the list and lets the mouse through.</summary>
    private sealed class DropMarkView : NSView
    {
        private bool _line;

        public DropMarkView() => Hidden = true;

        public void Show(CGRect frame, bool line)
        {
            _line = line;
            Frame = frame;
            Hidden = frame.IsEmpty;
            NeedsDisplay = true;
        }

        public override NSView HitTest(CGPoint aPoint) => null!;

        public override void DrawRect(CGRect dirtyRect)
        {
            var blue = NSColor.ControlAccent;
            (_line ? blue : blue.ColorWithAlphaComponent(0.2f)).SetFill();
            NSBezierPath.FillRect(Bounds);
            if (_line) return;
            blue.SetStroke();
            var frame = NSBezierPath.FromRect(Bounds.Inset(1, 1));
            frame.LineWidth = 2;
            frame.Stroke();
        }
    }

    /// <summary>A task's title. The mouse turns into a hand over its link.</summary>
    private sealed class TaskLabel : NSTextField
    {
        private readonly PanelRow _row;

        public TaskLabel(PanelRow row)
        {
            _row = row;
            StringValue = row.Text;
            Editable = false; Selectable = false; Bordered = false; DrawsBackground = false;
            Font = NSFont.SystemFontOfSize(NSFont.SystemFontSize)!;
        }

        public bool IsLinkAt(CGPoint p) => LinkAreas().Any(a => a.Contains(p));

        public override void ResetCursorRects()
        {
            base.ResetCursorRects();
            foreach (var area in LinkAreas()) AddCursorRect(area, NSCursor.PointingHandCursor);
        }

        // From the width of the text before and in the link. What is cut off with "…" is not there to click.
        private IEnumerable<CGRect> LinkAreas()
        {
            const float padding = 2; // of a label's cell
            foreach (var (start, length) in _row.Links)
            {
                var area = CGRect.Intersect(new CGRect(padding + Width(0, start), 0, Width(start, length), Bounds.Height), Bounds);
                if (!area.IsEmpty) yield return area;
            }
        }

        private double Width(int start, int length) =>
            new NSAttributedString(_row.Text.Substring(start, length), new NSStringAttributes { Font = Font }).Size.Width;
    }

    private sealed class Rows(StackPanel panel) : NSTableViewDelegate
    {
        public override bool ShouldSelectRow(NSTableView tableView, nint row) => panel.RowAt(row)?.Item is not null;

        // The title on the left, cut with "…" so that the task's short number at the right is always in view.
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn? tableColumn, nint row)
        {
            var r = panel._rows[(int)row];
            var title = new TaskLabel(r);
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
