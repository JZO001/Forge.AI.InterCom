namespace Forge.AI.InterCom.Hosting;

/// <summary>A failure the tool reports in one line and an exit code, instead of a stack trace.</summary>
internal sealed class InterComException : Exception
{
    public InterComException()
    {
    }

    public InterComException(string message)
        : this(ExitCodes.WrongCall, "ERROR", message)
    {
    }

    public InterComException(string message, Exception innerException)
        : base(message, innerException)
    {
        ExitCode = ExitCodes.Unusable;
        Prefix = "ERROR";
    }

    public InterComException(int exitCode, string prefix, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ExitCode = exitCode;
        Prefix = prefix;
    }

    public int ExitCode { get; } = ExitCodes.WrongCall;

    /// <summary>The line's prefix, e.g. ERROR or MAILBOX-ERROR.</summary>
    public string Prefix { get; } = "ERROR";

    /// <summary>A wrong call: an unknown command or option, a missing argument, an invalid setting.</summary>
    public static InterComException WrongCall(string message) => new(ExitCodes.WrongCall, "ERROR", message);

    /// <summary>The tool cannot do its job, e.g. the mailbox cannot be read or written.</summary>
    public static InterComException Unusable(string prefix, string message, Exception? innerException = null) =>
        new(ExitCodes.Unusable, prefix, message, innerException);
}

/// <summary>
/// The exit codes. Every regular outcome exits 0, a negative protocol outcome too (NO-RECEIPT, NO-REPLY, RUNNING):
/// the line tells the outcome, not the code, since a CLI shows a non-zero code as a failure.
/// </summary>
internal static class ExitCodes
{
    public const int Done = 0;
    public const int WrongCall = 1;
    public const int Unusable = 2;
}
