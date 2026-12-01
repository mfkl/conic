using Conic.ViewModels;
using Conic.Win32;
using Conic.Win32.Accessibility;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace Conic.Windows;

/// <summary>
/// The control bar floating over the video, drawn by Conic with Direct2D:
/// the seek bar and times, the transport buttons in Conic's icons, the
/// volume, the queue and full screen. It runs the shared commands and reads
/// the shared player view model, as the native controls do.
/// </summary>
internal sealed unsafe class ControlBar : LayeredWindow, IAccessibleChrome
{
    public const int HeightDip = 96;
    public const int MaximumWidthDip = 760;
    public const int MarginDip = 16;

    private static readonly DXGI_RGBA Background = Direct2D.Color(24, 24, 24, 0.84f);
    private static readonly DXGI_RGBA Border = Direct2D.Color(255, 255, 255, 0.08f);
    private static readonly DXGI_RGBA Foreground = Direct2D.Color(255, 255, 255);
    private static readonly DXGI_RGBA Dimmed = Direct2D.Color(255, 255, 255, 0.38f);
    private static readonly DXGI_RGBA Secondary = Direct2D.Color(255, 255, 255, 0.72f);
    private static readonly DXGI_RGBA Track = Direct2D.Color(255, 255, 255, 0.26f);
    // VLC's orange.
    private static readonly DXGI_RGBA Accent = Direct2D.Color(255, 136, 0);
    private static readonly DXGI_RGBA HoverFill = Direct2D.Color(255, 255, 255, 0.14f);

    private readonly PlayerPresentationViewModel _player;
    private readonly List<Hit> _hits = [];
    private int _hover = -1;
    private int _pressed = -1;
    private DragKind _drag;
    private D2D_RECT_F _seekTrack;
    private D2D_RECT_F _volumeTrack;
    private IDWriteTextFormat* _timeFormat;
    private float _timeFormatScale;
    private IReadOnlyList<AccessibleElement> _elements = [];
    private ChromeAccessibilityRoot? _accessibility;

    public ControlBar(Window owner, PlayerPresentationViewModel player)
        : base(owner) => _player = player;

    /// <summary>A seek or volume drag is under way.</summary>
    public bool IsDragging => _drag != DragKind.None;

    private enum DragKind { None, Seek, Volume }

    private enum HitKind { Button, Seek, Volume }

    private readonly record struct Hit(D2D_RECT_F Bounds, HitKind Kind, PlayerCommandId Command = default);

    protected override void OnRender(ID2D1RenderTarget* target, float width, float height)
    {
        float s = Scale;
        _hits.Clear();
        using Brushes brushes = new(target);

        D2D1_ROUNDED_RECT panel = new() { rect = new D2D_RECT_F(0.5f, 0.5f, width - 0.5f, height - 0.5f), radiusX = 12 * s, radiusY = 12 * s };
        target->FillRoundedRectangle(&panel, brushes.Get(Background));
        target->DrawRoundedRectangle(&panel, brushes.Get(Border), 1, null);

        float pad = 16 * s;
        // Row 1: elapsed, seek bar, duration.
        float timeWidth = 56 * s, rowTop = 12 * s, rowHeight = 24 * s, rowMiddle = rowTop + rowHeight / 2;
        DrawTime(target, brushes, _player.ElapsedText, new D2D_RECT_F(pad, rowTop, pad + timeWidth, rowTop + rowHeight), DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING);
        DrawTime(target, brushes, _player.DurationText, new D2D_RECT_F(width - pad - timeWidth, rowTop, width - pad, rowTop + rowHeight), DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_TRAILING);
        _seekTrack = new D2D_RECT_F(pad + timeWidth + 8 * s, rowMiddle - 2 * s, width - pad - timeWidth - 8 * s, rowMiddle + 2 * s);
        DrawTrack(target, brushes, _seekTrack, _player.CanSeek ? _player.Position : 0, _player.CanSeek, _drag == DragKind.Seek || IsHovered(HitKind.Seek));
        _hits.Add(new(new D2D_RECT_F(_seekTrack.left - 6 * s, rowTop, _seekTrack.right + 6 * s, rowTop + rowHeight), HitKind.Seek));

        // Row 2: volume on the left, transport in the middle, queue and full screen on the right.
        float rowTwoMiddle = 64 * s, button = 36 * s;
        string volumeIcon = VolumeLevels.For(_player.IsMuted, _player.Volume) switch
        {
            VolumeLevel.Mute => "VolumeMute",
            VolumeLevel.Low => "VolumeLow",
            VolumeLevel.Medium => "VolumeMedium",
            _ => "VolumeHigh",
        };
        DrawButton(target, brushes, volumeIcon, PlayerCommandId.ToggleMute, pad, rowTwoMiddle, button, 22 * s);
        _volumeTrack = new D2D_RECT_F(pad + button + 6 * s, rowTwoMiddle - 2 * s, pad + button + 6 * s + 88 * s, rowTwoMiddle + 2 * s);
        double volume = _player.MaximumVolume > 0 ? _player.Volume / _player.MaximumVolume : 0;
        DrawTrack(target, brushes, _volumeTrack, _player.IsMuted ? 0 : volume, enabled: true, _drag == DragKind.Volume || IsHovered(HitKind.Volume));
        _hits.Add(new(new D2D_RECT_F(_volumeTrack.left - 6 * s, rowTwoMiddle - 12 * s, _volumeTrack.right + 6 * s, rowTwoMiddle + 12 * s), HitKind.Volume));

        float play = 44 * s, gap = 12 * s, middle = width / 2;
        DrawButton(target, brushes, "Backward10Sec", PlayerCommandId.SkipBackward, middle - play / 2 - gap - button, rowTwoMiddle, button, 24 * s);
        DrawButton(target, brushes, _player.IsPlaying ? "Pause" : "Play", PlayerCommandId.TogglePause, middle - play / 2, rowTwoMiddle, play, 30 * s);
        DrawButton(target, brushes, "Forward10Sec", PlayerCommandId.SkipForward, middle + play / 2 + gap, rowTwoMiddle, button, 24 * s);

        DrawButton(target, brushes, "Queue", PlayerCommandId.ToggleQueue, width - pad - 2 * button - 4 * s, rowTwoMiddle, button, 22 * s);
        DrawButton(target, brushes, "Fullscreen", PlayerCommandId.ToggleFullscreen, width - pad - button, rowTwoMiddle, button, 22 * s);
        PublishElements();
    }

