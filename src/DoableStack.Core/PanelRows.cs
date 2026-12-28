namespace DoableStack.Core;

public enum PanelSection { Now, Next, Stack, Waiting, Inbox }

/// <summary>One line of the panel: a section's header or hint (no <see cref="Item"/>), or a task.</summary>
/// <param name="Level">For a stack task: its level, 0 being Now. Otherwise -1.</param>
public sealed record PanelRow(string Text, PanelSection Section, WorkItem? Item = null, int Level = -1)
{
    /// <summary>The short name shown at the right of a task ("T17"); commands accept it.</summary>
    public string Tag => Item is null ? "" : $"T{Item.Number}";
}

/// <summary>What the panel lists, from top to bottom (SPEC §5.4): #1 NOW, #2 NEXT, the rest of the stack, Waiting, Inbox.</summary>
public static class PanelRows
{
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

    private static string LinkMark(WorkItem x) => x.SourceLink is null ? "" : "  🔗";
}
