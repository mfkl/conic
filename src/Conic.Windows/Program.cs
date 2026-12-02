using Conic.Engine.Vlc4;
using Conic.Services;
using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal static unsafe class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // OLE, not only COM: drag and drop.
        OleInitialize(null);
        INITCOMMONCONTROLSEX controls = new()
        {
            dwSize = (uint)sizeof(INITCOMMONCONTROLSEX),
            dwICC = ICC.ICC_STANDARD_CLASSES | ICC.ICC_BAR_CLASSES | ICC.ICC_LISTVIEW_CLASSES | ICC.ICC_WIN95_CLASSES,
        };
        InitCommonControlsEx(&controls);
        DarkMode.InitializeApp();
        UiThread ui = UiThread.Install();

        if (FindVlc() is not { } vlc)
        {
            Fail("Conic could not find VLC 4: it looks for a vlc folder beside Conic.exe.");
            return 2;
        }
        Vlc4Runtime.Initialize(vlc);

        PlayerSettingsService settings = new(new FilePlayerSettingsStorage());
        settings.Load();
        if (settings.Current.OneInstance)
        {
            // The running Conic may come to the front: this start is the user's.
            AllowSetForegroundWindow(ASFW_ANY);
            if (SingleInstance.TrySend([.. args.Select(Absolute)])) return 0;
        }
        MediaHistoryService history = new(new FileMediaHistoryStorage());
        history.Load();

        // VLC preparses in vlc-preparser.exe, which it runs from beside the
        // main executable; without it, it preparses nothing.
        bool preparser = File.Exists(Path.Combine(AppContext.BaseDirectory, "vlc-preparser.exe"));
        string[] arguments = ["--no-video-title-show", .. preparser ? Array.Empty<string>() : ["--no-auto-preparse"]];
        using Vlc4Engine engine = new(arguments);
        engine.SetRepeatMode(QueueModeSettings.Repeat(settings.Current.QueueRepeat));
        engine.SetOrder(QueueModeSettings.Order(settings.Current.QueueShuffle));
        void ApplyEngineSettings(PlayerSettings current)
        {
            engine.OpenArguments = PlayerEngineOptions.Arguments(current, SecretProtection.Unprotect(current.HttpProxyPasswordProtected));
            engine.SetLiveSettings(AudioEngineOptions.Live(current), SubtitleEngineOptions.Live(current), VideoEngineOptions.Live(current));
        }
        ApplyEngineSettings(settings.Current);
        settings.Changed += (_, current) => ApplyEngineSettings(current);

        MainWindow? window = null;
        PlayerPresentationViewModel player = new(
            engine,
            new FileDialogs(() => window?.Handle ?? HWND.NULL),
            openTestMedia: () => { },
            toggleFullscreen: () => window?.ToggleFullscreen(),
            openSettings: () => window?.ShowSettings(),
            settings: settings,
            history: history,
            diagnostic: text => Console.Error.WriteLine(text),
            showUrlPanel: () => window?.ShowUrlPrompt(),
            clipboard: new WindowsClipboard(() => window?.Handle ?? HWND.NULL),
            volumeMemory: new FileVolumeMemory(PlayerProfile.FilePath("volume.json")));
        engine.StateChanged += (_, state) => ui.Post(() => player.ApplyEngineState(state));
        player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayerPresentationViewModel.OpenError) && player.OpenError.Length > 0)
                Console.Error.WriteLine($"[open] {player.OpenError}");
        };

        window = new MainWindow(player, settings, ui);
        engine.VideoWindow = window.VideoHandle;
        using MediaSession session = new(player);
        MediaControls? media = OperatingSystem.IsWindowsVersionAtLeast(6, 3) ? MediaControls.TryCreate(window.Handle, session) : null;
        session.Attach(media);
        // Without Windows' media controls the media keys come to the window.
        if (media is null) window.MediaKeys = session.Press;
        MainWindow main = window;
        using SingleInstance? instance = settings.Current.OneInstance
            ? SingleInstance.Listen(sources => ui.Post(() =>
            {
                main.BringToFront();
                player.OpenCommandLine(sources);
            }))
            : null;
        window.Show();
        if (args.Length > 0)
            player.OpenCommandLine(args);
        return ui.Run();
    }

    // The running Conic has another current folder.
    private static string Absolute(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out _) ? source : Path.GetFullPath(source);

    /// <summary>The vlc folder beside Conic.exe, else a development checkout's runtime.</summary>
    private static string? FindVlc()
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "vlc");
        if (File.Exists(Path.Combine(beside, "libvlccore.dll")))
            return beside;
        return Vlc4Runtime.FindDevelopmentRuntime();
    }

    private static void Fail(string text)
    {
        fixed (char* message = text, caption = "Conic")
            MessageBoxW(HWND.NULL, message, caption, MB.MB_OK | MB.MB_ICONERROR);
    }
}
