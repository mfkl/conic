using System.Globalization;

namespace Player.Application;

public enum IconLineCap { Round, Flat, Square }

public enum IconLineJoin { Round, Miter, Bevel }

/// <summary>
/// One layer of a 24x24 icon: an SVG-style path, filled and/or stroked in
/// the icon's color. Round caps and joins unless the design says otherwise.
/// </summary>
public sealed record IconLayer(
    string Data,
    bool Fill = false,
    double StrokeThickness = 0,
    IconLineCap Cap = IconLineCap.Round,
    IconLineJoin Join = IconLineJoin.Round,
    bool EvenOdd = false)
{
    private IReadOnlyList<PathCommand>? _commands;

    /// <summary>The path as absolute commands, parsed once.</summary>
    public IReadOnlyList<PathCommand> Commands => _commands ??= IconPath.Parse(Data);
}

public sealed record IconData(IReadOnlyList<IconLayer> Layers);

/// <summary>
/// Conic's icons (the "VLC Redesign" set), shared by every platform: each
/// draws the layers with its own 2D API (Direct2D, Core Graphics, Cairo).
/// </summary>
public static partial class PlayerIcons
{
    /// <summary>The artwork's width and height.</summary>
    public const double Size = 24;

    private static Dictionary<string, IconData>? s_all;

    public static IReadOnlyDictionary<string, IconData> All => s_all ??= Generated();

    public static IconData Get(string name) =>
        All.TryGetValue(name, out IconData? icon) ? icon : throw new KeyNotFoundException($"No icon named {name}.");
}

public enum PathCommandKind { MoveTo, LineTo, CubicTo, ArcTo, Close }

/// <summary>
/// An absolute path command. CubicTo uses (X1, Y1), (X2, Y2) as control
/// points; ArcTo uses X1 and Y1 as the radii, X2 as the rotation in
/// degrees, and the flags. Every command ends at (X, Y).
/// </summary>
public readonly record struct PathCommand(
    PathCommandKind Kind,
    double X,
    double Y,
    double X1 = 0,
    double Y1 = 0,
    double X2 = 0,
    double Y2 = 0,
    bool LargeArc = false,
    bool Sweep = false);

/// <summary>Parses the SVG path data the icons use: M, L, H, V, C, A, Z, absolute or relative.</summary>
public static class IconPath
{
    public static IReadOnlyList<PathCommand> Parse(string data)
    {
        List<PathCommand> commands = [];
        Reader reader = new(data);
        char command = 'M';
        double x = 0, y = 0, startX = 0, startY = 0;
        while (reader.SkipSeparators())
        {
            if (char.IsLetter(reader.Peek()))
                command = reader.Next();
            else if (command is 'Z' or 'z')
                throw new FormatException($"Numbers after Z in \"{data}\".");
            bool relative = char.IsLower(command);
            double originX = relative ? x : 0, originY = relative ? y : 0;
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    x = originX + reader.Number();
                    y = originY + reader.Number();
                    startX = x;
                    startY = y;
                    commands.Add(new(PathCommandKind.MoveTo, x, y));
                    // Pairs after a move are lines.
                    command = relative ? 'l' : 'L';
                    break;
                case 'L':
                    x = originX + reader.Number();
                    y = originY + reader.Number();
                    commands.Add(new(PathCommandKind.LineTo, x, y));
                    break;
                case 'H':
                    x = originX + reader.Number();
                    commands.Add(new(PathCommandKind.LineTo, x, y));
                    break;
                case 'V':
                    y = originY + reader.Number();
                    commands.Add(new(PathCommandKind.LineTo, x, y));
                    break;
                case 'C':
                    double x1 = originX + reader.Number(), y1 = originY + reader.Number();
                    double x2 = originX + reader.Number(), y2 = originY + reader.Number();
                    x = originX + reader.Number();
                    y = originY + reader.Number();
                    commands.Add(new(PathCommandKind.CubicTo, x, y, x1, y1, x2, y2));
                    break;
                case 'A':
                    double radiusX = reader.Number(), radiusY = reader.Number(), rotation = reader.Number();
                    bool largeArc = reader.Flag(), sweep = reader.Flag();
                    x = originX + reader.Number();
                    y = originY + reader.Number();
                    commands.Add(new(PathCommandKind.ArcTo, x, y, radiusX, radiusY, rotation, 0, largeArc, sweep));
                    break;
                case 'Z':
                    commands.Add(new(PathCommandKind.Close, startX, startY));
                    x = startX;
                    y = startY;
                    break;
                default:
                    throw new FormatException($"Unsupported path command '{command}' in \"{data}\".");
            }
        }
        return commands;
    }

    private ref struct Reader(string text)
    {
        private int _index;

        public readonly char Peek() => text[_index];

        public char Next() => text[_index++];

        /// <summary>Skips spaces and commas; false at the end.</summary>
        public bool SkipSeparators()
        {
            while (_index < text.Length && (char.IsWhiteSpace(text[_index]) || text[_index] == ','))
                _index++;
            return _index < text.Length;
        }

        public bool Flag()
        {
            SkipSeparators();
            char flag = Next();
            return flag switch
            {
                '0' => false,
                '1' => true,
                _ => throw new FormatException($"Arc flag expected at {_index - 1} in \"{text}\"."),
            };
        }

        public double Number()
        {
            if (!SkipSeparators())
                throw new FormatException($"Number expected at the end of \"{text}\".");
            int start = _index;
            if (text[_index] is '+' or '-') _index++;
            bool dot = false, exponent = false;
            while (_index < text.Length)
            {
                char c = text[_index];
                if (char.IsAsciiDigit(c)) { _index++; continue; }
                // "1.5.5" is 1.5 then .5.
                if (c == '.' && !dot && !exponent) { dot = true; _index++; continue; }
                if (c is 'e' or 'E' && !exponent)
                {
                    exponent = true;
                    _index++;
                    if (_index < text.Length && text[_index] is '+' or '-') _index++;
                    continue;
                }
                break;
            }
            if (_index == start)
                throw new FormatException($"Number expected at {start} in \"{text}\".");
            return double.Parse(text.AsSpan(start, _index - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
