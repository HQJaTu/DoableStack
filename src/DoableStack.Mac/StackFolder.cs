using AppKit;
using DoableStack.Core;
using DoableStack.Infrastructure;
using Foundation;

namespace DoableStack.Mac;

internal enum FolderState { NotChosen, Opening, Open, Failed }

/// <summary>The folder with the shared stack. The sandbox lets the app into no folder that the user has not picked, so the
/// pick is remembered as a security-scoped bookmark (SPEC-macOS §5.1). Until a folder is open there is no stack to show or add
/// to: the app never falls back silently to one of its own.</summary>
internal sealed class StackFolder(WorkStack stack)
{
    private const string BookmarkKey = "folder";
    private NSUrl? _url;
    private bool _scoped; // access to _url was started, so it must be stopped
    private QueueStorage? _storage;
    private int _attempt; // a later choice makes an earlier one, still opening, void
    private bool _moving; // the stack is being copied or deleted, so nothing else may be opened

    public FolderState State { get; private set; } = FolderState.NotChosen;

    /// <summary>Why the folder did not open, or why the last choice was refused.</summary>
    public string? Error { get; private set; }

    public string? Path => _url?.Path;

    /// <summary>The stack is on its way to another folder, or being opened.</summary>
    public bool Busy => _moving || State == FolderState.Opening;

    /// <summary>The state changed.</summary>
    public event Action? Changed;

    /// <summary>Something the user must hear about, such as a change that could not be saved.</summary>
    public event Action<string>? Problem;

    /// <summary>Opens the remembered folder. Also the way to try again after a failure.</summary>
    public void Reopen()
    {
        if (_moving) return;
        if (NSUserDefaults.StandardUserDefaults.DataForKey(BookmarkKey) is not { } data) { Set(FolderState.NotChosen); return; }

        var url = NSUrl.FromBookmarkData(data, NSUrlBookmarkResolutionOptions.WithSecurityScope, null, out var stale, out var error);
        if (url is null || error is not null)
        {
            Set(FolderState.Failed, $"The folder you chose cannot be found: {error?.LocalizedDescription ?? "macOS gave no reason"}");
            return;
        }
        if (!url.StartAccessingSecurityScopedResource())
        {
            Set(FolderState.Failed, $"macOS did not let DoableStack into {url.Path}. Choose the folder again.");
            return;
        }
        if (stale) Remember(url); // the folder was moved or renamed
        _ = Open(url, scoped: true);
    }

    /// <summary>Asks for a folder. A stack that is open is copied to the new one, unless that has a stack already.</summary>
    public void Choose()
    {
        if (_moving) return;
        var dialog = NSOpenPanel.OpenPanel;
        dialog.CanChooseDirectories = true;
        dialog.CanChooseFiles = false;
        dialog.CanCreateDirectories = true;
        dialog.Message = "Choose the folder for your stack, in iCloud Drive or OneDrive." +
            (DevelopmentBuild ? "\nA development build opens only a folder with \"poc\" or \"test\" in its name." : "\nIf you use DoableStack on another computer, choose the same folder as there.");
        dialog.Prompt = "Use This Folder";
        // In the sandbox the home folder is the app's container, so the real one is named by hand.
        dialog.DirectoryUrl = NSUrl.FromFilename($"/Users/{Environment.UserName}");
        if (Dialogs.KeepKeys(dialog.RunModal) != (nint)(long)NSModalResponse.OK || dialog.Url is not { } url) return;

        if (DevelopmentBuild && !IsTestFolder(url))
        {
            var refused = $"\"{url.LastPathComponent}\" was not opened: a development build must not reach your real stack. Choose a folder with \"poc\" or \"test\" in its name.";
            // Without a stack to show, the panel has room to say it above the button; an open stack stays open.
            if (State == FolderState.Open) Problem?.Invoke(refused); else Set(State, refused);
            return;
        }
        if (State == FolderState.Open && _url is { } old)
        {
            if (!SamePath(old, url)) _ = Switch(old, url);
            return;
        }
        Remember(url);
        _ = Open(url, url.StartAccessingSecurityScopedResource());
    }

