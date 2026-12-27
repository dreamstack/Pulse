using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pulse.App.Controls;

internal static class ProcessIcons
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<ImageSource?>>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Loads = new(2);

    public static Task<ImageSource?> Load(string path)
    {
        if (!System.IO.Path.IsPathFullyQualified(path) || path.Length < 3 || path[1] != ':' ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<ImageSource?>(null);
        }
        if (Cache.TryGetValue(path, out var cached))
            return cached.Value;
        if (Cache.Count >= 512)
            return Task.FromResult<ImageSource?>(null);
        return Cache.GetOrAdd(path, key => new Lazy<Task<ImageSource?>>(() => Extract(key))).Value;
    }

    private static async Task<ImageSource?> Extract(string path)
    {
        await Loads.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                try
                {
                    // Only local executables. Avoid shell icon handlers on UNC paths or mapped drives.
                    var volume = new System.IO.DriveInfo(path[..3]);
                    if (volume.DriveType is not (System.IO.DriveType.Fixed or System.IO.DriveType.Removable))
                        return null;
                    using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if (icon is null)
                        return null;
                    var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    image.Freeze();
                    return (ImageSource)image;
                }
                catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
                    or System.Runtime.InteropServices.ExternalException)
                {
                    return null;
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            Loads.Release();
        }
    }
}
