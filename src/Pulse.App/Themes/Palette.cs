using System.Windows;
using System.Windows.Media;

namespace Pulse.App.Themes;

internal static class Palette
{
    private static bool installed;

    public static void Install()
    {
        var app = Application.Current ?? throw new InvalidOperationException("Create Application before installing the Pulse theme.");
        if (installed)
            return;

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Pulse;component/Themes/Pulse.xaml", UriKind.Relative)
        });
        installed = true;
        Apply(false);
    }

    public static readonly (string Name, string Accent, string Secondary, string Tertiary)[] Options =
    [
        ("Mint", "#69EFBA", "#70BEF7", "#C39AF3"), ("Lagoon", "#47DBE4", "#A5A2FF", "#FFBB88"),
        ("Sky", "#76BBFF", "#62E5CC", "#E6A0F7"), ("Iris", "#A39AFF", "#62DDFA", "#FFA6BA"),
        ("Orchid", "#D7A1FF", "#70DEE9", "#FFB27C"), ("Rose", "#FF92C0", "#A7A9FF", "#64E5CB"),
        ("Coral", "#FF9485", "#7CD7FF", "#F4CB7D"), ("Amber", "#FFBF6B", "#7CD5D6", "#D6ABFF"),
        ("Citrus", "#D3EB74", "#FFAA84", "#79CAFF"), ("Frost", "#DEE9FA", "#8AEADB", "#BAAFFD")
    ];

    public static string Normalize(string? value) => value is { Length: 7 } && value[0]=='#' &&
        value.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0
        ? value.ToUpperInvariant() : Options[0].Accent;
    internal static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);
    private static Color Blend(Color a, Color b, double amount, byte alpha=255)
    {
        byte Mix(byte from, byte to) => (byte)Math.Round(from + (to-from)*amount);
        return Color.FromArgb(alpha,Mix(a.R,b.R),Mix(a.G,b.G),Mix(a.B,b.B));
    }

    public static void Apply(bool highContrast, string? color = null, bool glass = false)
    {
        if (Application.Current is not { } app) return;
        bool contrast = highContrast || SystemParameters.HighContrast;
        var hex = Normalize(color);
        glass &= !contrast;
        var r = app.Resources;
        var scheme = Options.FirstOrDefault(p=>p.Accent==hex);
        var accent = Parse(hex);
        // Keep custom dark hues legible on dark cards.
        double light = .2126*accent.R + .7152*accent.G + .0722*accent.B;
        if(light<160) accent=Blend(accent,Colors.White,(160-light)/(255-light));
        var secondary = Parse(scheme.Secondary ?? (accent.B > accent.R ? "#FFB183" : "#77CCFF"));
        var tertiary = Parse(scheme.Tertiary ?? "#D6ACFF");
        Color Tint(string baseColor, double amount) => Blend(Parse(baseColor),accent,amount);
        Set("Background", Tint("#0B0E16",.04), SystemColors.WindowBrush);
        Set("Surface", Tint("#111520",.05), SystemColors.WindowBrush);
        Set("Raised", Tint("#1A1E2A",.065), SystemColors.ControlBrush);
        Set("Border", Tint("#323744",.105), SystemColors.WindowTextBrush);
        Set("GridLine", Tint("#252A34",.08), SystemColors.GrayTextBrush);
        Set("Text", Parse("#F4F7FF"), SystemColors.WindowTextBrush);
        Set("Muted", Parse("#B9C5D4"), SystemColors.WindowTextBrush);
        Set("Mint", accent, SystemColors.HighlightBrush);
        Set("OnMint", Parse("#08101A"), SystemColors.HighlightTextBrush);
        Set("Cpu", secondary, SystemColors.WindowTextBrush);
        Set("Ram", tertiary, SystemColors.WindowTextBrush);
        Set("Selected", Tint("#111622",.18), SystemColors.ControlBrush);
        Set("DangerSurface", Parse("#351E23"), SystemColors.ControlBrush);
        Set("DangerBorder", Parse("#74333D"), SystemColors.WindowTextBrush);
        Set("Warning", Parse("#BC162B"), SystemColors.HighlightBrush);
        Set("WarningText", Parse("#FF9395"), SystemColors.WindowTextBrush);
        Set("OnWarning", Colors.White, SystemColors.HighlightTextBrush);
        Set("FocusBrush", Blend(accent, Colors.White, .3), SystemColors.WindowTextBrush);
        if (glass)
        {
            var dark = Parse("#0A0E1A");
            var backdrop = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(1,1) };
            backdrop.GradientStops.Add(new(Blend(dark,accent,.22,155),0));
            backdrop.GradientStops.Add(new(Blend(dark,accent,.018,144),.48));
            backdrop.GradientStops.Add(new(Blend(dark,secondary,.17,151),1));
            backdrop.Freeze();
            r["Pulse.WindowTint"] = backdrop;
            var card = new LinearGradientBrush(Blend(dark,accent,.085,158),Blend(dark,secondary,.055,146),77);
            card.Freeze();
            r["Pulse.Card"] = card;
            Set("Rim", Parse("#32FFFFFF"), SystemColors.WindowTextBrush);
        }
        else
        {
            r["Pulse.WindowTint"] = r["Pulse.Background"];
            r["Pulse.Card"] = r["Pulse.Surface"];
            r["Pulse.Rim"] = r["Pulse.GridLine"];
        }

        void Set(string key, Color colorValue, Brush systemBrush)
        {
            var brush = new SolidColorBrush(colorValue);
            brush.Freeze();
            r["Pulse." + key] = contrast ? systemBrush : brush;
        }
    }
}
