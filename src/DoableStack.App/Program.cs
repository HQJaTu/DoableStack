using System.Windows;

namespace DoableStack.App;

internal static class Program
{
    private const string MutexName = "DoableStack.App.SingleInstance";
    private const string QuitEventName = "DoableStack.App.Quit";
    private const string ShowEventName = "DoableStack.App.Show";

    /// <summary>Single instance. <c>--replace</c> asks the running instance to exit and takes over, so a
    /// rebuilt or updated copy never depends on reaching the tray icon (which toasts can cover) and a
    /// running copy never blocks a rebuild.
    /// <para><c>--quit</c> asks the running instance to exit, waits until it has, and exits itself. The installer runs it
    /// before an upgrade or uninstall, so the app closes the way it always does and no file is locked.</para>
    /// <para><c>--startup</c> is what Windows passes when it starts the app at sign-in (the MSI's Run entry, the Store
    /// package's startup task): only then does the app start without showing the stack (SPEC §10.34).</para></summary>
    [STAThread]
    private static int Main(string[] args)
    {
        bool replace = args.Contains("--replace", StringComparer.OrdinalIgnoreCase);
        bool quitOnly = args.Contains("--quit", StringComparer.OrdinalIgnoreCase);
        bool atSignIn = args.Contains("--startup", StringComparer.OrdinalIgnoreCase);

        using var mutex = new Mutex(false, MutexName);
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        if (quitOnly) return QuitRunning(mutex, quit);

        if (!TryAcquire(mutex, 0))
        {
            if (!replace)
            {
                if (atSignIn) return 0;
                // The user started the app again, so the running one shows itself. Windows lets it take the focus only
                // when this process, which the user has just started, passes that right on.
                Native.AllowSetForegroundWindow(Native.ASFW_ANY);
                show.Set();
                return 0;
            }
            quit.Set();                        // ask the running instance to shut down...
            if (!TryAcquire(mutex, 10_000)) return 2; // ...and wait until it has released the instance lock
        }

        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

            var tray = new TrayApp();
            if (!atSignIn) app.Dispatcher.BeginInvoke(new Action(tray.ShowStack));

            // Listen for a second start by the user, and for a replacement request from a newer instance.
            new Thread(() =>
            {
                while (WaitHandle.WaitAny([quit, show]) == 1) app.Dispatcher.BeginInvoke(new Action(tray.ShowStack));
                app.Dispatcher.BeginInvoke(new Action(app.Shutdown));
            }) { IsBackground = true, Name = "DoableStack.Listener" }.Start();

            app.Run();
            tray.Dispose();
            return 0;
        }
        finally
        {
            mutex.ReleaseMutex(); // must be released by the owning (main) thread
        }
    }

    private static int QuitRunning(Mutex mutex, EventWaitHandle quit)
    {
        if (!TryAcquire(mutex, 0))
        {
            quit.Set();
            if (!TryAcquire(mutex, 10_000)) return 2; // still running: the installer then deals with the files in use
        }
        mutex.ReleaseMutex();
        return 0;
    }

    private static bool TryAcquire(Mutex mutex, int timeoutMs)
    {
        try { return mutex.WaitOne(timeoutMs); }
        catch (AbandonedMutexException) { return true; } // previous instance crashed: we now own it
    }
}
