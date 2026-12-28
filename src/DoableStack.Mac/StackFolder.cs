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

    public FolderState State { get; private set; } = FolderState.NotChosen;

    /// <summary>Why the folder did not open, or why the last choice was refused.</summary>
    public string? Error { get; private set; }

    public string? Path => _url?.Path;

    /// <summary>The state changed.</summary>
    public event Action? Changed;

    /// <summary>Something the user must hear about, such as a change that could not be saved.</summary>
    public event Action<string>? Problem;

    /// <summary>Opens the remembered folder. Also the way to try again after a failure.</summary>
    public void Reopen()
    {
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

    public void Choose()
    {
        var dialog = NSOpenPanel.OpenPanel;
        dialog.CanChooseDirectories = true;
        dialog.CanChooseFiles = false;
        dialog.CanCreateDirectories = true;
        dialog.Message = "Choose the folder for your stack, in iCloud Drive or OneDrive.\nWhile the Mac app is being built it opens only a test folder: one with \"poc\" or \"test\" in its name.";
        dialog.Prompt = "Use This Folder";
        // In the sandbox the home folder is the app's container, so the real one is named by hand.
        dialog.DirectoryUrl = NSUrl.FromFilename($"/Users/{Environment.UserName}");
        if (dialog.RunModal() != (nint)(long)NSModalResponse.OK || dialog.Url is not { } url) return;

        if (!IsTestFolder(url))
        {
            var refused = $"\"{url.LastPathComponent}\" was not opened: the Mac app is not ready for your real stack. Choose a folder with \"poc\" or \"test\" in its name.";
            // Without a stack to show, the panel has room to say it above the button; an open stack stays open.
            if (State == FolderState.Open) Problem?.Invoke(refused); else Set(State, refused);
            return;
        }
        Remember(url);
        _ = Open(url, url.StartAccessingSecurityScopedResource());
    }

    // Until milestone P2 is done, an unfinished app must not reach the stack that is in daily use (SPEC-macOS §8).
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
                if (StorageResolver.CheckWritable(root) is { } reason) return reason;
                SnapshotFile.Read(root);
                new DevicesReader(root).ReadAll();
                return null;
            });
            if (attempt != _attempt) return;
            if (problem is not null) { Set(FolderState.Failed, CannotUse(root, problem)); return; }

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
