using System.Text.Json;

namespace RaceRoomTelemetry.App;

internal sealed class AppSettings
{
    public string ExportDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RaceRoomTelemetry",
        "MoTeC");

    public bool AutoStartRecording { get; set; }

    public int SampleFrequencyHz { get; set; } = 50;

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RaceRoomTelemetryTool",
        "settings.json");

    public static AppSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return new AppSettings();
        }

        return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath))
               ?? throw new InvalidDataException($"Settings file is empty: {SettingsPath}");
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(SettingsPath)
                        ?? throw new InvalidDataException("Settings path has no parent directory.");
        Directory.CreateDirectory(directory);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions
        {
            WriteIndented = true
        }));
    }
}