    public string Name => "Playback controls";

    public RECT Bounds => ScreenBounds;

    public IReadOnlyList<AccessibleElement> Elements => Volatile.Read(ref _elements);

    protected override nint AccessibilityProvider => (_accessibility ??= new ChromeAccessibilityRoot(this)).Provider;

    public void Invoke(string id)
    {
        if (Enum.TryParse(id, out PlayerCommandId command) && _player.Registry.CanExecute(command))
            _player.Registry.Execute(command);
    }

    public void SetValue(string id, double value)
    {
        if (id == "seek") _player.Position = value / 100;
        else if (id == "volume") _player.Volume = value;
    }

    /// <summary>What screen readers see: the controls just drawn, in screen pixels.</summary>
    private void PublishElements()
    {
        RECT window = ScreenBounds;
        List<AccessibleElement> elements = [];
        foreach (Hit hit in _hits)
        {
            RECT bounds = new()
            {
                left = window.left + (int)hit.Bounds.left,
                top = window.top + (int)hit.Bounds.top,
                right = window.left + (int)hit.Bounds.right,
                bottom = window.top + (int)hit.Bounds.bottom,
            };
            elements.Add(hit.Kind switch
            {
                HitKind.Seek => new("seek", "Seek", AccessibleRole.Slider, bounds, _player.CanSeek, Math.Round(_player.Position * 100, 1), 100),
                HitKind.Volume => new("volume", "Volume", AccessibleRole.Slider, bounds, true, Math.Round(_player.Volume), _player.MaximumVolume),
                _ => new(hit.Command.ToString(), ButtonName(hit.Command), AccessibleRole.Button, bounds, _player.Registry.CanExecute(hit.Command)),
            });
        }
        Volatile.Write(ref _elements, elements);
    }

    private string ButtonName(PlayerCommandId command) => command switch
    {
        PlayerCommandId.ToggleMute => _player.IsMuted ? "Unmute" : "Mute",
        PlayerCommandId.TogglePause => _player.IsPlaying ? "Pause" : "Play",
        PlayerCommandId.SkipBackward => _player.SkipBackwardMenuText,
        PlayerCommandId.SkipForward => _player.SkipForwardMenuText,
        PlayerCommandId.ToggleQueue => "Playback queue",
        PlayerCommandId.ToggleFullscreen => "Full screen",
        _ => command.ToString(),
    };

    protected override void OnMouseMove(float x, float y)
    {
        if (_drag != DragKind.None)
        {
            ApplyDrag(x);
            return;
        }
        int hover = HitAt(x, y);
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
    }

    protected override void OnMouseDown(float x, float y)
    {
        int index = HitAt(x, y);
        if (index < 0) return;
        Hit hit = _hits[index];
        switch (hit.Kind)
        {
            case HitKind.Seek when _player.CanSeek:
                _drag = DragKind.Seek;
                _player.BeginSeek();
                ApplyDrag(x);
                break;
            case HitKind.Volume:
                _drag = DragKind.Volume;
                ApplyDrag(x);
                break;
            case HitKind.Button:
                _pressed = index;
                break;
        }
    }

    protected override void OnMouseUp(float x, float y)
    {
        if (_drag == DragKind.Seek)
        {
            ApplyDrag(x);
            _player.CommitSeek();
        }
        _drag = DragKind.None;
        int index = HitAt(x, y);
        if (_pressed >= 0 && index == _pressed && _hits[index].Kind == HitKind.Button)
        {
            PlayerCommandId command = _hits[index].Command;
            if (_player.Registry.CanExecute(command))
                _player.Registry.Execute(command);
        }
        _pressed = -1;
        Invalidate();
    }

