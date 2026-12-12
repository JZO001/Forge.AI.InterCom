using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Cli;

/// <summary>
/// The tool's entry: reads the command line, runs the command, and turns a failure into one line and an exit code.
/// </summary>
internal static class CommandLine
{
    private static readonly HashSet<string> Valued = new(
        ["root", "as", "minutes", "after", "receipt", "progress", "reply", .. InitCommand.Valued],
        StringComparer.Ordinal);

    public const string Usage = """
        forge-intercom <command> [--root <folder>] [--as <id>]

        The requester's commands:
          send <draft | -> [--wait]   publish a request; with --wait, wait for its answer
          wait <request>              wait for a request's answer: RECEIPT, PROGRESS, then REPLY, NO-RECEIPT or NO-REPLY
          watch [--minutes N] [--once] [--after N] [--replace]
                                      report the reviewer's new letters (NEW) and late receipts
                                      (LATE-RECEIPT) until TIMEOUT
          status                      the watcher, the unread letters, the open requests and their deadlines
          read <letter>...            mark letters read (with --as <reviewer>, the reviewer's)
          next                        the next free letter name

        The reviewer's commands:
          respond <request> --receipt <text> --progress <text>
                                      acknowledge a request, and register the text of its progress letters
          respond <request> --progress <text>
                                      change the progress text
          respond <request> --renew [--progress <text>]
                                      renew the budget of progress letters the inbox sends on its own
          respond <request> --reply <file | ->
                                      publish the final reply
          inbox [--minutes N] [--replace]
                                      report requests (REQUEST) and send due progress letters, until stopped
          pending                     the open requests, their deadlines and the next progress letters

        Setting a repository up:
          init [--requester <id>] [--requester-name <name>] [--reviewer <id>] [--reviewer-name <name>]
               [--requester-kit claude-code|none] [--reviewer-kit codex|none]
                                      write the settings, the guides and the CLI kits; print each CLI's line
          init --update               bring the generated files up to date; a file changed by hand is kept
        """;

    public static async Task<int> RunAsync(IReadOnlyList<string> args, ToolContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var arguments = Arguments.Parse(args, Valued);
            if (arguments.Command is "help" || arguments.Flag("help"))
            {
                Output.Line(context.Out, Usage);
                return ExitCodes.Done;
            }

            if (arguments.Command is null)
            {
                throw InterComException.WrongCall("No command. 'forge-intercom help' lists the commands.");
            }

            var root = arguments.Value("root");
            var asId = arguments.Value("as");
            return arguments.Command switch
            {
                "send" or "wait" or "watch" or "status" or "next" =>
                    await RequesterCommands.RunAsync(arguments, Session.OpenAsRequester(context, root, asId),
                        cancellationToken).ConfigureAwait(false),
                "read" =>
                    await RequesterCommands.RunAsync(arguments,
                        Session.Open(context, root, asId, Session.Role.Either), cancellationToken)
                        .ConfigureAwait(false),
                "init" => await InitCommand.RunAsync(arguments, context, cancellationToken).ConfigureAwait(false),
                "respond" or "inbox" or "pending" =>
                    await ReviewerCommands.RunAsync(arguments,
                        Session.Open(context, root, asId, Session.Role.Reviewer), cancellationToken)
                        .ConfigureAwait(false),
                _ => throw InterComException.WrongCall(
                    $"Unknown command '{arguments.Command}'. 'forge-intercom help' lists the commands."),
            };
        }
        catch (InterComException exception)
        {
            Output.Line(context.Out, $"{exception.Prefix} {OneLine(exception.Message)}");
            return exception.ExitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Output.Line(context.Out, "STOPPED");
            return ExitCodes.Done;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Output.Line(context.Out, $"MAILBOX-ERROR {OneLine(exception.Message)}");
            return ExitCodes.Unusable;
        }
        catch (Exception exception)
        {
            // The output contract holds for a fault too: one line, never a stack trace.
            Output.Line(context.Out, $"ERROR unexpected {exception.GetType().Name}: {OneLine(exception.Message)}");
            return ExitCodes.Unusable;
        }
    }

    private static string OneLine(string message) => message.ReplaceLineEndings(" ");
}
