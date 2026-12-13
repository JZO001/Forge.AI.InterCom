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

    // A manifest as the SDK reads it: strict JSON, the property names in their case ("ISROOT" is no isRoot, measured by
    // the reviewer, letter 60); a missing "tools" lists nothing. Null when the file is missing or cannot be read.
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
            if (top.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var isRoot = top.TryGetProperty("isRoot", out var flag) && flag.ValueKind == JsonValueKind.True;
            var listsTool = top.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Object
                && tools.EnumerateObject().Any(tool => string.Equals(tool.Name, PackageId,
                    StringComparison.OrdinalIgnoreCase));
            return (isRoot, listsTool);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                               or JsonException or SecurityException)
        {
            return null;
        }
    }
}
