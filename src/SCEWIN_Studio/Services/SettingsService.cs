using System;
using System.IO;
using System.Text.Json;
using SCEWIN_Studio.Models;

namespace SCEWIN_Studio.Services;

public class SettingsService : ISettingsService
{
    private static readonly string DefaultSettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SCEWIN_Studio");

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFolder;
    private readonly string _settingsFilePath;

    public AppSettings Settings { get; private set; } = new();

    public SettingsService() : this(null)
    {
    }

    public SettingsService(string? customSettingsFilePath)
    {
        if (!string.IsNullOrWhiteSpace(customSettingsFilePath))
        {
            _settingsFilePath = Path.GetFullPath(customSettingsFilePath);
            _settingsFolder = Path.GetDirectoryName(_settingsFilePath) ?? DefaultSettingsFolder;
        }
        else
        {
            _settingsFolder = DefaultSettingsFolder;
            _settingsFilePath = Path.Combine(_settingsFolder, "settings.json");
        }

        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                var json = File.ReadAllText(_settingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                {
                    Settings = loaded;
                    return;
                }
            }
        }
        catch { }

        Settings = new AppSettings();
    }

    public void Save()
    {
        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(_settingsFolder);
            var json = JsonSerializer.Serialize(Settings, SerializerOptions);
            tempPath = Path.Combine(_settingsFolder, $"settings.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsFilePath, overwrite: true);
            tempPath = null;
        }
        catch { }
        finally
        {
            if (tempPath != null && File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
