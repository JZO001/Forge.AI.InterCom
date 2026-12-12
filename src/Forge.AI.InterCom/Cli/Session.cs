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
        Mailbox = new Mailbox(location.Path, context.Time, settings.Stuck)
        {
            AfterBodyWritten = context.AfterBodyWritten,
        };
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
    public static Session OpenAsRequester(ToolContext context, string? root, string? asId) =>
        Open(context, root, asId, Role.Requester);

    /// <summary>Finds the settings and the mailbox, for a command of the given role.</summary>
    /// <param name="context">The process.</param>
    /// <param name="root">The <c>--root</c> folder, if given.</param>
    /// <param name="asId">The <c>--as</c> participant id, if given: it must name the command's role; for a command of
    /// either role (<c>read</c>) it chooses the role, the requester by default.</param>
    /// <param name="role">Whose command it is.</param>
    public static Session Open(ToolContext context, string? root, string? asId, Role role)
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
        var me = role switch
        {
            Role.Requester when asId is null || asId == settings.Requester.Id => settings.Requester,
            Role.Reviewer when asId is null || asId == settings.Reviewer.Id => settings.Reviewer,
            Role.Either when asId is null || asId == settings.Requester.Id => settings.Requester,
            Role.Either when asId == settings.Reviewer.Id => settings.Reviewer,
            Role.Requester => throw InterComException.WrongCall(
                $"--as {asId}: this command is the requester's, '{settings.Requester.Id}'."),
            Role.Reviewer => throw InterComException.WrongCall(
                $"--as {asId}: this command is the reviewer's, '{settings.Reviewer.Id}'."),
            _ => throw InterComException.WrongCall(
                $"--as {asId}: neither the requester, '{settings.Requester.Id}', nor the reviewer, " +
                $"'{settings.Reviewer.Id}'."),
        };
        return new Session(startContext, context.StartDirectory, settings, location, me);
    }

    /// <summary>Whose command it is.</summary>
    internal enum Role
    {
        /// <summary>The requester's: send, wait, watch, status, next.</summary>
        Requester,

        /// <summary>The reviewer's: respond, inbox, pending.</summary>
        Reviewer,

        /// <summary>Either side's, chosen by <c>--as</c>, the requester by default: read.</summary>
        Either,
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

    /// <summary>The other side's requests to this participant: the reviewer's work.</summary>
    public bool IsRequestToMe(Letter letter) =>
        letter.Header?.Kind == LetterKind.Request && letter.Name.From == Other.Id && letter.Name.To == Me.Id;

    /// <summary>A letter of this participant's to the other side, after the request, that cannot be read now: it may
    /// be one of its own answers to the request (a receipt, a progress letter, the reply), so nothing that depends on
    /// them may be decided while it is there (plan, chapter 17.3).</summary>
    public Letter? OwnUnreadableAfter(IReadOnlyList<Letter> letters, Letter request) =>
        letters.FirstOrDefault(letter => letter.Unreadable && letter.Name.Number > request.Name.Number &&
            letter.Name.From == Me.Id && letter.Name.To == Other.Id);

    /// <summary>This participant's requests to the other side.</summary>
    public bool IsMyRequest(Letter letter) =>
        letter.Header?.Kind == LetterKind.Request && letter.Name.From == Me.Id && letter.Name.To == Other.Id;
}
