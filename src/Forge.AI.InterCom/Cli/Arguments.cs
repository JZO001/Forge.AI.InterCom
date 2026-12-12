using System.Globalization;
using Forge.AI.InterCom.Hosting;

namespace Forge.AI.InterCom.Cli;

/// <summary>
/// A command line read by hand: a command, its positional arguments, and <c>--name value</c> or <c>--flag</c> options,
/// with <c>--root</c> and <c>--as</c> accepted anywhere. Few commands, so no parsing library.
/// </summary>
internal sealed class Arguments
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    private Arguments(string? command, List<string> positional)
    {
        Command = command;
        Positional = positional;
    }

    public string? Command { get; }

    public IReadOnlyList<string> Positional { get; }

    /// <summary>Reads the arguments; <paramref name="valued"/> names the options that take a value.</summary>
    public static Arguments Parse(IReadOnlyList<string> args, ISet<string> valued)
    {
        string? command = null;
        var positional = new List<string>();
        var options = new List<(string Name, string? Value)>();
        for (var index = 0; index < args.Count; index++)
        {
            var arg = args[index];
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2)
            {
                var name = arg[2..];
                if (valued.Contains(name))
                {
                    if (index + 1 >= args.Count)
                    {
                        throw InterComException.WrongCall($"--{name} needs a value.");
                    }

                    options.Add((name, args[++index]));
                }
                else
                {
                    options.Add((name, null));
                }
            }
            else if (command is null)
            {
                command = arg;
            }
            else
            {
                positional.Add(arg);
            }
        }

        var result = new Arguments(command, positional);
        foreach (var (name, value) in options)
        {
            if (!result._options.TryAdd(name, value))
            {
                throw InterComException.WrongCall($"--{name} is given twice.");
            }
        }

        return result;
    }

    public string? Value(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var value) ? value : null;
    }

    public bool Flag(string name)
    {
        _used.Add(name);
        return _options.ContainsKey(name);
    }

    public double? Number(string name)
    {
        var value = Value(name);
        if (value is null)
        {
            return null;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
            double.IsFinite(number) && number > 0
                ? number
                : throw InterComException.WrongCall($"--{name} {value}: a positive number is expected.");
    }

    /// <summary>Fails on an option the command did not ask for, or on a wrong number of positional arguments.</summary>
    public void Done(int minPositional, int maxPositional, string usage)
    {
        var unknown = _options.Keys.FirstOrDefault(name => !_used.Contains(name));
        if (unknown is not null)
        {
            throw InterComException.WrongCall($"--{unknown} is not an option here. Usage: {usage}");
        }

        if (Positional.Count < minPositional || Positional.Count > maxPositional)
        {
            throw InterComException.WrongCall($"Usage: {usage}");
        }
    }
}
