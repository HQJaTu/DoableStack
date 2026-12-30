namespace DoableStack.Core;

public enum DropAction { NowSolo, NextUp, Bottom, Between, Join, Wait }

/// <summary>Where the panel shows the drop: a frame around the rows, or a line above or below them.</summary>
public enum DropMark { Frame, LineAbove, LineBelow }

/// <summary>What dropping a dragged task at a place in the panel does (SPEC §4.2, §5.4): onto a level joins it, between levels
/// makes a new one, and a header stands for its action.</summary>
/// <param name="First">With <paramref name="Last"/>: the rows that <paramref name="Mark"/> is about.</param>
/// <param name="Level">The level to join, or the place of the new one.</param>
public sealed record PanelDrop(DropAction Action, int First, int Last, DropMark Mark = DropMark.Frame, int Level = 0)
{
    // This part of a level's first and last row belongs to the gap beside the level.
    private const double Edge = 0.25;

    /// <param name="row">The row under the mouse; the number of rows when it is below the last one.</param>
    /// <param name="within">How far down in that row, from 0 to 1.</param>
    /// <returns>Null when a task cannot be dropped there.</returns>
    public static PanelDrop? At(IReadOnlyList<PanelRow> rows, int row, double within)
    {
        if (rows.Count == 0 || row < 0) return null;
        if (row >= rows.Count) return new(DropAction.Bottom, rows.Count - 1, rows.Count - 1, DropMark.LineBelow);

        var r = rows[row];
        if (r.Header) return OnHeader(r.Section) is { } action ? new(action, row, row) : null;
        if (r.Level >= 0) return OnLevel(rows, row, within);
        return r.Section == PanelSection.Waiting ? new(DropAction.Wait, row, row) : null;
    }

    /// <summary>Does it. <see cref="DropAction.Wait"/> is for the shell, which has to ask on whom first.</summary>
    public PlaceResult Run(WorkStack stack, Guid id) => Action switch
    {
        DropAction.NowSolo => stack.NowSolo(id),
        DropAction.NextUp => stack.NextUp(id),
        DropAction.Bottom => stack.Bottom(id),
        DropAction.Between => stack.PlaceBetween(id, Level),
        DropAction.Join => stack.Join(id, Level),
        _ => throw new InvalidOperationException($"{Action} needs an answer from the user."),
    };

    private static DropAction? OnHeader(PanelSection section) => section switch
    {
        PanelSection.Now => DropAction.NowSolo,
        PanelSection.Next => DropAction.NextUp,
        PanelSection.Stack => DropAction.Bottom,
        PanelSection.Waiting => DropAction.Wait,
        _ => null,
    };

    private static PanelDrop OnLevel(IReadOnlyList<PanelRow> rows, int row, double within)
    {
        var level = rows[row].Level;
        int first = row, last = row;
        while (first > 0 && rows[first - 1].Level == level) first--;
        while (last < rows.Count - 1 && rows[last + 1].Level == level) last++;

        if (within < Edge && row == first) return new(DropAction.Between, row, row, DropMark.LineAbove, level);
        if (within > 1 - Edge && row == last) return new(DropAction.Between, row, row, DropMark.LineBelow, level + 1);
        return new(DropAction.Join, first, last, Level: level);
    }
}
