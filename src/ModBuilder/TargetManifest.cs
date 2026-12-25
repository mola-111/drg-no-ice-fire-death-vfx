using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModBuilder;

internal sealed class TargetManifest
{
    [JsonPropertyName("modName")]
    public string ModName { get; set; }

    [JsonPropertyName("version")]
    public string Version { get; set; }

    [JsonPropertyName("game")]
    public string Game { get; set; }

    [JsonPropertyName("season")]
    public string Season { get; set; }

    [JsonPropertyName("buildId")]
    public string BuildId { get; set; }

    [JsonPropertyName("ueVersion")]
    public string UeVersion { get; set; }

    [JsonPropertyName("targets")]
    public List<TargetEntry> Targets { get; set; } = new();

    public static TargetManifest Load(string path)
    {
        var json = File.ReadAllText(path);
        var manifest = JsonSerializer.Deserialize<TargetManifest>(json)
            ?? throw new InvalidDataException($"Failed to parse manifest: {path}");
        if (manifest.Targets.Count == 0)
            throw new InvalidDataException($"Manifest contains no targets: {path}");
        return manifest;
    }

    public List<TargetEntry> Filter(
        bool onlyFrozen,
        bool onlyFire,
        bool noCooked,
        bool includeFreezeStart)
    {
        var selected = new List<TargetEntry>();
        foreach (var t in Targets)
        {
            if (t.Category == "freeze_start")
            {
                if (includeFreezeStart && !onlyFire)
                    selected.Add(t);
                continue;
            }
            if (!t.DefaultEnabled)
                continue;
            if (onlyFrozen && t.Category != "frozen_shatter")
                continue;
            if (onlyFire && t.Category != "fire_death")
                continue;
            if (noCooked && t.Subcategory == "cooked")
                continue;
            selected.Add(t);
        }
        return selected;
    }
}

internal sealed class TargetEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; }

    [JsonPropertyName("subcategory")]
    public string Subcategory { get; set; }

    [JsonPropertyName("defaultEnabled")]
    public bool DefaultEnabled { get; set; } = true;

    [JsonPropertyName("class")]
    public string Class { get; set; }

    [JsonPropertyName("contentPath")]
    public string ContentPath { get; set; }

    [JsonPropertyName("packagePath")]
    public string PackagePath { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }
}
