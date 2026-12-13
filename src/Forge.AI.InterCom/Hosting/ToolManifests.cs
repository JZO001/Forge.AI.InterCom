using System.Security;
using System.Text.Json;

namespace Forge.AI.InterCom.Hosting;

/// <summary>
/// A tool manifest that hides this tool's entry (plan, chapter 24): in one folder the SDK reads
/// <c>.config/dotnet-tools.json</c> before <c>dotnet-tools.json</c>, and <c>"isRoot": true</c> ends its search there.
/// So a <c>.config</c> manifest with <c>"isRoot": true</c> that does not list the tool hides the entry of the root
/// manifest beside it (measured on 2026-12-13). The look is a diagnosis: it never fails a command, and a manifest the
/// SDK could not read itself (comments, trailing commas, a wrong shape) gives no line, as the SDK reports it.
/// </summary>
internal static class ToolManifests
{
    /// <summary>The package's id in a manifest's <c>tools</c>, compared in any case.</summary>
    public const string PackageId = "forge.ai.intercom";

    private const string FileName = "dotnet-tools.json";

    /// <summary>
    /// The <c>MANIFEST-HIDDEN</c> lines for the checkouts of the repository a folder is in (its worktree and the main
    /// checkout), each pair of manifests within one checkout; none when nothing hides the entry or the look fails.
    /// </summary>
    public static IReadOnlyList<string> HiddenLines(string startDirectory)
    {
        try
        {
            return [.. MailboxLocator.CheckoutRoots(startDirectory).Select(HiddenLine).OfType<string>()];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                               or ArgumentException or NotSupportedException or SecurityException)
        {
            return [];
        }
    }

    /// <summary>The line for one checkout's folder, or null.</summary>
    internal static string? HiddenLine(string folder)
    {
        var hiding = Path.Combine(folder, ".config", FileName);
        var hidden = Path.Combine(folder, FileName);
        if (Read(hiding) is not { } config || Read(hidden) is not { } root)
        {
            return null;
        }

        return config.IsRoot && !config.ListsTool && root.ListsTool
            ? $"MANIFEST-HIDDEN {hiding}: \"isRoot\": true hides the {PackageId} entry of {hidden}; list the tool " +
              "in this manifest, or set \"isRoot\": false"
            : null;
    }

    // A manifest as the SDK reads it (measured on SDK 11.0.101, plan 24.7): strict JSON, the property names in their
    // case ("ISROOT" is no isRoot, the reviewer, letter 60); "isRoot" true or false; "version" the number 1 when given;
    // a missing "tools" lists nothing, a present one is an object of entries the SDK accepts. Null when the file is
    // missing or cannot be read, or the SDK would stop on it, and so reports it itself.
    private static (bool IsRoot, bool ListsTool)? Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var top = document.RootElement;
            if (top.ValueKind != JsonValueKind.Object || !top.TryGetProperty("isRoot", out var isRoot)
                || !IsBoolean(isRoot) || (top.TryGetProperty("version", out var version) && !IsVersionOne(version)))
            {
                return null;
            }

            var root = isRoot.ValueKind == JsonValueKind.True;
            if (!top.TryGetProperty("tools", out var tools))
            {
                return (root, false);
            }

            return ListsTool(tools) is { } listsTool ? (root, listsTool) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                               or JsonException or InvalidOperationException or SecurityException)
        {
            // InvalidOperationException: a property name JsonDocument accepts but cannot decode, such as a lone
            // surrogate "\uD800"; the SDK stops on it too (the reviewer, letter 66).
            return null;
        }
    }

    // Whether "tools" lists the tool; null when the SDK would stop on it. Every entry is checked and every name
    // decoded, as the SDK does, also after the tool's own entry.
    private static bool? ListsTool(JsonElement tools)
    {
        if (tools.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var listsTool = false;
        foreach (var tool in tools.EnumerateObject())
        {
            if (!IsPackage(tool.Value))
            {
                return null;
            }

            listsTool |= string.Equals(tool.Name, PackageId, StringComparison.OrdinalIgnoreCase);
        }

        return listsTool;
    }

    // An entry the SDK accepts: an object with a "version" string, a non-empty "commands" array of strings, and
    // "rollForward" true or false when given. The version's text is not parsed as a NuGet version.
    private static bool IsPackage(JsonElement package) =>
        package.ValueKind == JsonValueKind.Object
        && package.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
        && package.TryGetProperty("commands", out var commands) && commands.ValueKind == JsonValueKind.Array
        && commands.GetArrayLength() > 0
        && commands.EnumerateArray().All(command => command.ValueKind == JsonValueKind.String)
        && (!package.TryGetProperty("rollForward", out var rollForward) || IsBoolean(rollForward));

    private static bool IsVersionOne(JsonElement version) =>
        version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number) && number == 1;

    private static bool IsBoolean(JsonElement value) => value.ValueKind is JsonValueKind.True or JsonValueKind.False;
}
