using System.Globalization;
using Conic.ViewModels;
using Conic.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal abstract class RowView
{
    protected RowView(SettingRow row, SettingsViewModel settings) => (Row, Settings) = (row, settings);

    public SettingRow Row { get; }

    protected SettingsViewModel Settings { get; }

    public bool IsShown { get; private set; } = true;

    protected abstract IEnumerable<Control> Controls { get; }

    protected abstract IEnumerable<Control> Inputs { get; }

    public bool Refresh()
    {
        bool shown = Row.IsVisible(Settings);
        bool changed = shown != IsShown;
        if (changed)
        {
            IsShown = shown;
            foreach (Control control in Controls)
                control.IsVisible = shown;
        }
        if (shown)
        {
            bool enabled = IsEnabled();
            foreach (Control input in Inputs)
            {
                if (input.IsEnabled != enabled) input.IsEnabled = enabled;
            }
            Read();
        }
        return changed;
    }

    public abstract int Arrange(int x, int y, int width);

    public void Destroy()
    {
        foreach (Control control in Controls)
            control.Destroy();
    }

    protected virtual bool IsEnabled() => Row.IsEnabled(Settings);

    protected abstract void Read();

    public static RowView Create(Window page, SettingRow row, SettingsViewModel settings) => row switch
    {
        ToggleRow toggle => new ToggleView(page, toggle, settings),
        ChoiceRow choice => new ChoiceView(page, choice, settings),
        NumberRow number => new NumberView(page, number, settings),
        SliderRow slider => new SliderView(page, slider, settings),
        TextRow text => new TextView(page, text, settings),
        ActionRow action => new ActionView(page, action, settings),
        _ => throw new NotSupportedException($"{row.Label}: no Windows controls for {row.GetType().Name}."),
    };

    protected static string Display(double value, string format) => string.Format(CultureInfo.CurrentCulture, format, value);
}

internal abstract class LabeledView : RowView
{
    private readonly Label? _badge;
    private readonly Label? _help;
    private readonly Label _label;

    protected LabeledView(Window page, SettingRow row, SettingsViewModel settings) : base(row, settings)
    {
        Page = page;
        // The label last: an input is named after the label just before it.
        if (row.Badge is { Length: > 0 } badge) _badge = new Label(page, badge) { IsSecondaryText = true };
        if (row.Help is { Length: > 0 } help) _help = new Label(page, help, wrap: true) { IsSecondaryText = true };
        _label = new Label(page, row.Label);
    }

    protected Window Page { get; }

    protected IEnumerable<Control> LabelControls => new Control?[] { _badge, _help, _label }.OfType<Control>();

    protected virtual int InputWidth(int width) => Math.Min(Page.Scale(260), width * 2 / 5);

    protected abstract int PlaceInput(int x, int y, int width);

    public override int Arrange(int x, int y, int width)
    {
        int line = Page.Scale(24), gap = Page.Scale(16), space = Page.Scale(8);
        int inputWidth = InputWidth(width);
        int left = Math.Max(Page.Scale(80), width - inputWidth - gap);
        int badgeWidth = _badge?.MeasureText().cx ?? 0;
        int labelWidth = Math.Min(_label.MeasureText().cx, left - (badgeWidth > 0 ? badgeWidth + space : 0));
        _label.SetBounds(x, y, labelWidth, line);
        _badge?.SetBounds(x + labelWidth + space, y, badgeWidth, line);
        int height = line;
        if (_help is not null)
        {
            int helpHeight = _help.MeasureText(wrapWidth: left).cy;
            _help.SetBounds(x, y + line, left, helpHeight);
            height += helpHeight;
        }
        int input = PlaceInput(x + left + gap, y, Math.Min(inputWidth, width - left - gap));
        return Math.Max(height, input);
    }
}

internal sealed class ToggleView : RowView
{
    private readonly ToggleRow _row;
    private readonly Window _page;
    private readonly Label? _badge;
    private readonly Label? _help;
    private readonly CheckBox _box;

