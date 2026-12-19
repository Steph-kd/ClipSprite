using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClipSprite.Spikes.M0.Visual;

/// <summary>Writes the spike's evidence files.</summary>
/// <remarks>
/// One place for the serialiser settings, because the evidence files carry
/// CJK text and emoji that must stay readable in the report: the default
/// encoder escapes every non-ASCII character to <c>\uXXXX</c>, which would make
/// "which character did the probe actually see" impossible to check by eye.
/// </remarks>
internal static class JsonOut
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Serialises <paramref name="value"/> to <paramref name="path"/>.</summary>
    public static void Write(string path, object value)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(value, Options) + Environment.NewLine);
        Console.WriteLine($"wrote {Path.GetFullPath(path)}");
    }
}