    // SPEC §6.2: the stack goes along to a new folder, and data that is already there is never overwritten.
    private async Task Switch(NSUrl old, NSUrl url)
    {
        string from = old.Path!, to = url.Path!;
        _moving = true;
        try
        {
            using var oldAccess = new Access(old);
            using var newAccess = new Access(url);
            var (problem, hasStack, below) = await Task.Run(() => (StorageResolver.CheckWritable(to), StorageMover.HasData(to), StorageMover.StackBelow(to)));
            if (problem is not null) { Problem?.Invoke($"Your stack stays where it was. {CannotUse(to, problem)}"); return; }
            if (below is not null) { Problem?.Invoke($"Your stack stays where it was. {ChooseBelow(to, below)}"); return; }
            if (hasStack)
            {
                if (!Dialogs.Confirm("This folder already has a stack. Open that one?",
                    $"{to}\n\nYour current stack is not copied there. It stays in:\n{from}", "Open")) return;
                Remember(url);
                await Open(url, url.StartAccessingSecurityScopedResource());
                return;
            }

            // Closed first, so that everything is written and nothing more comes while it is copied.
            Close();
            _url = url;
            Set(FolderState.Opening);
            try { await Task.Run(() => StorageMover.Copy(from, to)); }
            catch (Exception ex)
            {
                await Open(old, old.StartAccessingSecurityScopedResource());
                Problem?.Invoke($"Your stack stays where it was, because copying it to {to} failed: {ex.Message}");
                return;
            }
            Remember(url);
            // Before the new folder is opened: copying the last changes over must not overwrite what is written there from now on.
            var notDeleted = KeepOldCopy(from) ? null : await DeleteOld(from, to);
            await Open(url, url.StartAccessingSecurityScopedResource());
            if (notDeleted is not null) Problem?.Invoke(notDeleted);
        }
        catch (Exception ex) // nobody awaits this, so anything not shown here would be lost
        {
            Problem?.Invoke($"Changing the folder failed: {ex.Message}");
        }
        finally { _moving = false; }
    }

    // SPEC §10.29: the user decides whether a copy stays behind, and deleting it is the choice that needs the warning.
    private static bool KeepOldCopy(string from) =>
        Dialogs.Confirm("Your stack was copied to the new folder. Keep a copy in the old one too?",
            $"{from}\n\nDoableStack no longer updates or deletes a copy that you keep.", "Keep a Copy", "Delete…")
        || !Dialogs.ConfirmDelete("Delete your stack from the old folder?",
            $"{from}\n\nEvery task, note and the archive there are deleted permanently. Your stack is safe in the new folder. Other files in the old folder are not touched.\n\n{SyncWarning}",
            "Delete the Old Stack");

