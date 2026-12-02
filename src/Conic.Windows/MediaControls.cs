using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Conic.Services;
using Conic.Win32;
using TerraFX.Interop.Windows;
using TerraFX.Interop.WinRT;
using static TerraFX.Interop.Windows.Windows;
using static TerraFX.Interop.WinRT.WinRT;

namespace Conic.Windows;

/// <summary>
/// Windows' media controls for the main window: the volume flyout, the lock
/// screen, media keys and headsets. Windows 8.1 and later.
/// </summary>
[SupportedOSPlatform("windows6.3")]
internal sealed unsafe class MediaControls : IMediaSessionBackend
{
    // ITypedEventHandler<SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs>.
    private static readonly Guid HandlerId = new("0557e996-7b23-5bae-aa81-ea0d671143a4");
    private static MediaSession? s_session;
    private static readonly void** s_handlerTable = CreateHandlerTable();
    private static void* s_handler;
    private readonly ISystemMediaTransportControls* _controls;
    private EventRegistrationToken _token;
    private (string Title, string Subtitle) _shown;

    private MediaControls(ISystemMediaTransportControls* controls) => _controls = controls;

    /// <summary>The window's media controls, or null where Windows has none.</summary>
    public static MediaControls? TryCreate(HWND window, MediaSession session)
    {
        ISystemMediaTransportControlsInterop* interop = null;
        ISystemMediaTransportControls* controls = null;
        try
        {
            HSTRING name;
            fixed (char* text = "Windows.Media.SystemMediaTransportControls")
                if (WindowsCreateString(text, 42, &name).FAILED) return null;
            Guid interopId = IID.IID_ISystemMediaTransportControlsInterop, controlsId = IID.IID_ISystemMediaTransportControls;
            HRESULT found = RoGetActivationFactory(name, &interopId, (void**)&interop);
            WindowsDeleteString(name);
            if (found.FAILED || interop->GetForWindow(window, &controlsId, (void**)&controls).FAILED) return null;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
        finally
        {
            if (interop != null) interop->Release();
        }
        s_session = session;
        MediaControls media = new(controls);
        if (s_handler == null)
        {
            s_handler = NativeMemory.Alloc((nuint)sizeof(void*));
            *(void***)s_handler = s_handlerTable;
        }
        EventRegistrationToken token;
        controls->add_ButtonPressed((ITypedEventHandler<Pointer<ISystemMediaTransportControls>, Pointer<ISystemMediaTransportControlsButtonPressedEventArgs>>*)s_handler, &token);
        media._token = token;
        return media;
    }

    public void Update(MediaSessionState state)
    {
        _controls->put_IsEnabled(state.HasMedia ? (byte)1 : (byte)0);
        _controls->put_PlaybackStatus(state.Status switch
        {
            MediaSessionStatus.Opening => MediaPlaybackStatus.MediaPlaybackStatus_Changing,
            MediaSessionStatus.Playing => MediaPlaybackStatus.MediaPlaybackStatus_Playing,
            MediaSessionStatus.Paused => MediaPlaybackStatus.MediaPlaybackStatus_Paused,
            MediaSessionStatus.Stopped => MediaPlaybackStatus.MediaPlaybackStatus_Stopped,
            _ => MediaPlaybackStatus.MediaPlaybackStatus_Closed,
        });
        byte media = state.HasMedia ? (byte)1 : (byte)0;
        _controls->put_IsPlayEnabled(media);
        _controls->put_IsPauseEnabled(media);
        _controls->put_IsStopEnabled(media);
        _controls->put_IsPreviousEnabled(state.CanPrevious ? (byte)1 : (byte)0);
        _controls->put_IsNextEnabled(state.CanNext ? (byte)1 : (byte)0);
        if ((state.Title, state.Subtitle) != _shown) ShowTitle(state.Title, state.Subtitle);
    }

    public void Dispose()
    {
        _controls->remove_ButtonPressed(_token);
        _controls->Release();
        s_session = null;
    }

    private void ShowTitle(string title, string subtitle)
    {
        _shown = (title, subtitle);
        ISystemMediaTransportControlsDisplayUpdater* display;
        if (_controls->get_DisplayUpdater(&display).FAILED) return;
        IVideoDisplayProperties* video;
        if (display->put_Type(MediaPlaybackType.MediaPlaybackType_Video).SUCCEEDED && display->get_VideoProperties(&video).SUCCEEDED)
        {
            SetText(video, title, subtitle);
            video->Release();
            display->Update();
        }
        display->Release();

        static void SetText(IVideoDisplayProperties* video, string title, string subtitle)
        {
            HSTRING titleText, subtitleText;
            fixed (char* t = title, s = subtitle)
            {
                WindowsCreateString(t, (uint)title.Length, &titleText);
                WindowsCreateString(s, (uint)subtitle.Length, &subtitleText);
            }
            video->put_Title(titleText);
            video->put_Subtitle(subtitleText);
            WindowsDeleteString(titleText);
            WindowsDeleteString(subtitleText);
        }
    }

    // The ButtonPressed handler: a static COM object, agile, so Windows calls it on its own thread.
    private static void** CreateHandlerTable()
    {
        void** table = (void**)NativeMemory.Alloc(4, (nuint)sizeof(void*));
        table[0] = (delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterface;
        table[1] = (delegate* unmanaged<void*, uint>)&AddRef;
        table[2] = (delegate* unmanaged<void*, uint>)&Release;
        table[3] = (delegate* unmanaged<void*, void*, ISystemMediaTransportControlsButtonPressedEventArgs*, int>)&Invoke;
        return table;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterface(void* self, Guid* id, void** result)
    {
        if (*id == IID.IID_IUnknown || *id == IID.IID_IAgileObject || *id == HandlerId)
        {
            *result = self;
            return S.S_OK;
        }
        *result = null;
        return E.E_NOINTERFACE;
    }

    [UnmanagedCallersOnly]
    private static uint AddRef(void* self) => 1;

    [UnmanagedCallersOnly]
    private static uint Release(void* self) => 1;

    [UnmanagedCallersOnly]
    private static int Invoke(void* self, void* sender, ISystemMediaTransportControlsButtonPressedEventArgs* args)
    {
        SystemMediaTransportControlsButton pressed;
        if (args->get_Button(&pressed).FAILED) return S.S_OK;
        MediaSessionButton? button = pressed switch
        {
            SystemMediaTransportControlsButton.SystemMediaTransportControlsButton_Play => MediaSessionButton.Play,
            SystemMediaTransportControlsButton.SystemMediaTransportControlsButton_Pause => MediaSessionButton.Pause,
            SystemMediaTransportControlsButton.SystemMediaTransportControlsButton_Stop => MediaSessionButton.Stop,
            SystemMediaTransportControlsButton.SystemMediaTransportControlsButton_Previous => MediaSessionButton.Previous,
            SystemMediaTransportControlsButton.SystemMediaTransportControlsButton_Next => MediaSessionButton.Next,
            _ => null,
        };
        if (button is { } chosen) UiThread.Instance.Post(() => s_session?.Press(chosen));
        return S.S_OK;
    }
}