    protected override void OnMouseLeave()
    {
        if (_hover < 0 || _drag != DragKind.None) return;
        _hover = -1;
        Invalidate();
    }

    private void ApplyDrag(float x)
    {
        D2D_RECT_F track = _drag == DragKind.Seek ? _seekTrack : _volumeTrack;
        double value = Math.Clamp((x - track.left) / Math.Max(1, track.right - track.left), 0, 1);
        if (_drag == DragKind.Seek)
            _player.Position = value;
        else
            _player.Volume = value * _player.MaximumVolume;
        Invalidate();
    }

    private bool IsHovered(HitKind kind) => _hover >= 0 && _hover < _hits.Count && _hits[_hover].Kind == kind;

    private int HitAt(float x, float y)
    {
        for (int index = 0; index < _hits.Count; index++)
        {
            D2D_RECT_F bounds = _hits[index].Bounds;
            if (x >= bounds.left && x < bounds.right && y >= bounds.top && y < bounds.bottom)
                return index;
        }
        return -1;
    }

    private void DrawButton(ID2D1RenderTarget* target, Brushes brushes, string icon, PlayerCommandId command, float left, float middle, float size, float iconSize)
    {
        D2D_RECT_F bounds = new(left, middle - size / 2, left + size, middle + size / 2);
        int index = _hits.Count;
        _hits.Add(new(bounds, HitKind.Button, command));
        bool enabled = _player.Registry.CanExecute(command);
        if (enabled && index == _hover)
        {
            D2D1_ELLIPSE circle = new() { point = new((bounds.left + bounds.right) / 2, middle), radiusX = size / 2, radiusY = size / 2 };
            target->FillEllipse(&circle, brushes.Get(HoverFill));
        }
        float inset = (size - iconSize) / 2;
        D2D_RECT_F iconBounds = new(bounds.left + inset, bounds.top + inset, bounds.right - inset, bounds.bottom - inset);
        Direct2D.DrawIcon(target, PlayerIcons.Get(icon), iconBounds, brushes.Get(enabled ? Foreground : Dimmed));
    }

    private void DrawTrack(ID2D1RenderTarget* target, Brushes brushes, D2D_RECT_F track, double value, bool enabled, bool active)
    {
        float radius = (track.bottom - track.top) / 2;
        D2D1_ROUNDED_RECT whole = new() { rect = track, radiusX = radius, radiusY = radius };
        target->FillRoundedRectangle(&whole, brushes.Get(enabled ? Track : Dimmed));
        if (!enabled) return;
        float x = track.left + (float)Math.Clamp(value, 0, 1) * (track.right - track.left);
        D2D1_ROUNDED_RECT played = new() { rect = new D2D_RECT_F(track.left, track.top, x, track.bottom), radiusX = radius, radiusY = radius };
        target->FillRoundedRectangle(&played, brushes.Get(Accent));
        float thumb = (active ? 7 : 5) * Scale;
        D2D1_ELLIPSE knob = new() { point = new(x, (track.top + track.bottom) / 2), radiusX = thumb, radiusY = thumb };
        target->FillEllipse(&knob, brushes.Get(Foreground));
    }

    private void DrawTime(ID2D1RenderTarget* target, Brushes brushes, string text, D2D_RECT_F bounds, DWRITE_TEXT_ALIGNMENT alignment)
    {
        IDWriteTextFormat* format = TimeFormat();
        format->SetTextAlignment(alignment);
        fixed (char* characters = text)
            target->DrawText(characters, (uint)text.Length, format, &bounds, brushes.Get(Secondary), D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
    }

    private IDWriteTextFormat* TimeFormat()
    {
        if (_timeFormat != null && _timeFormatScale == Scale)
            return _timeFormat;
        if (_timeFormat != null) _timeFormat->Release();
        IDWriteTextFormat* format;
        fixed (char* family = "Segoe UI", locale = "en-us")
        {
            Direct2D.ThrowIfFailed(Direct2D.Write->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, 13 * Scale, locale, &format), "CreateTextFormat");
        }
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        _timeFormat = format;
        _timeFormatScale = Scale;
        return format;
    }

    /// <summary>The solid brushes of one frame, released after it.</summary>
    private readonly struct Brushes(ID2D1RenderTarget* target) : IDisposable
    {
        private readonly List<nint> _created = [];

        public ID2D1Brush* Get(DXGI_RGBA color)
        {
            ID2D1SolidColorBrush* brush;
            Direct2D.ThrowIfFailed(target->CreateSolidColorBrush(&color, null, &brush), "CreateSolidColorBrush");
            _created.Add((nint)brush);
            return (ID2D1Brush*)brush;
        }

        public void Dispose()
        {
            foreach (nint brush in _created)
                ((ID2D1SolidColorBrush*)brush)->Release();
        }
    }
}
