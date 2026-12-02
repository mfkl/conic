using Conic.ViewModels;
using Conic.Win32;
using Conic.Win32.Accessibility;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace Conic.Windows;

/// <summary>
/// The control bar over the bottom of the video, drawn by Conic with
/// Direct2D on a shade that darkens downwards: the times over a seek bar
/// that spans the video, the tracks and adjustments, the transport with a
/// large play button, the volume and full screen. It runs the shared
/// commands and reads the shared player view model, as the native controls do.
/// </summary>
internal sealed unsafe class ControlBar : LayeredWindow, IAccessibleChrome
{
    public const int HeightDip = 128;

    private static readonly DXGI_RGBA Foreground = Direct2D.Color(255, 255, 255);
    private static readonly DXGI_RGBA Dimmed = Direct2D.Color(255, 255, 255, 0.38f);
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

    private readonly record struct Hit(D2D_RECT_F Bounds, HitKind Kind, PlayerCommandId Command = default, string? Parameter = null);

    protected override void OnRender(ID2D1RenderTarget* target, float width, float height)
    {
        float s = Scale;
        _hits.Clear();
        using Brushes brushes = new(target);
        FillShade(target, width, height);

        float pad = 24 * s;
        // The times, then the seek bar from edge to edge.
        float timeTop = 20 * s, timeHeight = 20 * s, timeWidth = 80 * s, seekMiddle = 54 * s;
        DrawTime(target, brushes, _player.ElapsedText, new D2D_RECT_F(pad, timeTop, pad + timeWidth, timeTop + timeHeight), DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING);
        DrawTime(target, brushes, _player.DurationText, new D2D_RECT_F(width - pad - timeWidth, timeTop, width - pad, timeTop + timeHeight), DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_TRAILING);
        _seekTrack = new D2D_RECT_F(0, seekMiddle - 2 * s, width, seekMiddle + 2 * s);
        DrawTrack(target, brushes, _seekTrack, _player.CanSeek ? _player.Position : 0, _player.CanSeek, _drag == DragKind.Seek || IsHovered(HitKind.Seek), knobAlways: false);
        _hits.Add(new(new D2D_RECT_F(0, seekMiddle - 10 * s, width, seekMiddle + 10 * s), HitKind.Seek));

        // Tracks and adjustments on the left, the transport in the middle, volume and full screen on the right.
        float middle = 96 * s, button = 40 * s, icon = 22 * s, left = pad - 8 * s;
        DrawButton(target, brushes, "Subtitles", PlayerCommandId.ToggleMediaControls, left, middle, button, icon, "Subtitles");
        DrawButton(target, brushes, "Preferences", PlayerCommandId.ToggleMediaControls, left + button + 8 * s, middle, button, icon, "Video");

        // When narrow, the volume slider goes first, then the 10-second skips.
        float play = 52 * s, gap = 8 * s, center = width / 2, slider = 100 * s;
        float transport = play / 2 + gap + button, skip = gap + button, leftEnd = left + 2 * button + 8 * s;
        float fullscreen = width - pad + 8 * s - button;
        bool withSlider = center + transport + skip + gap <= fullscreen - 16 * s - slider - 6 * s - button;
        float mute = withSlider ? fullscreen - 16 * s - slider - 6 * s - button : fullscreen - button;
        bool withSkips = center - transport - skip - gap >= leftEnd && center + transport + skip + gap <= mute;
        if (withSkips) DrawButton(target, brushes, "Backward10Sec", PlayerCommandId.SkipBackward, center - transport - skip, middle, button, icon);
        DrawButton(target, brushes, "Previous", PlayerCommandId.QueuePrevious, center - transport, middle, button, icon);
        DrawPlay(target, brushes, center - play / 2, middle, play);
        DrawButton(target, brushes, "Next", PlayerCommandId.QueueNext, center + play / 2 + gap, middle, button, icon);
        if (withSkips) DrawButton(target, brushes, "Forward10Sec", PlayerCommandId.SkipForward, center + transport + gap, middle, button, icon);

        DrawButton(target, brushes, _player.IsFullscreen ? "FullscreenExit" : "Fullscreen", PlayerCommandId.ToggleFullscreen, fullscreen, middle, button, icon);
        if (withSlider)
        {
            _volumeTrack = new D2D_RECT_F(fullscreen - 16 * s - slider, middle - 2 * s, fullscreen - 16 * s, middle + 2 * s);
            double volume = _player.MaximumVolume > 0 ? _player.Volume / _player.MaximumVolume : 0;
            DrawTrack(target, brushes, _volumeTrack, _player.IsMuted ? 0 : volume, enabled: true, _drag == DragKind.Volume || IsHovered(HitKind.Volume), knobAlways: true);
            _hits.Add(new(new D2D_RECT_F(_volumeTrack.left - 6 * s, middle - 12 * s, _volumeTrack.right + 6 * s, middle + 12 * s), HitKind.Volume));
        }
        string volumeIcon = VolumeLevels.For(_player.IsMuted, _player.Volume) switch
        {
            VolumeLevel.Mute => "VolumeMute",
            VolumeLevel.Low => "VolumeLow",
            VolumeLevel.Medium => "VolumeMedium",
            _ => "VolumeHigh",
        };
        DrawButton(target, brushes, volumeIcon, PlayerCommandId.ToggleMute, mute, middle, button, icon);
        PublishElements();
    }