    public ToggleView(Window page, ToggleRow row, SettingsViewModel settings) : base(row, settings)
    {
        (_row, _page) = (row, page);
        if (row.Badge is { Length: > 0 } badge) _badge = new Label(page, badge) { IsSecondaryText = true };
        if (row.Help is { Length: > 0 } help) _help = new Label(page, help, wrap: true) { IsSecondaryText = true };
        _box = new CheckBox(page, row.Label);
        _box.Changed += value => _row.Set(Settings, value);
    }

    protected override IEnumerable<Control> Controls => new Control?[] { _badge, _help, _box }.OfType<Control>();

    protected override IEnumerable<Control> Inputs => [_box];

    protected override void Read()
    {
        bool value = _row.Get(Settings);
        if (_box.IsChecked != value) _box.IsChecked = value;
    }

    public override int Arrange(int x, int y, int width)
    {
        int line = _page.Scale(24), space = _page.Scale(8), indent = _page.Scale(22);
        int badgeWidth = _badge?.MeasureText().cx ?? 0;
        int boxWidth = Math.Min(_box.PreferredWidth, width - (badgeWidth > 0 ? badgeWidth + space : 0));
        _box.SetBounds(x, y, boxWidth, line);
        _badge?.SetBounds(x + boxWidth + space, y, badgeWidth, line);
        int height = line;
        if (_help is not null)
        {
            int helpHeight = _help.MeasureText(wrapWidth: width - indent).cy;
            _help.SetBounds(x + indent, y + line, width - indent, helpHeight);
            height += helpHeight;
        }
        return height;
    }
}

internal sealed class ChoiceView : LabeledView
{
    private readonly ChoiceRow _row;
    private readonly ComboBox _box;
    private IReadOnlyList<object> _options = [];

    public ChoiceView(Window page, ChoiceRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _box = new ComboBox(page);
        _box.SelectionChanged += index =>
        {
            if (index >= 0 && index < _options.Count) _row.Set(Settings, _options[index]);
        };
    }

    protected override IEnumerable<Control> Controls => [.. LabelControls, _box];

    protected override IEnumerable<Control> Inputs => [_box];

    protected override void Read()
    {
        _options = _row.Options(Settings);
        _box.SetItems(_options.Select(ChoiceRow.OptionLabel).ToArray());
        object? selected = _row.Get(Settings);
        int index = -1;
        for (int i = 0; i < _options.Count; i++)
        {
            if (Equals(_options[i], selected)) { index = i; break; }
        }
        _box.SelectedIndex = index;
    }

    protected override int PlaceInput(int x, int y, int width)
    {
        _box.SetBounds(x, y, width, 0);
        return _box.ClosedHeight;
    }
}

internal sealed class NumberView : LabeledView
{
    private readonly NumberRow _row;
    private readonly NumberBox _box;

    public NumberView(Window page, NumberRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _box = new NumberBox(page, row.Minimum, row.Maximum, row.Increment);
        _box.Committed += value => _row.Set(Settings, value);
    }

    protected override IEnumerable<Control> Controls => [.. LabelControls, _box];

    protected override IEnumerable<Control> Inputs => [_box];

    protected override void Read()
    {
        _box.Maximum = _row.MaximumFor(Settings);
        // Keep what the user is typing.
        if (GetFocus() != _box.Handle) _box.Value = _row.Get(Settings);
    }

    protected override int PlaceInput(int x, int y, int width)
    {
        int height = Page.Scale(24);
        _box.SetBounds(x, y, Math.Min(width, Page.Scale(120)), height);
        return height;
    }
}

internal sealed class SliderView : LabeledView
{
    private const int Steps = 1000;
    private readonly SliderRow _row;
    private readonly Slider _slider;
    private readonly Label _value;

    public SliderView(Window page, SliderRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _slider = new Slider(page, Steps);
        _value = new Label(page, string.Empty, alignRight: true);
        _slider.Dragging += position => _value.Text = Display(ValueAt(position), _row.Format);
        _slider.Changed += position => _row.Set(Settings, ValueAt(position));
    }

    protected override IEnumerable<Control> Controls => [.. LabelControls, _slider, _value];

    protected override IEnumerable<Control> Inputs => [_slider];

    protected override void Read()
    {
        double value = _row.Get(Settings);
        if (!_slider.IsDragging)
        {
            _slider.Value = (int)Math.Round((value - _row.Minimum) / (_row.Maximum - _row.Minimum) * Steps);
            string text = Display(value, _row.Format);
            if (_value.Text != text) _value.Text = text;
        }
    }

