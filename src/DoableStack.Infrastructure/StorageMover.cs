namespace DoableStack.Infrastructure;

public enum MoveOutcome { Copied, TargetAlreadyHasData, NothingToCopy, SameFolder }

/// <summary>Copies the queue data when the user changes the storage folder. The old folder is left in place; Settings
/// then asks whether to keep it as a copy or delete it (<see cref="DataEraser.EraseStack"/>). Only the stack's own files
/// are copied: the folder can be one the user chose, with other files in it.</summary>
public static class StorageMover
{
    // In the data folder (SPEC §6.2): every device's op log, the archive and the shared snapshot.
    internal static readonly string[] StackFolders = ["devices", "archive"];

    /// <summary>Copies <paramref name="fromRoot"/> into <paramref name="toRoot"/> unless the target already holds queue data
    /// (a <c>devices</c> folder with content), in which case the target's data is used as it is and nothing is overwritten. A copy that fails is removed again, or the
    /// next try would take the part that was copied for a stack.</summary>
    /// <exception cref="IOException">Also when the target is inside one of the stack's own folders: deleting the old stack
    /// would delete the new one with it.</exception>
    public static MoveOutcome Copy(string fromRoot, string toRoot)
    {
        if (SamePath(fromRoot, toRoot)) return MoveOutcome.SameFolder;
        if (StackFolders.Any(f => IsInside(toRoot, Path.Combine(fromRoot, f))))
            throw new IOException($"{toRoot} is inside the stack's own folder. Choose another one.");
        var files = OwnFiles(fromRoot);
        if (files.Count == 0) return MoveOutcome.NothingToCopy;
        if (HasData(toRoot)) return MoveOutcome.TargetAlreadyHasData;

        var copied = new List<string>();
        try
        {
            foreach (var f in files)
            {
                var target = Path.Combine(toRoot, Path.GetRelativePath(fromRoot, f));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(f, target, overwrite: false);
                copied.Add(target);
            }
        }
        catch
        {
            RemoveCopy(toRoot, copied);
            throw;
        }
        return MoveOutcome.Copied;
    }

    /// <summary>Copies again every file that changed in <paramref name="fromRoot"/> since <see cref="Copy"/>: the app keeps
    /// writing to the old folder until it restarts, and those last changes must not be lost when the old folder is
    /// deleted. Returns how many files were copied.</summary>
    public static int CopyChanged(string fromRoot, string toRoot)
    {
        int copied = 0;
        foreach (var f in OwnFiles(fromRoot))
        {
            var target = Path.Combine(toRoot, Path.GetRelativePath(fromRoot, f));
            if (File.Exists(target) && File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(f)
                                    && new FileInfo(target).Length == new FileInfo(f).Length) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, overwrite: true);
            copied++;
        }
        return copied;
    }

    /// <summary>The stack in one of the usual places below a folder that has none itself, else null. Someone who picks the
    /// OneDrive folder, or <c>Apps</c> in it, means the stack in there; a new one beside it would look like lost tasks.</summary>
    public static string? StackBelow(string root) => HasData(root) ? null :
        new[] { Path.Combine(root, AppFolders.Name), Path.Combine(root, "Apps", AppFolders.Name) }.FirstOrDefault(HasData);

    /// <summary>True if the folder already contains queue data.</summary>
    public static bool HasData(string root)
    {
        var devices = Path.Combine(root, "devices");
        return Directory.Exists(devices) && Directory.EnumerateFileSystemEntries(devices).Any();
    }

    // A list, not a live enumeration: the target can be inside the folder that is read.
    private static List<string> OwnFiles(string root)
    {
        var files = StackFolders.Select(f => Path.Combine(root, f)).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories))
            .Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal)).ToList();
        var snapshot = Path.Combine(root, SnapshotFile.FileName);
        if (File.Exists(snapshot)) files.Add(snapshot);
        return files;
    }

    // The target had no stack, so its "devices" folder holds nothing but the copy.
    private static void RemoveCopy(string toRoot, List<string> copied)
    {
        try
        {
            foreach (var f in copied) File.Delete(f);
            Directory.Delete(Path.Combine(toRoot, "devices"), recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* not there, or the reason the copy failed says more */ }
    }

    private static bool IsInside(string path, string folder) =>
        (Path.GetFullPath(path) + Path.DirectorySeparatorChar)
            .StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
