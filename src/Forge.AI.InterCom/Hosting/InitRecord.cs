using System.Text.Json;
using System.Text.Json.Serialization;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// The record of what <c>init</c> generated (plan, chapter 18.6), <c>AI/Forge.AI.InterCom/init.json</c>: the tool's
/// version, the kits, and every generated file with the hash of its normalised text. During a run it is also the run's
/// journal: its <see cref="Next"/> part holds the hash every file will have when the run is done (null: to be deleted),
/// so a run that finds one finishes an interrupted run instead of refusing it (the reviewer, letter 97).
/// </summary>
internal sealed record InitRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public required string Tool { get; init; }

    public required string RequesterKit { get; init; }

    public required string ReviewerKit { get; init; }

    public required SortedDictionary<string, string> Files { get; init; }

    public SortedDictionary<string, string?>? Next { get; init; }

    /// <summary>Reads the record; null when there is none. A record that is not valid, or names a path no kit writes,
    /// is a wrong call: nothing may be written or deleted by it.</summary>
    public static InitRecord? Read(string fullPath)
    {
        if (!File.Exists(fullPath))
        {
            return null;
        }

        InitRecord? record;
        try
        {
            record = JsonSerializer.Deserialize<InitRecord>(File.ReadAllText(fullPath), JsonOptions);
        }
        catch (JsonException exception)
        {
            throw InterComException.WrongCall($"{fullPath} is not a valid init record: {exception.Message}");
        }

        if (record?.Files is null || record.Tool is null || record.RequesterKit is null || record.ReviewerKit is null)
        {
            throw InterComException.WrongCall($"{fullPath} is not a valid init record: a part is missing.");
        }

        var unknown = record.Files.Keys.Concat(record.Next?.Keys ?? Enumerable.Empty<string>())
            .FirstOrDefault(path => !GeneratedFiles.KnownPaths.Contains(path));
        if (unknown is not null)
        {
            throw InterComException.WrongCall(
                $"{fullPath} names '{unknown}', which no kit writes: init writes and deletes only its own files.");
        }

        return record;
    }

    /// <summary>The record's text: indented JSON with LF line ends and a final line end.</summary>
    public string Format() => JsonSerializer.Serialize(this, JsonOptions).ReplaceLineEndings("\n") + "\n";
}