    protected override int PlaceInput(int x, int y, int width)
    {
        int valueWidth = Page.Scale(56), height = Page.Scale(28);
        _slider.SetBounds(x, y - Page.Scale(2), width - valueWidth, height);
        _value.SetBounds(x + width - valueWidth, y, valueWidth, Page.Scale(24));
        return height;
    }

    private double ValueAt(int position) => _row.Minimum + (_row.Maximum - _row.Minimum) * position / Steps;
}

internal sealed unsafe class TextView : LabeledView
{
    private readonly TextRow _row;
    private readonly TextBox _box;
    private readonly Button? _choose;

    public TextView(Window page, TextRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _box = new TextBox(page, password: row.IsPassword);
        if (row.Placeholder is { } placeholder) _box.Placeholder = placeholder;
        _box.Committed += text => _row.Set(Settings, text);
        if (row.IsColor)
        {
            _choose = new Button(page, "Choose…");
            _choose.Click += ChooseColor;
        }
    }

    protected override IEnumerable<Control> Controls => _choose is null ? [.. LabelControls, _box] : [.. LabelControls, _box, _choose];

    protected override IEnumerable<Control> Inputs => new Control?[] { _box, _choose }.OfType<Control>();

    protected override void Read()
    {
        if (GetFocus() != _box.Handle) _box.SetText(_row.Get(Settings));
    }

    protected override int PlaceInput(int x, int y, int width)
    {
        int height = Page.Scale(24);
        if (_choose is null)
        {
            _box.SetBounds(x, y, width, height);
            return height;
        }
        int button = Page.Scale(84), gap = Page.Scale(8);
        _box.SetBounds(x, y, width - button - gap, height);
        _choose.SetBounds(x + width - button, y, button, height);
        return height;
    }

    private void ChooseColor()
    {
        uint* custom = stackalloc uint[16];
        CHOOSECOLORW choose = new()
        {
            lStructSize = (uint)sizeof(CHOOSECOLORW),
            hwndOwner = GetAncestor(Page.Handle, GA.GA_ROOT),
            lpCustColors = (COLORREF*)custom,
            Flags = 0x1 | 0x2, // CC_RGBINIT | CC_FULLOPEN
        };
        if (ParseColor(_box.Text) is { } current) choose.rgbResult = current;
        if (!ChooseColorW(&choose)) return;
        uint value = choose.rgbResult;
        string text = $"#{value & 0xFF:X2}{(value >> 8) & 0xFF:X2}{(value >> 16) & 0xFF:X2}";
        _box.SetText(text);
        _row.Set(Settings, text);
    }

    private static COLORREF? ParseColor(string text)
    {
        text = text.Trim().TrimStart('#');
        if (text.Length != 6 || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return null;
        return RGB((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}

internal sealed unsafe class ActionView : LabeledView
{
    private readonly ActionRow _row;
    private readonly Button _button;

    public ActionView(Window page, ActionRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _button = new Button(page, row.ButtonText);
        _button.Click += Run;
    }

    protected override IEnumerable<Control> Controls => [.. LabelControls, _button];

    protected override IEnumerable<Control> Inputs => [_button];

    protected override bool IsEnabled() => base.IsEnabled() && _row.Command(Settings)?.CanExecute(null) == true;

    protected override void Read() { }

    protected override int PlaceInput(int x, int y, int width)
    {
        int height = Page.Scale(26);
        _button.SetBounds(x, y - Page.Scale(1), Math.Min(width, _button.MeasureText().cx + Page.Scale(32)), height);
        return height;
    }

    private void Run()
    {
        if (_row.Command(Settings) is not { } command || !command.CanExecute(null)) return;
        if (_row.Confirmation is { } question)
        {
            int answer;
            fixed (char* text = question, caption = "Settings")
                answer = MessageBoxW(GetAncestor(Page.Handle, GA.GA_ROOT), text, caption, MB.MB_YESNO | MB.MB_ICONQUESTION | MB.MB_DEFBUTTON2);
            if (answer != IDYES) return;
        }
        command.Execute(null);
        Refresh();
    }
}
