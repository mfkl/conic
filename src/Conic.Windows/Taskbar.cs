using Conic.ViewModels;
using Conic.Win32;
using Microsoft.Win32;
using Player.Application;
using Player.Contracts;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>
/// The main window's taskbar button: previous, play or pause and next under
/// its thumbnail, and the playback progress. Windows 7 and later.
/// </summary>
internal sealed unsafe class Taskbar(Window window, PlayerPresentationViewModel player)
{
    // Above the menu commands' ids.
    private const int FirstButton = 0x7F00;
    private static readonly uint ButtonCreated = RegisterMessage("TaskbarButtonCreated");
    private static readonly PlayerCommandId[] Commands = [PlayerCommandId.QueuePrevious, PlayerCommandId.TogglePause, PlayerCommandId.QueueNext];
    private readonly Dictionary<string, HICON> _icons = [];
    private ITaskbarList3* _list;
    private string _buttons = string.Empty;
    private (TBPFLAG State, ulong Value) _progress = (TBPFLAG.TBPF_NOPROGRESS, 0);

    public LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == ButtonCreated)
        {
            Create();
            return 0;
        }
        if (message == WM.WM_COMMAND && HIWORD(wParam) == THBN_CLICKED && LOWORD(wParam) - FirstButton is >= 0 and < 3 and var index)
        {
            if (player.Registry.CanExecute(Commands[index])) player.Registry.Execute(Commands[index]);
            return 0;
        }
        return null;
    }

    public void Update()
    {
        if (_list == null) return;
        UpdateButtons();
        bool media = player.HasPlayableMedia && player.CanSeek && player.Duration > TimeSpan.Zero;
        (TBPFLAG State, ulong Value) progress = !media ? (TBPFLAG.TBPF_NOPROGRESS, 0)
            : (player.PlaybackStatus == PlaybackStatus.Paused ? TBPFLAG.TBPF_PAUSED : TBPFLAG.TBPF_NORMAL, (ulong)Math.Round(Math.Clamp(player.Position, 0, 1) * 1000));
        if (progress == _progress) return;
        if (progress.State != _progress.State) _list->SetProgressState(window.Handle, progress.State);
        if (progress.State != TBPFLAG.TBPF_NOPROGRESS) _list->SetProgressValue(window.Handle, progress.Value, 1000);
        _progress = progress;
    }

    // Again after Explorer restarts.
    private void Create()
    {
        if (_list == null)
        {
            ITaskbarList3* list;
            Guid classId = CLSID.CLSID_TaskbarList, interfaceId = IID.IID_ITaskbarList3;
            if (CoCreateInstance(&classId, null, (uint)CLSCTX.CLSCTX_INPROC_SERVER, &interfaceId, (void**)&list).FAILED) return;
            if (list->HrInit().FAILED)
            {
                list->Release();
                return;
            }
            _list = list;
        }
        THUMBBUTTON* buttons = stackalloc THUMBBUTTON[3];
        for (int index = 0; index < 3; index++)
            buttons[index] = Button(index);
        _list->ThumbBarAddButtons(window.Handle, 3, buttons);
        _buttons = string.Empty;
        _progress = (TBPFLAG.TBPF_NOPROGRESS, 0);
        Update();
    }

    private void UpdateButtons()
    {
        string state = string.Join(' ', Commands.Select(command => player.Registry.CanExecute(command))) + $" {player.IsPlaying} {window.Dpi}";
        if (state == _buttons) return;
        _buttons = state;
        THUMBBUTTON* buttons = stackalloc THUMBBUTTON[3];
        for (int index = 0; index < 3; index++)
            buttons[index] = Button(index);
        _list->ThumbBarUpdateButtons(window.Handle, 3, buttons);
    }

    private THUMBBUTTON Button(int index)
    {
        PlayerCommandId command = Commands[index];
        string name = command switch
        {
            PlayerCommandId.QueuePrevious => "Previous",
            PlayerCommandId.QueueNext => "Next",
            _ => player.IsPlaying ? "Pause" : "Play",
        };
        THUMBBUTTON button = new()
        {
            dwMask = THUMBBUTTONMASK.THB_ICON | THUMBBUTTONMASK.THB_TOOLTIP | THUMBBUTTONMASK.THB_FLAGS,
            iId = (uint)(FirstButton + index),
            hIcon = Icon(name),
            dwFlags = player.Registry.CanExecute(command) ? THUMBBUTTONFLAGS.THBF_ENABLED : THUMBBUTTONFLAGS.THBF_DISABLED,
        };
        name.AsSpan().CopyTo(button.szTip);
        return button;
    }

    private HICON Icon(string name)
    {
        int size = window.Scale(16);
        string key = $"{name} {size}";
        if (!_icons.TryGetValue(key, out HICON icon))
        {
            // The thumbnail's buttons sit on the taskbar's color.
            icon = Direct2D.CreateIcon(PlayerIcons.Get(name), size, SystemIsLight() ? Direct2D.Color(0, 0, 0) : Direct2D.Color(255, 255, 255));
            _icons[key] = icon;
        }
        return icon;
    }

    private static bool SystemIsLight()
    {
        using RegistryKey? personalize = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return personalize?.GetValue("SystemUsesLightTheme") is int light && light == 1;
    }

    private static uint RegisterMessage(string name)
    {
        fixed (char* text = name)
            return RegisterWindowMessageW(text);
    }
}
