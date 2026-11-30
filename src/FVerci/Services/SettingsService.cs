using System.Text.Json;
using Verci.Core;
using Verci.Models;

namespace Verci.Services;

/// <summary>
/// Atomic JSON persistence for application settings and per-song lyric timing offsets.
/// Completely free of any license or activation data.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsDir;
    private readonly string _settingsPath;
    private readonly string _offsetsPath;
    private Dictionary<string, int> _songOffsets = new(StringComparer.OrdinalIgnoreCase);

    public AppSettings Current { get; private set; } = new();

    public event Action? SettingsChanged;

    public SettingsService()
    {
        _settingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Verci");
        Directory.CreateDirectory(_settingsDir);
        _settingsPath = Path.Combine(_settingsDir, "settings.json");
        _offsetsPath = Path.Combine(_settingsDir, "offsets.json");
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("settings: failed to load settings.json, using defaults", ex);
            Current = new AppSettings();
        }

        // Migrate the previous dashboard's built-in window size to the wide
        // landscape proportions used by the carousel home screen.
        if (Math.Abs(Current.WindowWidth - 980) < 0.5 && Math.Abs(Current.WindowHeight - 680) < 0.5)
        {
            Current.WindowWidth = 1500;
            Current.WindowHeight = 940;
            WriteAtomic(_settingsPath, JsonSerializer.Serialize(Current, JsonOptions));
            AppLogger.Info("settings: migrated default window size for the carousel home screen");
        }

        try
        {
            if (File.Exists(_offsetsPath))
            {
                var json = File.ReadAllText(_offsetsPath);
                _songOffsets = JsonSerializer.Deserialize<Dictionary<string, int>>(json, JsonOptions)
                               ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("settings: failed to load offsets.json", ex);
            _songOffsets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        // Ensure at least primary display is enabled on first run
        if (Current.EnabledDisplayIds.Count == 0)
        {
            var primary = DisplayHelper.GetDisplays().FirstOrDefault(d => d.IsPrimary)
                          ?? DisplayHelper.GetDisplays().FirstOrDefault();
            if (primary is not null)
                Current.EnabledDisplayIds.Add(primary.DeviceName);
        }
    }

    public void Save()
    {
        WriteAtomic(_settingsPath, JsonSerializer.Serialize(Current, JsonOptions));
        SettingsChanged?.Invoke();
    }

    public void NotifyChanged() => SettingsChanged?.Invoke();

    public int GetSongOffsetMs(string artist, string title)
    {
        var key = MakeSongKey(artist, title);
        return _songOffsets.TryGetValue(key, out var ms) ? ms : 0;
    }

    public void SetSongOffsetMs(string artist, string title, int offsetMs)
    {
        var key = MakeSongKey(artist, title);
        if (offsetMs == 0)
            _songOffsets.Remove(key);
        else
            _songOffsets[key] = offsetMs;

        WriteAtomic(_offsetsPath, JsonSerializer.Serialize(_songOffsets, JsonOptions));
        SettingsChanged?.Invoke();
    }

    public void ResetDefaults()
    {
        Current = new AppSettings();
        var primary = DisplayHelper.GetDisplays().FirstOrDefault(d => d.IsPrimary);
        if (primary is not null)
            Current.EnabledDisplayIds.Add(primary.DeviceName);
        Save();
    }

    private static string MakeSongKey(string artist, string title)
        => $"{artist.Trim().ToLowerInvariant()}||{title.Trim().ToLowerInvariant()}";

    private static void WriteAtomic(string targetPath, string content)
    {
        try
        {
            var tmp = targetPath + ".tmp";
            File.WriteAllText(tmp, content);
            File.Move(tmp, targetPath, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"settings: atomic write failed for {Path.GetFileName(targetPath)}", ex);
        }
    }
}
