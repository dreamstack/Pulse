namespace Pulse.Core;

public sealed record Settings
{
    public int Version { get; init; } = 1;
    public int IntervalMs { get; set; } = 1000;
    public int TempGB { get; set; } = 10;
    public bool Alerts { get; set; } = true;
    public int TempMinutes { get; set; } = 15;
    public int AgeHours { get; set; } = 24;
    public Dictionary<string,int> VramAlerts { get; set; } = [];
    public string? AdapterId { get; set; }
    // Older profiles have WidgetVisible=true even when the user never chose a desktop widget.
    public bool FloatingWidget { get; set; }
    public bool TrayShortcut { get; set; }
    public bool Pinned { get; set; } = true;
    public bool Expanded { get; set; }
    public double Opacity { get; set; } = 1;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double CompactWidth { get; set; } = 350;
    public double CompactHeight { get; set; } = 52;
    public double WideWidth { get; set; } = 350;
    public double WideHeight { get; set; } = 490;
    public bool CloseToTray { get; set; } = true;
    public bool ConfirmStop { get; set; } = true;
    public bool HighContrast { get; set; }
    public bool FrostedGlass { get; set; } = true;
    public string Accent { get; set; } = "#69EFBA";
    public List<Root> Sources { get; set; } = [];
    public List<string> Exclusions { get; set; } = [];
    public Dictionary<string,string> ModelRoots { get; set; } = [];
}
