namespace DoableStack.Core.Tests;

public class PanelRowsTests
{
    private static string[] Texts(WorkStack s) => PanelRows.Build(s, "press X").Select(r => r.Text).ToArray();

    [Fact]
    public void An_empty_stack_says_how_to_add_a_task() =>
        Assert.Equal(["#1 NOW   0/3", "   (press X)", "📥 INBOX   0"], Texts(new WorkStack()));

    [Fact]
    public void With_only_an_inbox_it_says_how_to_start_one()
    {
        var s = new WorkStack();
        s.Capture("A");

        Assert.Equal(["#1 NOW   0/3", "   (nothing yet: put an Inbox item here with 1 or 2)", "📥 INBOX   1", "  A"], Texts(s));
    }

    [Fact]
    public void Levels_come_first_then_waiting_then_the_inbox()
    {
        var s = new WorkStack();
        foreach (var title in new[] { "third", "next", "now" }) s.NowSolo(s.Capture(title).Id);
        s.NowParallel(s.Capture("beside https://example.com/").Id);
        s.Wait(s.Capture("asked").Id, "Matti");
        s.Capture("later", lowPriority: true);

        Assert.Equal([
            "#1 NOW   2/3", "┃ now", "┃ beside https://example.com/  🔗",
            "#2 NEXT", "  next",
            "STACK", "#3    third",
            "WAITING   1", "  ⏸ asked  —  Matti",
            "📥 INBOX   1", "  ⬇ later"], Texts(s));
    }

    [Fact]
    public void A_task_carries_its_number_and_level_and_a_header_carries_neither()
    {
        var s = new WorkStack();
        s.NowSolo(s.Capture("A").Id);
        s.Capture("B");

        var rows = PanelRows.Build(s, "");

        Assert.Equal(["", "T1", "", "T2"], rows.Select(r => r.Tag));
        Assert.Equal([-1, 0, -1, -1], rows.Select(r => r.Level));
        Assert.Equal([PanelSection.Now, PanelSection.Now, PanelSection.Inbox, PanelSection.Inbox], rows.Select(r => r.Section));
    }

    private static string? SelectedAfter(WorkStack s, WorkItem selected, Action change)
    {
        var before = PanelRows.Build(s, "");
        var at = before.ToList().FindIndex(r => r.Item?.Id == selected.Id);
        change();
        var now = PanelRows.Build(s, "");
        var i = PanelRows.KeepSelection(before, at, now);
        return i < 0 ? null : now[i].Item?.Title;
    }

    // One level each: #1 A, #2 B, #3 C.
    private static (WorkStack Stack, WorkItem A, WorkItem B, WorkItem C) Three()
    {
        var s = new WorkStack();
        WorkItem c = s.Capture("C"), b = s.Capture("B"), a = s.Capture("A");
        foreach (var x in new[] { c, b, a }) s.NowSolo(x.Id);
        return (s, a, b, c);
    }

    [Fact]
    public void The_selection_follows_a_task_that_moves()
    {
        var (s, _, _, c) = Three();
        Assert.Equal("C", SelectedAfter(s, c, () => s.NowSolo(c.Id)));
    }

    [Fact]
    public void When_the_selected_task_is_done_the_next_one_below_is_selected()
    {
        var (s, _, b, _) = Three();
        Assert.Equal("C", SelectedAfter(s, b, () => s.Done(b.Id)));
    }

    [Fact]
    public void When_the_last_task_is_done_the_one_above_is_selected()
    {
        var (s, _, _, c) = Three();
        Assert.Equal("B", SelectedAfter(s, c, () => s.Done(c.Id)));
    }

    [Fact]
    public void When_the_only_task_is_done_nothing_is_selected()
    {
        var s = new WorkStack();
        var a = s.Capture("A");
        Assert.Null(SelectedAfter(s, a, () => s.Done(a.Id)));
    }

    [Fact]
    public void Without_a_selection_the_first_task_is_selected()
    {
        var rows = PanelRows.Build(Three().Stack, "");
        Assert.Equal("A", rows[PanelRows.KeepSelection([], -1, rows)].Item!.Title);
    }

    private static string[] LinksOf(string title)
    {
        var s = new WorkStack();
        s.Capture(title);
        var row = PanelRows.Build(s, "")[^1];
        return [.. row.Links.Select(l => row.Text.Substring(l.Start, l.Length))];
    }

    [Fact]
    public void The_address_and_the_mark_open_the_link() =>
        Assert.Equal(["https://example.com/a", " 🔗"], LinksOf("Read https://example.com/a today"));

    [Fact]
    public void A_mark_typed_in_the_title_is_not_the_link() =>
        Assert.Equal(["https://example.com/a", " 🔗"], LinksOf("🔗 see https://example.com/a"));

    [Theory]
    [InlineData("No link")]
    [InlineData("Read http://example.com/a")]
    public void Without_an_https_link_nothing_opens(string title) => Assert.Empty(LinksOf(title));
}
