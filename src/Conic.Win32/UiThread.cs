using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// The UI thread: its message loop, and the synchronization context that
/// posts work to it (engine events, await continuations). Work posted from
/// another thread wakes the loop through a message-only window.
/// </summary>
public sealed unsafe class UiThread : SynchronizationContext
{
    private const uint WakeMessage = WM.WM_APP + 1;
    private static UiThread? s_current;
    private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _work = new();
    private readonly int _threadId = Environment.CurrentManagedThreadId;
    private readonly HWND _window;

    private UiThread()
    {
        fixed (char* className = "ConicUiThread")
        {
            WNDCLASSEXW windowClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WakeProcedure,
                hInstance = GetModuleHandleW(null),
                lpszClassName = className,
            };
            RegisterClassExW(&windowClass);
            _window = CreateWindowExW(0, className, null, 0, 0, 0, 0, 0, HWND.HWND_MESSAGE, HMENU.NULL, windowClass.hInstance, null);
        }
        if (_window == HWND.NULL)
            throw new InvalidOperationException("Windows could not create the UI thread's window.");
    }

    public static UiThread Instance => s_current ?? throw new InvalidOperationException("UiThread.Install has not run.");

    public bool IsCurrent => Environment.CurrentManagedThreadId == _threadId;

    /// <summary>
    /// Runs first for each message the loop takes; true when it handled the
    /// message (a key the app's shortcuts took).
    /// </summary>
    public Func<nint, bool>? PreTranslate { get; set; }

    /// <summary>Makes the calling thread the UI thread.</summary>
    public static UiThread Install()
    {
        UiThread thread = new();
        s_current = thread;
        SetSynchronizationContext(thread);
        return thread;
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        _work.Enqueue((d, state));
        PostMessageW(_window, WakeMessage, 0, 0);
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (IsCurrent)
        {
            d(state);
            return;
        }
        using ManualResetEventSlim done = new();
        Post(_ => { try { d(state); } finally { done.Set(); } }, null);
        done.Wait();
    }

    public void Post(Action action) => Post(static state => ((Action)state!)(), action);

    /// <summary>Runs the message loop until <see cref="Quit"/>.</summary>
    public int Run()
    {
        MSG message;
        while (GetMessageW(&message, HWND.NULL, 0, 0) > 0)
        {
            if (PreTranslate is { } preTranslate && preTranslate((nint)(&message)))
                continue;
            // Tab and arrow keys move between a window's controls.
            HWND root = GetAncestor(message.hwnd, GA.GA_ROOT);
            if (root != HWND.NULL && IsDialogMessageW(root, &message))
                continue;
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        return (int)message.wParam;
    }

    public static void Quit(int exitCode = 0) => PostQuitMessage(exitCode);

    private void RunWork()
    {
        while (_work.TryDequeue(out (SendOrPostCallback Callback, object? State) item))
            item.Callback(item.State);
    }

    [UnmanagedCallersOnly]
    private static LRESULT WakeProcedure(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == WakeMessage && s_current is { } thread)
        {
            thread.RunWork();
            return 0;
        }
        return DefWindowProcW(window, message, wParam, lParam);
    }
}
