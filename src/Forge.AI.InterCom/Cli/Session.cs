using Forge.AI.InterCom.Hosting;
using Forge.AI.InterCom.Protocol;

namespace Forge.AI.InterCom.Cli;

/// <summary>A command's setting: the settings, the mailbox, and the participant the command runs as.</summary>
internal sealed class Session
{
    private Session(ToolContext context, string callerDirectory, Settings settings, MailboxLocation location,
        Participant me)
    {
        Context = context;
        CallerDirectory = callerDirectory;
        Settings = settings;
        Location = location;
        Me = me;
        Mailbox = new Mailbox(location.Path, context.Time, settings.Stuck);
    }

    public ToolContext Context { get; }

    /// <summary>The folder the command was called from: a relative path on the command line (a draft) is read
    /// against it, not against <c>--root</c>, which only says where to look for the settings and the mailbox.</summary>
    public string CallerDirectory { get; }

    public Settings Settings { get; }

    public MailboxLocation Location { get; }

    public Mailbox Mailbox { get; }

    /// <summary>The participant the command runs as.</summary>
    public Participant Me { get; }

    /// <summary>The other participant.</summary>
    public Participant Other => Me.Id == Settings.Requester.Id ? Settings.Reviewer : Settings.Requester;

    public ProtocolTimes Times => Settings.Times;

    /// <summary>Finds the settings and the mailbox from the start folder (or <c>--root</c>).</summary>
    /// <param name="context">The process.</param>
    /// <param name="root">The <c>--root</c> folder, if given.</param>
    /// <param name="asId">The <c>--as</c> participant id, if given; it must be the requester for its commands.</param>
    public static Session OpenAsRequester(ToolContext context, string? root, string? asId)
    {
        var start = root is null ? context.StartDirectory : Path.GetFullPath(root, context.StartDirectory);
        if (!Directory.Exists(start))
        {
            throw InterComException.WrongCall($"--root {start}: no such folder.");
        }

        var startContext = context with { StartDirectory = start };
        var settingsFile = MailboxLocator.FindSettingsFile(start);
        var settings = Settings.Load(settingsFile, context.Environment);
        var location = MailboxLocator.Resolve(startContext, settingsFile, settings);
        if (asId is not null && asId != settings.Requester.Id)
        {
            throw InterComException.WrongCall(
                $"--as {asId}: this command is the requester's, '{settings.Requester.Id}'.");
        }

        return new Session(startContext, context.StartDirectory, settings, location, settings.Requester);
    }

    public void Line(string line) => Output.Line(Context.Out, line);

    /// <summary>Checks the mailbox, and says where it is.</summary>
    public void CheckMailbox()
    {
        Mailbox.EnsureUsable();
        Line($"MAILBOX {Location.Path} ({Location.Source})");
    }

    /// <summary>The other side's letters to this participant that people read: answers and unmarked ones.</summary>
    public bool IsReadable(Letter letter) =>
        letter.Name.From == Other.Id && letter.Name.To == Me.Id &&
        (letter.Header?.Kind == LetterKind.Reply || letter.IsUnmarked);

    /// <summary>This participant's requests to the other side.</summary>
    public bool IsMyRequest(Letter letter) =>
        letter.Header?.Kind == LetterKind.Request && letter.Name.From == Me.Id && letter.Name.To == Other.Id;
}
