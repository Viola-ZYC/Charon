using System.Threading;
using System.Windows;

namespace Charon.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Charon_DesktopFerry_SingleInstance_v1";
    private const string WakeEventName = "Charon_DesktopFerry_Wake_v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeListenerCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            // Signal the running Charon instance to reveal itself
            try
            {
                using var existingWake = EventWaitHandle.OpenExisting(WakeEventName);
                existingWake.Set();
            }
            catch
            {
                // Ignore if wake handle is not yet created
            }

            Shutdown();
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;

        StartWakeListener(mainWindow);
        // Start directly in Floating Orb mode (no panel flash)
        mainWindow.InitializeAndShowOrb();
    }

    private void StartWakeListener(MainWindow mainWindow)
    {
        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        _wakeListenerCts = new CancellationTokenSource();
        var token = _wakeListenerCts.Token;

        Task.Run(() =>
        {
            var handles = new[] { _wakeEvent, token.WaitHandle };
            while (!token.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                {
                    mainWindow.WakeFromSecondInstance();
                }
                else
                {
                    break;
                }
            }
        }, token);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _wakeListenerCts?.Cancel();
        _wakeListenerCts?.Dispose();
        _wakeEvent?.Dispose();
        if (_singleInstanceMutex is not null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
