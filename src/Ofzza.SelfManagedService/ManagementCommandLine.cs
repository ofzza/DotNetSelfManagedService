namespace Ofzza.SelfManagedService;

internal enum ManagementCommand
{
  Install,
  Uninstall,
  Start,
  Stop,
  Restart,
  Status,
  Help,
}

/// <summary>A command line, split into what this library handles and what belongs to the program.</summary>
/// <param name="Command">The management flag, or <see langword="null"/> to run the program's work.</param>
/// <param name="Instance">The chosen instance, in lower case, or <see langword="null"/> for the main service.</param>
/// <param name="ProgramArguments">Everything else, in its original order.</param>
/// <param name="Error">Why the command line cannot be carried out, or <see langword="null"/>.</param>
internal sealed record ManagementCommandLine(ManagementCommand? Command, string? Instance, IReadOnlyList<string> ProgramArguments, string? Error)
{
  public const string InstanceFlag = "--instance";
  private const string InstanceName = "instance";

  private static readonly Dictionary<string, ManagementCommand> Commands =
    new(Enum.GetValues<ManagementCommand>().ToDictionary(c => c.ToString()), StringComparer.OrdinalIgnoreCase)
    {
      ["h"] = ManagementCommand.Help,
      ["?"] = ManagementCommand.Help,
    };

  public static string FlagOf(ManagementCommand command) => $"--{command.ToString().ToLowerInvariant()}";

  /// <param name="args">The arguments of the program.</param>
  /// <param name="allowInstances">Without it, <c>--instance</c> belongs to the program.</param>
  /// <param name="allowSlash">Whether <c>/install</c> is a flag. On Linux it is a normal path.</param>
  /// <param name="allowUninstallArguments">Whether the program does something with arguments given with <c>--uninstall</c>.</param>
  public static ManagementCommandLine Parse(IReadOnlyList<string> args, bool allowInstances, bool allowSlash, bool allowUninstallArguments = false)
  {
    // Before anything can be wrong with the other arguments, as this is what somebody tries who is lost.
    if (args.Any(a => Split(a, allowSlash) is ("--" or "-" or "/", var flag, null) && Commands.TryGetValue(flag, out var help) && help == ManagementCommand.Help))
    {
      return new(ManagementCommand.Help, null, [], null);
    }

    var commands = new List<(ManagementCommand Command, string Text)>();
    var instances = new List<string>();
    var rest = new List<string>();
    for (var i = 0; i < args.Count; i++)
    {
      var (prefix, name, value) = Split(args[i], allowSlash);
      var isCommand = Commands.TryGetValue(name, out var command) && value is null;
      var isInstance = allowInstances && name.Equals(InstanceName, StringComparison.OrdinalIgnoreCase);
      if (prefix.Length == 0 || !(isCommand || isInstance))
      {
        rest.Add(args[i]);
        continue;
      }
      if (prefix is not ("--" or "-" or "/"))
      {
        return Refuse($"'{args[i]}' is not a flag. Did you mean {(isCommand ? FlagOf(command) : InstanceFlag)}?");
      }
      if (isCommand)
      {
        commands.Add((command, args[i]));
        continue;
      }
      value ??= ++i < args.Count ? args[i] : "";
      if (!ServiceDefinition.IsInstanceName(value))
      {
        return Refuse($"{InstanceFlag} needs a name of 1 to {ServiceDefinition.MaxInstanceLength} letters, digits, '-' or '_', starting with a letter or digit, but got '{value}'.");
      }
      instances.Add(value.ToLowerInvariant());
    }

    if (commands.DistinctBy(c => c.Command).Count() > 1)
    {
      return Refuse($"Use one of these at a time: {string.Join(", ", commands.Select(c => c.Text))}.");
    }
    if (instances.Count > 1)
    {
      return Refuse($"Use {InstanceFlag} only once, but got: {string.Join(", ", instances)}.");
    }
    var instance = instances.SingleOrDefault();
    if (commands.Count == 0)
    {
      return new(null, instance, rest, null);
    }
    var (chosen, text) = commands[0];
    // Anywhere else, the arguments would be silently ignored, and somebody would expect them to work.
    var takesArguments = chosen == ManagementCommand.Install || (chosen == ManagementCommand.Uninstall && allowUninstallArguments);
    return !takesArguments && rest.Count > 0
      ? Refuse($"{text} takes no other arguments, but got: {string.Join(" ", rest)}")
      : new(chosen, instance, rest, null);
  }

  private static ManagementCommandLine Refuse(string error) => new(null, null, [], error);

  /// <summary>Takes <c>--name=value</c> apart. The prefix is empty when the argument cannot be a flag.</summary>
  private static (string Prefix, string Name, string? Value) Split(string argument, bool allowSlash)
  {
    var name = argument.TrimStart(allowSlash ? ['-', '/'] : ['-']);
    var prefix = argument[..^name.Length];
    var equals = name.IndexOf('=', StringComparison.Ordinal);
    return equals < 0 ? (prefix, name, null) : (prefix, name[..equals], name[(equals + 1)..]);
  }
}
