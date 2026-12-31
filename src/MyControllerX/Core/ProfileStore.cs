using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyControllerX.Core;

public sealed class AppSettings
{
    public string? ActiveProfile { get; set; }
    public string? Controller { get; set; }
    public bool Enabled { get; set; }
    public bool SelectByPressing { get; set; } = true;
}

/// <summary>Profiles are one JSON file each, so they are easy to back up and share.</summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Folder { get; }
    public string ProfilesFolder => Path.Combine(Folder, "profiles");
    public string ExtraMappingsFile => Path.Combine(Folder, "gamecontrollerdb.txt");
    private string SettingsFile => Path.Combine(Folder, "settings.json");

    public ProfileStore(string? folder = null)
    {
        Folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyControllerX");
        Directory.CreateDirectory(ProfilesFolder);
    }

    public static Profile Clone(Profile p) => JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(p, Json), Json)!.Normalize();

    /// <summary>Unreadable files are reported in <paramref name="problems"/> and left untouched on disk.</summary>
    public List<Profile> LoadAll(out List<string> problems)
    {
        problems = [];
        var result = new List<Profile>();
        foreach (var file in Directory.EnumerateFiles(ProfilesFolder, "*.json"))
        {
            try
            {
                var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(file), Json) ?? throw new JsonException("empty");
                // The file name is the identity, so a copied file becomes its own profile.
                p.Id = Path.GetFileNameWithoutExtension(file);
                result.Add(p.Normalize());
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                problems.Add(Path.GetFileName(file));
            }
        }
        return [.. result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public void Save(Profile p) => Write(Path.Combine(ProfilesFolder, p.Id + ".json"), JsonSerializer.Serialize(p, Json));
    public void Delete(Profile p) => File.Delete(Path.Combine(ProfilesFolder, p.Id + ".json"));

    public AppSettings LoadSettings()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile), Json) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void SaveSettings(AppSettings s) => Write(SettingsFile, JsonSerializer.Serialize(s, Json));

    private static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}
