using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace CopyCue;

internal enum Language { Both, Chinese, English }
internal enum Corner { BottomRight, BottomLeft, TopRight, TopLeft }

internal sealed record Preferences
{
    public Language Language { get; init; } = Language.Both;
    public Corner Corner { get; init; } = Corner.BottomRight;
    public DetectionMode Mode { get; init; } = DetectionMode.Shortcut;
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
            var preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath));
            if (preferences is null || !Enum.IsDefined(preferences.Language) || !Enum.IsDefined(preferences.Corner) ||
                !Enum.IsDefined(preferences.Mode) || preferences.Duration is not (800 or 1200 or 2000))
            {
                return new Preferences();
            }
            return preferences;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Preferences();
        }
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