    // Gives the reason when something was not deleted.
    private static async Task<string?> DeleteOld(string from, string to)
    {
        try
        {
            var result = await Task.Run(() =>
            {
                // Another computer can have written to the old folder while the question was open.
                StorageMover.CopyChanged(from, to);
                return DataEraser.EraseStack(from);
            });
            return result.Complete ? null : DeleteByHand(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The stack in {from} was not deleted, because its latest changes could not be copied: {ex.Message}";
        }
    }

    public const string SyncWarning = "If this folder syncs to your other computers, the stack is deleted on them too. Close DoableStack there first: one that is still running writes its tasks back.";

    public static string DeleteByHand(EraseResult result) =>
        "Some files could not be deleted, so delete them by hand:\n" + string.Join("\n", result.Problems.Take(10));

    /// <summary>Deletes the stack from the open folder (SPEC §10.29). It is closed first, so nothing is written back.</summary>
    public async Task<EraseResult> Erase()
    {
        if (State != FolderState.Open || _url is not { } url) return new EraseResult([]);
        _moving = true;
        try
        {
            using var access = new Access(url);
            var root = url.Path!;
            Close();
            Set(FolderState.NotChosen);
            return await Task.Run(() => DataEraser.EraseStack(root));
        }
        finally { _moving = false; }
    }

    private static bool SamePath(NSUrl a, NSUrl b) => string.Equals(a.Path?.TrimEnd('/'), b.Path?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    // Keeps the sandbox open for a folder while its files are copied or deleted, whatever is the open folder meanwhile.
    private sealed class Access(NSUrl url) : IDisposable
    {
        private readonly bool _started = url.StartAccessingSecurityScopedResource();

        public void Dispose() { if (_started) url.StopAccessingSecurityScopedResource(); }
    }

    // A build made for trying things out must not reach the stack that is in daily use (SPEC-macOS §10.23).
    private static bool DevelopmentBuild => NSBundle.MainBundle.BundleIdentifier?.EndsWith(".dev", StringComparison.Ordinal) != false;

    private static bool IsTestFolder(NSUrl url) =>
        new[] { "poc", "test" }.Any(word => (url.LastPathComponent ?? "").Contains(word, StringComparison.OrdinalIgnoreCase));

    private void Remember(NSUrl url)
    {
        var bookmark = url.CreateBookmarkData(NSUrlBookmarkCreationOptions.WithSecurityScope, [], null, out var error);
        if (bookmark is not null && error is null) NSUserDefaults.StandardUserDefaults.SetValueForKey(bookmark, new NSString(BookmarkKey));
        else Problem?.Invoke($"The folder works now, but has to be chosen again after a restart: {error?.LocalizedDescription}");
    }

    private async Task Open(NSUrl url, bool scoped)
    {
        Close();
        _url = url; _scoped = scoped;
        var attempt = ++_attempt;
        var root = url.Path!;
        Set(FolderState.Opening);
        try
        {
            // The first access can wait for the user's answer to macOS, or for files that are still in the cloud, so it is not
            // made on the UI thread (§5.1). Opening for real, below, then finds everything on the disk.
            var problem = await Task.Run(() =>
            {
                if (StorageResolver.CheckWritable(root) is { } reason) return CannotUse(root, reason);
                if (StorageMover.StackBelow(root) is { } below) return ChooseBelow(root, below);
                SnapshotFile.Read(root);
                new DevicesReader(root).ReadAll();
                return null;
            });
            if (attempt != _attempt) return;
            if (problem is not null) { Set(FolderState.Failed, problem); return; }

            _storage = QueueStorage.Open(stack, new StorageLocation(root, StorageKind.Custom, "the folder you chose"), DeviceName.Get(),
                post: a => NSApplication.SharedApplication.BeginInvokeOnMainThread(a));
            _storage.Problem += m => Problem?.Invoke(m);
            Set(FolderState.Open);
            if (_storage.Notice is { } notice) Problem?.Invoke(notice);
        }
        catch (Exception ex) // nobody awaits this, so anything not shown here would be lost
        {
            if (attempt == _attempt) Set(FolderState.Failed, CannotUse(root, ex.Message));
            return;
        }
        var compacted = await _storage.CompactAsync(onlyIfDue: true); // monthly (SPEC §6.5)
        if (compacted.Failed) Problem?.Invoke(compacted.Summary);
    }

    private static string CannotUse(string root, string why) =>
        $"DoableStack cannot use {root}: {why}\nIf macOS asked for access and you said no, allow it in System Settings → Privacy & Security → Files & Folders, then try again.";

    private static string ChooseBelow(string root, string below) =>
        $"There is no stack in {root}, but there is one in {below}. Choose that folder.";

    public async Task<string> Compact() =>
        _storage is null ? "No stack is open, so there is nothing to compact." : (await _storage.CompactAsync()).Summary;

    /// <summary>Writes what is still pending and forgets the stack.</summary>
    public void Close()
    {
        if (_storage is not null)
        {
            _storage.Dispose();
            _storage = null;
            // Also clears Undo, which must not reach from one folder's stack into another's.
            stack.Load(new StackState([], [], [], []));
        }
        if (_scoped) _url?.StopAccessingSecurityScopedResource();
        _url = null; _scoped = false;
    }

    private void Set(FolderState state, string? error = null)
    {
        State = state; Error = error;
        Changed?.Invoke();
    }
}
