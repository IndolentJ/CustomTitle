#nullable enable
using System.Text.Json;

namespace CustomTitle;

public sealed partial class Settings : Scene
{
    public int Version { get; set; } = 3;
    public Schedule Calendar=new();
    public bool Enabled = true;
    public bool ObserveOnly;

    internal static Settings Resolve(Settings? existing)
    {
        if (existing != null) return existing;
        using var stream = typeof(Settings).Assembly.GetManifestResourceStream("CustomTitle.ChristmasDefaults.json")
            ?? throw new InvalidDataException("Missing bundled Christmas defaults.");
        return JsonSerializer.Deserialize<Settings>(stream, new JsonSerializerOptions { IncludeFields = true })
            ?? throw new InvalidDataException("Invalid bundled Christmas defaults.");
    }
}
