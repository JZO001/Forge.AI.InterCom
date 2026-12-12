namespace Forge.AI.InterCom.Protocol;

/// <summary>
/// A letter in the mailbox: its name, its header (null for an unmarked letter) and its full path.
/// <see cref="Unreadable"/> marks a file whose first line could not be read this time; it counts for nothing until a
/// later look reads it, and no negative decision is made while one is there.
/// </summary>
internal sealed record Letter(LetterName Name, LetterHeader? Header, string Path, bool Unreadable = false)
{
    public string FileName => Name.FileName;

    public bool IsMarked => Header is not null;

    /// <summary>A letter without a header that could be read: one written by hand.</summary>
    public bool IsUnmarked => Header is null && !Unreadable;

    /// <summary>Whether this is a marked letter of the given kind that answers the given request.</summary>
    public bool Answers(Letter request, LetterKind kind) =>
        Header is { } header && header.Kind == kind && header.Request == request.FileName &&
        Name.From == request.Name.To && Name.To == request.Name.From;
}
