using System.Globalization;
using Conic.ViewModels;
using Conic.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal abstract class RowView
{
    protected RowView(Window page, SettingRow row, SettingsViewModel settings)
    {
        (Row, Settings) = (row, settings);
        Card = new Card(page);
    }

    public SettingRow Row { get; }

    protected SettingsViewModel Settings { get; }

    /// <summary>The row's panel; its controls are created in it.</summary>
    protected Card Card { get; }

    public bool IsShown { get; private set; } = true;

    protected abstract IEnumerable<Control> Inputs { get; }

    public bool Refresh()
    {
        bool shown = Row.IsVisible(Settings);
        bool changed = shown != IsShown;
        if (changed)
        {
            IsShown = shown;
            Card.IsVisible = shown;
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

    /// <summary>Places the card in the page; returns its height.</summary>
    public int Arrange(int x, int y, int width)
    {
        int padding = Card.Scale(16), top = Card.Scale(12), inner = width - 2 * padding;
        int height = Measure(inner);
        int cardHeight = Math.Max(Card.Scale(64), height + 2 * top);
        Place(padding, (cardHeight - height) / 2, inner, height);
        Card.SetBounds(x, y, width, cardHeight);
        return cardHeight;
    }

    /// <summary>The content's height at this width.</summary>
    protected abstract int Measure(int width);

    protected abstract void Place(int x, int y, int width, int height);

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

// The name, its badge and help on the left; the input on the right.
internal abstract class LabeledView : RowView
{
    private readonly Label? _badge;
    private readonly Label? _help;
    private readonly Label _label;
    private int _helpHeight;

    protected LabeledView(Window page, SettingRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        // The label last: an input is named after the label just before it.
        if (row.Badge is { Length: > 0 } badge) _badge = new Label(Card, badge) { IsSecondaryText = true };
        if (row.Help is { Length: > 0 } help) _help = new Label(Card, help, wrap: true) { IsSecondaryText = true };
        _label = new Label(Card, row.Label);
    }

    protected virtual int InputWidth(int width) => Math.Min(Card.Scale(260), width * 2 / 5);

    protected abstract int InputHeight { get; }

    protected abstract void PlaceInput(int x, int y, int width);

    protected override int Measure(int width)
    {
        _helpHeight = _help?.MeasureText(wrapWidth: Columns(width).Left).cy ?? 0;
        return Math.Max(Card.Scale(22) + _helpHeight, InputHeight);
    }

    protected override void Place(int x, int y, int width, int height)
    {
        int line = Card.Scale(22), gap = Card.Scale(16), space = Card.Scale(8);
        (int left, int input) = Columns(width);
        PlaceInput(x + left + gap, y + (height - InputHeight) / 2, input);
        int top = y + (height - line - _helpHeight) / 2;
        int badgeWidth = _badge?.MeasureText().cx ?? 0;
        int labelWidth = Math.Min(_label.MeasureText().cx, left - (badgeWidth > 0 ? badgeWidth + space : 0));
        _label.SetBounds(x, top, labelWidth, line);
        _badge?.SetBounds(x + labelWidth + space, top, badgeWidth, line);
        _help?.SetBounds(x, top + line, left, _helpHeight);
    }

    private (int Left, int Input) Columns(int width)
    {
        int gap = Card.Scale(16), inputWidth = InputWidth(width);
        int left = Math.Max(Card.Scale(80), width - inputWidth - gap);
        return (left, Math.Min(inputWidth, width - left - gap));
    }
}

internal sealed class ToggleView : LabeledView
{
    private readonly ToggleRow _row;
    private readonly CheckBox _switch;

    public ToggleView(Window page, ToggleRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _switch = new CheckBox(Card, row.Label, isSwitch: true);
        _switch.Changed += value => _row.Set(Settings, value);
    }

    protected override IEnumerable<Control> Inputs => [_switch];

    protected override void Read()
    {
        bool value = _row.Get(Settings);
        if (_switch.IsChecked != value) _switch.IsChecked = value;
    }

    protected override int InputWidth(int width) => _switch.PreferredWidth;

    protected override int InputHeight => Card.Scale(32);

    protected override void PlaceInput(int x, int y, int width) => _switch.SetBounds(x, y, width, InputHeight);
}

internal sealed class ChoiceView : LabeledView
{
    private readonly ChoiceRow _row;
    private readonly ComboBox _box;
    private IReadOnlyList<object> _options = [];

    public ChoiceView(Window page, ChoiceRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _box = new ComboBox(Card);
        _box.SelectionChanged += index =>
        {
            if (index >= 0 && index < _options.Count) _row.Set(Settings, _options[index]);
        };
    }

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

    protected override int InputHeight => _box.ClosedHeight;

    protected override void PlaceInput(int x, int y, int width) => _box.SetBounds(x, y, width, 0);
}

internal sealed class NumberView : LabeledView
{
    private readonly NumberRow _row;
    private readonly NumberBox _box;

    public NumberView(Window page, NumberRow row, SettingsViewModel settings) : base(page, row, settings)
    {
        _row = row;
        _box = new NumberBox(Card, row.Minimum, row.Maximum, row.Increment);
        _box.Committed += value => _row.Set(Settings, value);
    }

    protected override IEnumerable<Control> Inputs => [_box];

    protected override void Read()
    {
        _box.Maximum = _row.MaximumFor(Settings);
        // Keep what the user is typing.
        if (GetFocus() != _box.Handle) _box.Value = _row.Get(Settings);
    }

    protected override int InputHeight => Card.Scale(24);

    protected override void PlaceInput(int x, int y, int width) => _box.SetBounds(x, y, Math.Min(width, Card.Scale(120)), InputHeight);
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
        _slider = new Slider(Card, Steps);
        _value = new Label(Card, string.Empty, alignRight: true);
        _slider.Dragging += position => _value.Text = Display(ValueAt(position), _row.Format);
        _slider.Changed += position => _row.Set(Settings, ValueAt(position));
    }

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

    protected override int InputHeight => Card.Scale(28);

    protected override void PlaceInput(int x, int y, int width)
    {
        int valueWidth = Card.Scale(56);
        _slider.SetBounds(x, y, width - valueWidth, InputHeight);
        _value.SetBounds(x + width - valueWidth, y + Card.Scale(2), valueWidth, Card.Scale(24));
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
        _box = new TextBox(Card, password: row.IsPassword);
        if (row.Placeholder is { } placeholder) _box.Placeholder = placeholder;
        _box.Committed += text => _row.Set(Settings, text);
        if (row.IsColor)
        {
            _choose = new Button(Card, "Choose…");
            _choose.Click += ChooseColor;
        }
    }

    protected override IEnumerable<Control> Inputs => new Control?[] { _box, _choose }.OfType<Control>();

    protected override void Read()
    {
        if (GetFocus() != _box.Handle) _box.SetText(_row.Get(Settings));
    }

    protected override int InputHeight => Card.Scale(24);

    protected override void PlaceInput(int x, int y, int width)
    {
        if (_choose is null)
        {
            _box.SetBounds(x, y, width, InputHeight);
            return;
        }
        int button = Card.Scale(84), gap = Card.Scale(8);
        _box.SetBounds(x, y, width - button - gap, InputHeight);
        _choose.SetBounds(x + width - button, y, button, InputHeight);
    }

    private void ChooseColor()
    {
        uint* custom = stackalloc uint[16];
        CHOOSECOLORW choose = new()
        {
            lStructSize = (uint)sizeof(CHOOSECOLORW),
            hwndOwner = GetAncestor(Card.Handle, GA.GA_ROOT),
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
        _button = new Button(Card, row.ButtonText);
        _button.Click += Run;
    }

    protected override IEnumerable<Control> Inputs => [_button];

    protected override bool IsEnabled() => base.IsEnabled() && _row.Command(Settings)?.CanExecute(null) == true;

    protected override void Read() { }

    protected override int InputHeight => Card.Scale(26);

    protected override void PlaceInput(int x, int y, int width) =>
        _button.SetBounds(x, y, Math.Min(width, _button.MeasureText().cx + Card.Scale(32)), InputHeight);

    private void Run()
    {
        if (_row.Command(Settings) is not { } command || !command.CanExecute(null)) return;
        if (_row.Confirmation is { } question)
        {
            int answer;
            fixed (char* text = question, caption = "Settings")
                answer = MessageBoxW(GetAncestor(Card.Handle, GA.GA_ROOT), text, caption, MB.MB_YESNO | MB.MB_ICONQUESTION | MB.MB_DEFBUTTON2);
            if (answer != IDYES) return;
        }
        command.Execute(null);
        Refresh();
    }
}
