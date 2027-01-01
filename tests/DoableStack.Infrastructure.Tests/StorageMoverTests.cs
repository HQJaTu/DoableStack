namespace DoableStack.Infrastructure.Tests;

public class StorageMoverTests
{
    private static string Write(string text, params string[] path)
    {
        var file = Path.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    [Fact]
    public void The_whole_stack_is_copied()
    {
        using var t = new TempDir();
        var from = t.Sub("old"); var to = t.Sub("new");
        Write("ops", from, "devices", "PC", "ops-2026-12.jsonl");
        Write("done", from, "archive", "done-2026.jsonl");
        Write("snapshot", from, "snapshot.json");

        Assert.Equal(MoveOutcome.Copied, StorageMover.Copy(from, to));

        Assert.Equal("ops", File.ReadAllText(Path.Combine(to, "devices", "PC", "ops-2026-12.jsonl")));
        Assert.Equal("done", File.ReadAllText(Path.Combine(to, "archive", "done-2026.jsonl")));
        Assert.Equal("snapshot", File.ReadAllText(Path.Combine(to, "snapshot.json")));
    }

    [Fact]
    public void The_users_other_files_in_the_folder_are_not_copied()
    {
        using var t = new TempDir();
        var from = t.Sub("Documents"); var to = t.Sub("new");
        Write("ops", from, "devices", "PC", "ops-2026-12.jsonl");
        Write("mine", from, "my-notes.txt");
        Write("mine", from, "Projects", "plan.docx");

        StorageMover.Copy(from, to);
        StorageMover.CopyChanged(from, to);

        Assert.Equal([Path.Combine(to, "devices")], Directory.GetFileSystemEntries(to));
    }

    [Fact]
    public void A_stack_can_be_copied_into_a_folder_inside_the_old_one()
    {
        using var t = new TempDir();
        var from = t.Sub("Drive"); var to = t.Sub("Drive", "Apps", "DoableStack");
        Write("ops", from, "devices", "PC", "ops-2026-12.jsonl");

        Assert.Equal(MoveOutcome.Copied, StorageMover.Copy(from, to));

        Assert.True(File.Exists(Path.Combine(to, "devices", "PC", "ops-2026-12.jsonl")));
        Assert.False(Directory.Exists(Path.Combine(to, "Apps")));
    }

    // Deleting the old stack afterwards would delete the new one with it.
    [Theory]
    [InlineData("devices")]
    [InlineData("archive")]
    public void A_folder_of_the_stack_itself_is_refused(string own)
    {
        using var t = new TempDir();
        var from = t.Sub("old");
        Write("ops", from, "devices", "PC", "ops-2026-12.jsonl");
        var to = Path.Combine(from, own, "new");

        Assert.Throws<IOException>(() => StorageMover.Copy(from, to));
        Assert.False(Directory.Exists(to));
    }

    [Fact]
    public void A_copy_that_fails_leaves_nothing_that_looks_like_a_stack()
    {
        using var t = new TempDir();
        var from = t.Sub("old"); var to = t.Sub("new");
        Write("ops", from, "devices", "PC", "ops-2026-12.jsonl");
        Write("done", from, "archive", "done-2026.jsonl");
        var other = Write("somebody else's", to, "archive", "done-2026.jsonl"); // stops the copy: it is never overwritten

        Assert.Throws<IOException>(() => StorageMover.Copy(from, to));

        Assert.False(StorageMover.HasData(to));
        Assert.Equal("somebody else's", File.ReadAllText(other));
    }

    [Fact]
    public void Without_a_stack_there_is_nothing_to_copy()
    {
        using var t = new TempDir();
        var from = t.Sub("Documents"); var to = t.Sub("new");
        Write("mine", from, "my-notes.txt");

        Assert.Equal(MoveOutcome.NothingToCopy, StorageMover.Copy(from, to));
        Assert.False(Directory.Exists(to));
    }

    [Theory]
    [InlineData("DoableStack")]
    [InlineData("Apps/DoableStack")]
    public void A_stack_below_the_picked_folder_is_found(string place)
    {
        using var t = new TempDir();
        var cloud = t.Sub("OneDrive");
        var stack = Path.Combine(cloud, Path.Combine(place.Split('/')));
        Write("ops", stack, "devices", "PC", "ops-2026-12.jsonl");

        Assert.Equal(stack, StorageMover.StackBelow(cloud));
    }

    [Fact]
    public void A_picked_folder_with_a_stack_of_its_own_is_the_one_meant()
    {
        using var t = new TempDir();
        var cloud = t.Sub("OneDrive");
        Write("ops", cloud, "devices", "PC", "ops-2026-12.jsonl");
        Write("ops", cloud, "DoableStack", "devices", "PC", "ops-2026-12.jsonl");

        Assert.Null(StorageMover.StackBelow(cloud));
    }

    [Fact]
    public void An_empty_folder_has_no_stack_below_it()
    {
        using var t = new TempDir();
        Assert.Null(StorageMover.StackBelow(t.Sub("OneDrive")));
    }
}
