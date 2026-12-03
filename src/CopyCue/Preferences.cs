using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace CopyCue;

internal enum Language { Both, Chinese, English }
internal enum Corner { BottomRight, BottomLeft, TopRight, TopLeft, Center, UpperCenter, LowerCenter }
internal enum NoticeSize { Standard, Compact, Large }

internal sealed record Preferences
{
    public Language Language { get; init; } = Language.Both;
    public Corner Corner { get; init; } = Corner.BottomRight;
    public DetectionMode Mode { get; init; } = DetectionMode.Shortcut;
    public NoticeSize Size { get; init; } = NoticeSize.Standard;
    public int Duration { get; init; } = 1200;
    public bool Paused { get; init; }

    internal string Text(string chinese, string english) => Language switch
    {
        Language.Chinese => chinese,
        Language.English => english,
        _ => $"{chinese} / {english}"
    };
}

internal static class PreferenceStore
{
    private static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CopyCue");
    private static readonly string SettingsPath = Path.Combine(DirectoryPath, "settings.json");

    internal static Preferences Load()
    {
        try
        {
            return Parse(File.ReadAllText(SettingsPath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Preferences();
        }
    }

    internal static Preferences Parse(string json)
    {
        var preferences = JsonSerializer.Deserialize<Preferences>(json) ?? new Preferences();
        return preferences with
        {
            Language = Enum.IsDefined(preferences.Language) ? preferences.Language : Language.Both,
            Corner = Enum.IsDefined(preferences.Corner) ? preferences.Corner : Corner.BottomRight,
            Mode = Enum.IsDefined(preferences.Mode) ? preferences.Mode : DetectionMode.Shortcut,
            Size = Enum.IsDefined(preferences.Size) ? preferences.Size : NoticeSize.Standard,
            Duration = preferences.Duration is 400 or 600 or 800 or 1200 or 2000 ? preferences.Duration : 1200
        };
    }

    internal static void Save(Preferences preferences)
    {
        Directory.CreateDirectory(DirectoryPath);
        string pendingPath = SettingsPath + ".tmp";
        File.WriteAllText(pendingPath, JsonSerializer.Serialize(preferences, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(pendingPath, SettingsPath, overwrite: true);
    }
}

internal static class StartupEntry
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string EntryName = "CopyCue";
    private static string Command => $"\"{Environment.ProcessPath ?? throw new InvalidOperationException()}\"";

    internal static bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return string.Equals(key?.GetValue(EntryName) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetEnabled(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enabled)
        {
            key.SetValue(EntryName, Command, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(EntryName, throwOnMissingValue: false);
        }
    }
}
