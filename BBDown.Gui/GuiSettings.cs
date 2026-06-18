using System.IO;
using System.Text.Json;
using System.Windows;

namespace BBDown.Gui;

internal sealed class GuiSettings
{
    private const string FileName = "BBDown.Gui.settings.json";
    private static readonly object SettingsLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public WindowPlacement? MainWindow { get; set; }
    public WindowPlacement? ChoiceDialog { get; set; }
    public AppPreferences Preferences { get; set; } = new();

    private static string SettingsPath => Path.Combine(AppContext.BaseDirectory, FileName);

    public static GuiSettings Load()
    {
        lock (SettingsLock)
        {
            return LoadUnsafe();
        }
    }

    public static void Update(Action<GuiSettings> update)
    {
        lock (SettingsLock)
        {
            var settings = LoadUnsafe();
            update(settings);
            SaveUnsafe(settings);
        }
    }

    private static GuiSettings LoadUnsafe()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new GuiSettings();
            return JsonSerializer.Deserialize<GuiSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new GuiSettings();
        }
        catch
        {
            return new GuiSettings();
        }
    }

    private static void SaveUnsafe(GuiSettings settings)
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Settings are a convenience only; the app should still run if the folder is read-only.
        }
    }
}

internal sealed class AppPreferences
{
    public string? Url { get; set; }
    public string? PageSelection { get; set; }
    public string? OutputDirectory { get; set; }
    public string? ExePath { get; set; }
    public int QualityIndex { get; set; } = 0;
    public int ApiIndex { get; set; } = 0;
    public string ThreadCount { get; set; } = "16";
    public bool ManualSelect { get; set; } = true;
    public bool MultiThread { get; set; } = true;
    public bool ForceReplaceHost { get; set; } = true;
    public bool InfoOnly { get; set; }
    public bool DownloadDanmaku { get; set; }
    public bool DownloadSubtitle { get; set; } = true;
    public bool DownloadCover { get; set; } = true;
    public bool Debug { get; set; }
}

internal sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }

    public static WindowPlacement From(Window window)
    {
        var maximized = window.WindowState == WindowState.Maximized;
        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.Width, window.Height)
            : window.RestoreBounds;

        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
        {
            bounds = new Rect(window.Left, window.Top, window.Width, window.Height);
        }

        return new WindowPlacement
        {
            X = (int)bounds.X,
            Y = (int)bounds.Y,
            Width = (int)bounds.Width,
            Height = (int)bounds.Height,
            Maximized = maximized,
        };
    }

    public void ApplyTo(Window window)
    {
        if (Width <= 0 || Height <= 0) return;

        var width = Math.Max(Width, window.MinWidth);
        var height = Math.Max(Height, window.MinHeight);

        var vsLeft = SystemParameters.VirtualScreenLeft;
        var vsTop = SystemParameters.VirtualScreenTop;
        var vsWidth = SystemParameters.VirtualScreenWidth;
        var vsHeight = SystemParameters.VirtualScreenHeight;

        width = Math.Min(width, vsWidth);
        height = Math.Min(height, vsHeight);
        var x = Math.Min(Math.Max(X, vsLeft), vsLeft + vsWidth - width);
        var y = Math.Min(Math.Max(Y, vsTop), vsTop + vsHeight - height);

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = x;
        window.Top = y;
        window.Width = width;
        window.Height = height;
        if (Maximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }
}
