using System.Globalization;
using Pulse.Core;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pulse.App.Controls;

internal static class Ui
{
    public static readonly FontFamily Font = new("Segoe UI Variable, Segoe UI");
    public const string Pulse = "M 1,12 L 4,7 Q 5,5 6,8 L 8,16 Q 9,18 10,14 L 14,2 Q 15,-1 16,3 L 19,14 Q 20,16 21,13 L 23,9 L 27,9";
    public const string Alert = "M 10,2 L 19,18 L 1,18 Z M 10,7 L 10,12 M 10,14.5 L 10,15";
    public const string Close = "M 1,1 L 11,11 M 11,1 L 1,11";
    public const string Minimize = "M 1,6 L 11,6";
    public const string Maximize = "M 1,1 L 11,1 L 11,11 L 1,11 Z";
    public const string Restore = "M 1,4 L 8,4 L 8,11 L 1,11 Z M 4,4 L 4,1 L 11,1 L 11,8 L 8,8";
    public const string Expand = "M 2,10 L 10,2 M 6,2 L 10,2 L 10,6 M 2,6 L 2,10 L 6,10";
    public const string Collapse = "M 1,8 L 6,3 L 11,8";
    public const string Down = "M 1,3 L 6,8 L 11,3";
    public const string Right = "M 3,1 L 8,6 L 3,11";
    public const string Pin = "M 2,3 L 9,3 L 7.5,5 L 7.5,8 L 9,10 L 2,10 L 3.5,8 L 3.5,5 Z M 5.5,10 L 5.5,14";
    public const string Settings = "\uE713";
    public const string GenericApp = "M 1,2 L 15,2 L 15,14 L 1,14 Z M 1,5 L 15,5 M 4,8 L 7,8 M 4,11 L 10,11";

    public static void Color(FrameworkElement element, DependencyProperty property, string key) =>
        element.SetResourceReference(property, "Pulse." + key);

    public static Brush Brush(FrameworkElement element, string key) =>
        (Brush?)element.TryFindResource("Pulse." + key) ?? Brushes.Transparent;

    public static TextBlock Label(string value = "", double size = 14, string brush = "Text", FontWeight? weight = null)
    {
        var label = new TextBlock { Text = value, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Color(label, TextBlock.ForegroundProperty, brush);
        Typography.SetNumeralAlignment(label, FontNumeralAlignment.Tabular);
        return label;
    }

    public static void Name(FrameworkElement element, string name)
    {
        AutomationProperties.SetName(element, name);
        element.ToolTip = name;
        ToolTipService.SetShowOnDisabled(element, true);
    }

    public static Viewbox Fit(TextBlock text) => new()
    {
        Child = text,
        Stretch = Stretch.Uniform,
        StretchDirection = StretchDirection.DownOnly,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Button Button(string label, Action click, string? style = null)
    {
        var button = new Button { Content = label };
        Name(button, label.Replace("_", "", StringComparison.Ordinal));
        if (style is not null)
            button.SetResourceReference(FrameworkElement.StyleProperty, "Pulse." + style);
        button.Click += (_, _) => click();
        return button;
    }

    public static Button IconButton(string name, string geometry, Action click, string brush = "Text", double size = 14)
    {
        var button = Button("", click);
        button.Content = geometry switch
        {
            Settings => new TextBlock { Text = Settings, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 19, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Close => Icon(Close, 10, 10, brush, 2.2),
            _ => Icon(geometry, size, Math.Max(14, size), brush)
        };
        button.Width = 34;
        if (geometry == Close) button.Height = button.Width;
        button.Padding = new Thickness(5);
        Name(button, name);
        return button;
    }

    public static System.Windows.Shapes.Path Icon(string geometry, double width, double height, string brush = "Text", double stroke = 1.65)
    {
        var path = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Width = width, Height = height, Stretch = Stretch.Uniform,
            StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        Color(path, Shape.StrokeProperty, brush);
        return path;
    }

    public static Border Card(UIElement content, Thickness? padding = null)
    {
        var card = new Border { Child = content, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
            Padding = padding ?? new Thickness(14), SnapsToDevicePixels = true };
        Color(card, Border.BackgroundProperty, "Card");
        Color(card, Border.BorderBrushProperty, "Rim");
        return card;
    }

    public static Border Rule()
    {
        var rule = new Border { Height = 1, SnapsToDevicePixels = true };
        Color(rule, Border.BackgroundProperty, "Border");
        return rule;
    }

    public static Grid Grid(params GridLength[] columns)
    {
        var grid = new Grid();
        foreach (var width in columns)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    public static readonly GridLength Auto = GridLength.Auto;
    public static GridLength Star(double factor = 1) => new(factor, GridUnitType.Star);
    public static GridLength Pixels(double size) => new(size);

    public static T Put<T>(Grid grid, T element, int column = 0, int row = 0) where T : UIElement
    {
        System.Windows.Controls.Grid.SetColumn(element, column);
        System.Windows.Controls.Grid.SetRow(element, row);
        grid.Children.Add(element);
        return element;
    }

    public static void Rows(Grid grid, params GridLength[] heights)
    {
        foreach (var height in heights)
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
    }

    public static ScrollViewer Scroll(UIElement content)
    {
        return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    }

    public static string Bytes(long? value, bool binary = true)
    {
        if (value is null or < 0)
            return "—";
        double unit = binary ? 1024 : 1000;
        return Scaled(value.Value, unit, binary ? ["B", "KiB", "MiB", "GiB", "TiB", "PiB"] : ["B", "KB", "MB", "GB", "TB", "PB"]);
    }

    public static string Rate(double? value) => value is not double valid || !double.IsFinite(valid) || valid < 0
        ? "—" : Scaled(valid, 1000, ["B", "KB", "MB", "GB", "TB", "PB"]) + "/s";

    private static string Scaled(double value, double unit, string[] suffixes)
    {
        int exponent = 0;
        while (value >= unit && exponent < suffixes.Length - 1)
        {
            value /= unit;
            exponent++;
        }
        string number = value.ToString(exponent == 0 ? "0" : value < 10 ? "0.##" : "0.#", CultureInfo.CurrentCulture);
        return $"{number} {suffixes[exponent]}";
    }

    public static string Capacity(long? used, long? total)
    {
        const double gib = 1_073_741_824;
        if (used is null or < 0 || total is null or <= 0)
            return $"{Bytes(used)} / {Bytes(total)}";
        return $"{used / gib:0.##} / {total / gib:0.##} GiB";
    }

    public static string Percent(double? value) => value is double valid && valid is >= 0 and <= 100
        ? $"{valid:0.#}%" : "—";

    public static string Degrees(double? value) => value is double valid && double.IsFinite(valid) ? $"{valid:0} °C" : "—";
    public static string Watts(double? value) => value is double valid && double.IsFinite(valid) && valid >= 0 ? $"{valid:0.#} W" : "—";

    public static bool IsStale(Snapshot snapshot, int intervalMs) =>
        snapshot.State == State.Stale ||
        (snapshot.Time != DateTimeOffset.MinValue && DateTimeOffset.UtcNow - snapshot.Time > TimeSpan.FromMilliseconds(3L * intervalMs));
}
