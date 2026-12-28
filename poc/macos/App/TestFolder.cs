using AppKit;
using DoableStack.Core;
using DoableStack.Infrastructure;
using Foundation;

namespace DoableStack.Poc;

/// <summary>The folder the user picks once (SPEC-macOS §5.1): remembered as a security-scoped bookmark, opened with the
/// real shared storage code, and watched to see how and when other devices' changes arrive.</summary>
internal sealed class TestFolder(WorkStack stack)
{
    private const string BookmarkKey = "folder";
    private readonly Dictionary<string, (long Length, DateTime Write)> _seen = [];
    private readonly HashSet<string> _eventsFor = [];
    private QueueStorage? _storage;
    private FileSystemWatcher? _watcher;
    private NSTimer? _poll;

    public void Reopen()
    {
        if (NSUserDefaults.StandardUserDefaults.DataForKey(BookmarkKey) is not { } data)
        {
            Report.Info("No folder chosen yet");
            return;
        }
        var url = NSUrl.FromBookmarkData(data, NSUrlBookmarkResolutionOptions.WithSecurityScope, null, out var stale, out var error);
        if (url is null || error is not null) { Report.Fail($"Remembered folder: {error?.LocalizedDescription ?? "not resolved"}"); return; }
        if (!url.StartAccessingSecurityScopedResource()) { Report.Fail($"Remembered folder: macOS refused access to {url.Path}"); return; }
        Report.Ok($"Remembered folder opened without asking{(stale ? " (bookmark is stale)" : "")}");
        Use(url.Path!);
    }

    public void Choose()
    {
        var dialog = NSOpenPanel.OpenPanel;
        dialog.CanChooseDirectories = true;
        dialog.CanChooseFiles = false;
        dialog.CanCreateDirectories = true;
        dialog.Message = "Choose a TEST folder in iCloud Drive or OneDrive. Its name must contain \"poc\".";
        // Inside the sandbox the home folder is the app's container, so the real one is named by hand. iCloud Drive and
        // OneDrive (Locations) are both in the dialog's sidebar, so it starts at neither.
        dialog.DirectoryUrl = NSUrl.FromFilename($"/Users/{Environment.UserName}");
        NSApplication.SharedApplication.Activate();
        if (dialog.RunModal() != (nint)(long)NSModalResponse.OK || dialog.Url is not { } url) return;

        // The real stack must never be opened by a prototype.
        if (!url.LastPathComponent!.Contains("poc", StringComparison.OrdinalIgnoreCase))
        {
            Report.Fail($"Refused {url.LastPathComponent}: the test folder's name must contain \"poc\"");
            return;
        }
        var bookmark = url.CreateBookmarkData(NSUrlBookmarkCreationOptions.WithSecurityScope, [], null, out var error);
        if (bookmark is null || error is not null) Report.Fail($"Folder cannot be remembered: {error?.LocalizedDescription}");
        else
        {
            NSUserDefaults.StandardUserDefaults.SetValueForKey(bookmark, new NSString(BookmarkKey));
            Report.Ok("Folder remembered. Quit and start again to test that it reopens");
        }
        Use(url.Path!);
    }

    private void Use(string root)
    {
        Close();
        Report.Info($"Folder: {root}");
        try
        {
            if (StorageResolver.CheckWritable(root) is { } problem) { Report.Fail($"Folder is not writable: {problem}"); return; }
            var device = DeviceName.Get();
            Report.Info($"Device name: {device}");
            _storage = QueueStorage.Open(stack, new StorageLocation(root, StorageKind.Custom, "PoC"), device,
                post: a => NSApplication.SharedApplication.BeginInvokeOnMainThread(a));
            _storage.Problem += m => Report.Fail($"Saving: {m}");
            Report.Ok($"Shared storage opened: {stack.Inbox.Count} in the Inbox, {stack.Levels.Count} levels");
            Watch(root);
        }
        catch (Exception ex) { Report.Fail($"Storage: {ex.GetType().Name}: {ex.Message}"); }
    }

    // A change found by the poll that no event had announced means that file events cannot be relied on here.
    private void Watch(string root)
    {
        foreach (var (file, state) in Scan(root)) _seen[file] = state;
        _watcher = new FileSystemWatcher(root) { IncludeSubdirectories = true };
        FileSystemEventHandler log = (_, e) => { lock (_eventsFor) _eventsFor.Add(e.FullPath); };
        _watcher.Created += log;
        _watcher.Changed += log;
        _watcher.Renamed += (_, e) => { lock (_eventsFor) _eventsFor.Add(e.FullPath); };
        _watcher.Error += (_, e) => Report.Fail($"File events: {e.GetException().Message}");
        _watcher.EnableRaisingEvents = true;
        _poll = NSTimer.CreateRepeatingScheduledTimer(5, _ => Compare(root));
    }

    private void Compare(string root)
    {
        try
        {
            foreach (var (file, state) in Scan(root))
            {
                if (_seen.TryGetValue(file, out var old) && old == state) continue;
                _seen[file] = state;
                bool announced;
                lock (_eventsFor) announced = _eventsFor.Remove(file);
                var line = $"Changed file {Path.GetRelativePath(root, file)} ({state.Length} bytes)";
                if (announced) Report.Ok(line + ", with a file event"); else Report.Fail(line + ", WITHOUT a file event");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Report.Fail($"Reading the folder: {ex.Message}"); }
    }

    private static IEnumerable<(string File, (long Length, DateTime Write) State)> Scan(string root) =>
        new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => !f.Name.StartsWith('.'))
            .Select(f => (f.FullName, (f.Length, f.LastWriteTimeUtc)));

    public void Close()
    {
        _poll?.Invalidate(); _poll = null;
        _watcher?.Dispose(); _watcher = null;
        _storage?.Dispose(); _storage = null;
        _seen.Clear();
    }
}
