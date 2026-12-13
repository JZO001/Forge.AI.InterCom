using System.Diagnostics.CodeAnalysis;

namespace Forge.AI.InterCom.Hosting;

/// <summary>A failure the tool reports in one line and an exit code, instead of a stack trace.</summary>
[SuppressMessage("Critical Code Smell", "S3871:Exception types should be \"public\"",
    Justification = "The tool is an executable that no assembly references: the exception never leaves the " +
        "process, where Program turns it into a line and an exit code. Public, it would be the only public type " +
        "(the maintainer accepted this suppression, 2026-12-13).")]
internal sealed class InterComException : Exception
{
    private const string ErrorPrefix = "ERROR";

    /// <summary>A wrong call without a message.</summary>
    public InterComException()
    {
    }

    /// <summary>A wrong call.</summary>
    public InterComException(string message)
        : this(ExitCodes.WrongCall, ErrorPrefix, message)
    {
    }

    /// <summary>The tool cannot do its job, for the reason in <paramref name="innerException"/>.</summary>
    public InterComException(string message, Exception innerException)
        : this(ExitCodes.Unusable, ErrorPrefix, message, innerException)
    {
    }

    /// <summary>A failure with its exit code and its line's prefix.</summary>
    public InterComException(int exitCode, string prefix, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ExitCode = exitCode;
        Prefix = prefix;
    }

    /// <summary>The exit code the tool ends with.</summary>
    public int ExitCode { get; } = ExitCodes.WrongCall;

    /// <summary>The line's prefix, e.g. ERROR or MAILBOX-ERROR.</summary>
    public string Prefix { get; } = ErrorPrefix;

    /// <summary>A wrong call: an unknown command or option, a missing argument, an invalid setting.</summary>
    public static InterComException WrongCall(string message) => new(ExitCodes.WrongCall, ErrorPrefix, message);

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
