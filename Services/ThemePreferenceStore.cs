using System.IO;
using System.Text.Json;

namespace KanbanForOne.Services;

public enum AppTheme
{
    Light,
    Dark
}

/// <summary>Appearance preferences are separate from the workspace databases.</summary>
public sealed class ThemePreferenceStore(string path)
{
    public AppTheme Load() => LoadAppearance().Theme;

    public (AppTheme Theme, ColorScheme Scheme) LoadAppearance()
    {
        try
        {
            if (!File.Exists(path)) return (AppTheme.Light, ColorScheme.Workflow);
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (AppTheme.Light, ColorScheme.Workflow);
            string? Read(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            var theme = Read("theme") == "Dark" ? AppTheme.Dark : AppTheme.Light;
            var name = Read("scheme");
            return (theme, Enum.TryParse<ColorScheme>(name, out var scheme) && Enum.GetName(scheme) == name
                ? scheme : ColorScheme.Workflow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (AppTheme.Light, ColorScheme.Workflow);
        }
    }

    public void Save(AppTheme theme) => Save(theme, LoadAppearance().Scheme);

    public void Save(AppTheme theme, ColorScheme scheme)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".ui-settings-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new { theme = theme.ToString(), scheme = scheme.ToString() }));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
