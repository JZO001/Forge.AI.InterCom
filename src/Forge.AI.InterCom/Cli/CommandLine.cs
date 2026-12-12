using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Cli;

/// <summary>
/// The tool's entry: reads the command line, runs the command, and turns a failure into one line and an exit code.
/// </summary>
internal static class CommandLine
{
    private static readonly HashSet<string> Valued = new(StringComparer.Ordinal) { "root", "as", "minutes", "after" };

    public const string Usage = """
        forge-intercom <command> [--root <folder>] [--as <id>]

        The requester's commands:
          send <draft | -> [--wait]   publish a request; with --wait, wait for its answer
          wait <request>              wait for a request's answer: RECEIPT, PROGRESS, then REPLY, NO-RECEIPT or NO-REPLY
          watch [--minutes N] [--once] [--after N] [--replace]
                                      report the reviewer's new letters (NEW) until TIMEOUT
          status                      the watcher, the unread letters, the open requests and their deadlines
          read <letter>...            mark letters read
          next                        the next free letter name
        """;

    public static async Task<int> RunAsync(IReadOnlyList<string> args, ToolContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var arguments = Arguments.Parse(args, Valued);
            if (arguments.Command is null or "help" || arguments.Flag("help"))
            {
                Output.Line(context.Out, Usage);
                return arguments.Command is null && !arguments.Flag("help") ? ExitCodes.WrongCall : ExitCodes.Done;
            }

            var root = arguments.Value("root");
            var asId = arguments.Value("as");
            return arguments.Command switch
            {
                "send" or "wait" or "watch" or "status" or "read" or "next" =>
                    await RequesterCommands.RunAsync(arguments, Session.OpenAsRequester(context, root, asId),
                        cancellationToken).ConfigureAwait(false),
                _ => throw InterComException.WrongCall($"Unknown command '{arguments.Command}'.\n{Usage}"),
            };
        }
        catch (InterComException exception)
        {
            Output.Line(context.Out, $"{exception.Prefix} {exception.Message}");
            return exception.ExitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Output.Line(context.Out, "STOPPED");
            return ExitCodes.Done;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Output.Line(context.Out, $"MAILBOX-ERROR {exception.Message}");
            return ExitCodes.Unusable;
        }
    }
}
