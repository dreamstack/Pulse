using Pulse.Core;
using System.Windows;
namespace Pulse.App;

public interface IShell
{
    Settings Settings { get; }
    Snapshot Current { get; }
    string? DeviceKey { get; set; } // widget and summary adapter key, updated by lead on first frame
    IReadOnlyList<Volume> Volumes { get; }
    Volume? Drive { get; set; }
    IReadOnlyList<FileEntry> Index { get; }
    string? TempWarning { get; } // null when inactive, otherwise "Temp 18.6 GB"
    ModelList Running { get; }
    event Action? Updated; // UI thread, called whenever any state changes
    void Save();
    void ShowDashboard();
    void ShowTemp();
    void Stop(IReadOnlyList<ProcessReading> members, bool graceful);
    void OpenLocation(string path);
    void RefreshSizes();
    void Unload(Model model);
    FrameworkElement StoragePage { get; }
    FrameworkElement SettingsPage { get; }
    FrameworkElement ModelsPage { get; }
    FrameworkElement TempPanel { get; } // responsive popover contents with own close button and scrolling
}
public interface IDashboard
{
    void Navigate(string tab); // "Overview", "GPU", "Storage", "AI models", "Settings"
    void SetTempOpen(bool open);
}
public interface IWidget
{
    void ApplySettings();
    void ResetPosition();
}
