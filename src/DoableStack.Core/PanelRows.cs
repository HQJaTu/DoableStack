namespace DoableStack.Core;

public enum PanelSection { Now, Next, Stack, Waiting, Inbox }

/// <summary>One line of the panel: a section's header or hint (no <see cref="Item"/>), or a task.</summary>
/// <param name="Level">For a stack task: its level, 0 being Now. Otherwise -1.</param>
public sealed record PanelRow(string Text, PanelSection Section, WorkItem? Item = null, int Level = -1)
{
    /// <summary>The short name shown at the right of a task ("T17"); commands accept it.</summary>
    public string Tag => Item is null ? "" : $"T{Item.Number}";

    /// <summary>A header or a hint: it cannot be selected.</summary>
    public bool Header => Item is null;

    /// <summary>The parts of <see cref="Text"/> that open the task's link when clicked: the address, if the title has it, and
    /// the 🔗 with the space before it. Only an https link has them (SPEC §10.20).</summary>
    public IReadOnlyList<(int Start, int Length)> Links
    {
        get
        {
            if (Item?.SourceLink is not { } url || !LinkDetector.IsHttps(url)) return [];
            var links = new List<(int, int)>();
            var address = Text.IndexOf(url, StringComparison.Ordinal);
            if (address >= 0) links.Add((address, url.Length));
            var mark = Text.LastIndexOf(PanelRows.Mark, StringComparison.Ordinal); // the title can have one of its own
            if (mark > 0) links.Add((mark - 1, PanelRows.Mark.Length + 1));
            return links;
        }
    }
}

/// <summary>What the panel lists, from top to bottom (SPEC §5.4): #1 NOW, #2 NEXT, the rest of the stack, Waiting, Inbox.</summary>
public static class PanelRows
{
    internal const string Mark = "🔗";

    /// <param name="howToAdd">Shown when there is no task at all. It names a button and a shortcut, so it comes from the shell.</param>
    public static IReadOnlyList<PanelRow> Build(WorkStack stack, string howToAdd)
    {
        var rows = new List<PanelRow>();
        AddStack(rows, stack, howToAdd);
        if (stack.Waiting.Count > 0)
        {
            rows.Add(new($"WAITING   {stack.Waiting.Count}", PanelSection.Waiting));
            foreach (var w in stack.Waiting) rows.Add(new($"  ⏸ {w.Title}{LinkMark(w)}  —  {w.WaitingOn}", PanelSection.Waiting, w));
        }
        rows.Add(new($"📥 INBOX   {stack.Inbox.Count}", PanelSection.Inbox));
        // ⬇ = captured as "later" (Claude Code /ds-later)
        foreach (var x in stack.Inbox) rows.Add(new($"  {(x.LowPriority ? "⬇ " : "")}{x.Title}{LinkMark(x)}", PanelSection.Inbox, x));
        return rows;
    }

    /// <summary>The row to select when <paramref name="before"/>, with row <paramref name="at"/> selected, becomes
    /// <paramref name="now"/>; -1 when there is no task. The selection stays with its task. When that is gone, it goes to the next
    /// one below that is still listed, or else above: a jump to the top would let the next key hit a task in Now that nobody chose.</summary>
    public static int KeepSelection(IReadOnlyList<PanelRow> before, int at, IReadOnlyList<PanelRow> now)
    {
        if (at >= 0 && at < before.Count)
            foreach (var item in before.Skip(at).Concat(before.Take(at).Reverse()).Select(r => r.Item).OfType<WorkItem>())
            {
                var same = IndexOf(now, r => r.Item?.Id == item.Id);
                if (same >= 0) return same;
            }
        return IndexOf(now, r => !r.Header);
    }

    private static int IndexOf(IReadOnlyList<PanelRow> rows, Func<PanelRow, bool> match)
    {
        for (int i = 0; i < rows.Count; i++) if (match(rows[i])) return i;
        return -1;
    }

    private static void AddStack(List<PanelRow> rows, WorkStack stack, string howToAdd)
    {
        rows.Add(new($"#1 NOW   {stack.Now.Count}/{WorkStack.MaxPerLevel}", PanelSection.Now));
        if (stack.Levels.Count == 0)
            rows.Add(new($"   ({(stack.Inbox.Count > 0 ? "nothing yet: put an Inbox item here with 1 or 2" : howToAdd)})", PanelSection.Now));
        for (int i = 0; i < stack.Levels.Count; i++) AddLevel(rows, stack.Levels[i], i);
    }

    private static void AddLevel(List<PanelRow> rows, IReadOnlyList<WorkItem> level, int i)
    {
        var section = i switch { 0 => PanelSection.Now, 1 => PanelSection.Next, _ => PanelSection.Stack };
        if (i == 1) rows.Add(new("#2 NEXT", section));
        if (i == 2) rows.Add(new("STACK", section));
        var prefix = (i >= 2 ? $"#{i + 1}  " : "") + (level.Count > 1 ? "┃ " : "  ");
        foreach (var t in level) rows.Add(new($"{prefix}{t.Title}{LinkMark(t)}", section, t, i));
    }

    private static string LinkMark(WorkItem x) => x.SourceLink is null ? "" : $"  {Mark}";
}
