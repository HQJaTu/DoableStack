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
}