    public string Name => "Playback controls";

    public RECT Bounds => ScreenBounds;

    public IReadOnlyList<AccessibleElement> Elements => Volatile.Read(ref _elements);

    protected override nint AccessibilityProvider => (_accessibility ??= new ChromeAccessibilityRoot(this)).Provider;

    public void Invoke(string id)
    {
        string[] parts = id.Split(':', 2);
        string? parameter = parts.Length > 1 ? parts[1] : null;
        if (Enum.TryParse(parts[0], out PlayerCommandId command) && _player.Registry.CanExecute(command, parameter))
            _player.Registry.Execute(command, parameter);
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
                _ => new(hit.Parameter is null ? hit.Command.ToString() : $"{hit.Command}:{hit.Parameter}", ButtonName(hit.Command, hit.Parameter), AccessibleRole.Button, bounds, _player.Registry.CanExecute(hit.Command, hit.Parameter)),
            });
        }
        Volatile.Write(ref _elements, elements);
    }

    private string ButtonName(PlayerCommandId command, string? parameter) => command switch
    {
        PlayerCommandId.ToggleMute => _player.IsMuted ? "Unmute" : "Mute",
        PlayerCommandId.TogglePause => _player.IsPlaying ? "Pause" : "Play",
        PlayerCommandId.SkipBackward => _player.SkipBackwardMenuText,
        PlayerCommandId.SkipForward => _player.SkipForwardMenuText,
        PlayerCommandId.QueuePrevious => "Previous",
        PlayerCommandId.QueueNext => "Next",
        PlayerCommandId.ToggleMediaControls => parameter == "Video" ? "Video adjustments" : "Tracks",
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
            Hit hit = _hits[index];
            if (_player.Registry.CanExecute(hit.Command, hit.Parameter))
                _player.Registry.Execute(hit.Command, hit.Parameter);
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

    // Clear at the top, dark at the bottom, so the controls read over any picture.
    private static void FillShade(ID2D1RenderTarget* target, float width, float height)
    {
        D2D1_GRADIENT_STOP* stops = stackalloc D2D1_GRADIENT_STOP[2];
        stops[0] = new D2D1_GRADIENT_STOP { position = 0, color = Direct2D.Color(0, 0, 0, 0) };
        stops[1] = new D2D1_GRADIENT_STOP { position = 1, color = Direct2D.Color(0, 0, 0, 0.8f) };
        ID2D1GradientStopCollection* collection;
        target->CreateGradientStopCollection(stops, 2, D2D1_GAMMA.D2D1_GAMMA_2_2, D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP, &collection);
        D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES line = new() { startPoint = new(0, 0), endPoint = new(0, height) };
        ID2D1LinearGradientBrush* shade;
        target->CreateLinearGradientBrush(&line, null, collection, &shade);
        D2D_RECT_F all = new(0, 0, width, height);
        target->FillRectangle(&all, (ID2D1Brush*)shade);
        shade->Release();
        collection->Release();
    }

    // White with an orange ring and a dark icon.
    private void DrawPlay(ID2D1RenderTarget* target, Brushes brushes, float left, float middle, float size)
    {
        PlayerCommandId command = PlayerCommandId.TogglePause;
        int index = _hits.Count;
        _hits.Add(new(new D2D_RECT_F(left, middle - size / 2, left + size, middle + size / 2), HitKind.Button, command));
        bool enabled = _player.Registry.CanExecute(command);
        float ring = 3 * Scale, radius = size / 2 - ring / 2;
        D2D1_ELLIPSE circle = new() { point = new(left + size / 2, middle), radiusX = radius, radiusY = radius };
        target->FillEllipse(&circle, brushes.Get(enabled && index == _hover ? Direct2D.Color(0xE6, 0xE6, 0xE6) : Foreground));
        target->DrawEllipse(&circle, brushes.Get(enabled ? Accent : Dimmed), ring, null);
        float icon = 26 * Scale;
        D2D_RECT_F bounds = new(left + (size - icon) / 2, middle - icon / 2, left + (size + icon) / 2, middle + icon / 2);
        Direct2D.DrawIcon(target, PlayerIcons.Get(_player.IsPlaying ? "Pause" : "Play"), bounds, brushes.Get(Direct2D.Color(0, 0, 0, enabled ? 1 : 0.4f)));
    }

    private void DrawButton(ID2D1RenderTarget* target, Brushes brushes, string icon, PlayerCommandId command, float left, float middle, float size, float iconSize, string? parameter = null)
    {
        D2D_RECT_F bounds = new(left, middle - size / 2, left + size, middle + size / 2);
        int index = _hits.Count;
        _hits.Add(new(bounds, HitKind.Button, command, parameter));
        bool enabled = _player.Registry.CanExecute(command, parameter);
        if (enabled && index == _hover)
        {
            D2D1_ELLIPSE circle = new() { point = new((bounds.left + bounds.right) / 2, middle), radiusX = size / 2, radiusY = size / 2 };
            target->FillEllipse(&circle, brushes.Get(HoverFill));
        }
        float inset = (size - iconSize) / 2;
        D2D_RECT_F iconBounds = new(bounds.left + inset, bounds.top + inset, bounds.right - inset, bounds.bottom - inset);
        Direct2D.DrawIcon(target, PlayerIcons.Get(icon), iconBounds, brushes.Get(enabled ? Foreground : Dimmed));
    }

    private void DrawTrack(ID2D1RenderTarget* target, Brushes brushes, D2D_RECT_F track, double value, bool enabled, bool active, bool knobAlways)
    {
        float radius = (track.bottom - track.top) / 2;
        D2D1_ROUNDED_RECT whole = new() { rect = track, radiusX = radius, radiusY = radius };
        target->FillRoundedRectangle(&whole, brushes.Get(enabled ? Track : Dimmed));
        if (!enabled) return;
        float x = track.left + (float)Math.Clamp(value, 0, 1) * (track.right - track.left);
        D2D1_ROUNDED_RECT played = new() { rect = new D2D_RECT_F(track.left, track.top, x, track.bottom), radiusX = radius, radiusY = radius };
        target->FillRoundedRectangle(&played, brushes.Get(Accent));
        if (!active && !knobAlways) return;
        float thumb = (active ? 7 : 5) * Scale;
        D2D1_ELLIPSE knob = new() { point = new(x, (track.top + track.bottom) / 2), radiusX = thumb, radiusY = thumb };
        target->FillEllipse(&knob, brushes.Get(Foreground));
    }

    private void DrawTime(ID2D1RenderTarget* target, Brushes brushes, string text, D2D_RECT_F bounds, DWRITE_TEXT_ALIGNMENT alignment)
    {
        IDWriteTextFormat* format = TimeFormat();
        format->SetTextAlignment(alignment);
        fixed (char* characters = text)
            target->DrawText(characters, (uint)text.Length, format, &bounds, brushes.Get(Foreground), D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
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
}
