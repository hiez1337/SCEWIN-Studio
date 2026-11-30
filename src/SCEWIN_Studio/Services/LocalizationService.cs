using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace SCEWIN_Studio.Services;

public class LocalizationService : ILocalizationService
{
    private static readonly Lazy<LocalizationService> s_instance = new(() => new LocalizationService());
    public static LocalizationService Instance => s_instance.Value;

    private readonly Dictionary<string, string> _ruStrings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _enStrings = new(StringComparer.OrdinalIgnoreCase);

    private string _currentLanguage = "ru-RU";

    public event Action? LanguageChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string CurrentLanguage
    {
        get => _currentLanguage;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            if (_currentLanguage != value)
            {
                _currentLanguage = value;
                LanguageChanged?.Invoke();
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRussian)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
            }
        }
    }

    public bool IsRussian => _currentLanguage.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
    public bool IsEnglish => !IsRussian;

    public LocalizationService()
    {
        LoadStrings();
    }

    private void LoadStrings()
    {
        LoadDictionary("Strings.ru.json", _ruStrings);
        LoadDictionary("Strings.en.json", _enStrings);
    }

    private void LoadDictionary(string fileName, Dictionary<string, string> target)
    {
        target.Clear();

        // 1. Try local application directory Resources/
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var filePath = Path.Combine(appDir, "Resources", fileName);

        if (!File.Exists(filePath))
        {
            // Try relative to executing assembly
            filePath = Path.Combine(appDir, fileName);
        }

        if (File.Exists(filePath))
        {
            try
            {
                var json = File.ReadAllText(filePath);
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (parsed != null)
                {
                    foreach (var kvp in parsed)
                    {
                        target[kvp.Key] = kvp.Value;
                    }
                    return;
                }
            }
            catch { }
        }

        // 2. Embedded resource fallback if available
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            var resName = $"{assembly.GetName().Name}.Resources.{fileName}";
            using var stream = assembly.GetManifestResourceStream(resName);
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (parsed != null)
                {
                    foreach (var kvp in parsed)
                    {
                        target[kvp.Key] = kvp.Value;
                    }
                }
            }
        }
        catch { }
    }

    public string this[string key]
    {
        get
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            var dict = IsRussian ? _ruStrings : _enStrings;
            if (dict.TryGetValue(key, out var val)) return val;

            // Fallback to English
            if (_enStrings.TryGetValue(key, out var enVal)) return enVal;
            // Fallback to Russian
            if (_ruStrings.TryGetValue(key, out var ruVal)) return ruVal;

            return key;
        }
    }

    public string Get(string key, params object[] args)
    {
        var raw = this[key];
        try
        {
            return string.Format(raw, args);
        }
        catch
        {
            return raw;
        }
    }
}
