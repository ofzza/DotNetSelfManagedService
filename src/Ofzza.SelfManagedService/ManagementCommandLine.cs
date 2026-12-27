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
/// <param name="Service">The chosen service, as the program writes it, or <see langword="null"/> for all of them.</param>
/// <param name="Purge">Whether <c>--uninstall</c> also deletes the directories of the services.</param>
/// <param name="ProgramArguments">Everything else, in its original order.</param>
/// <param name="Error">Why the command line cannot be carried out, or <see langword="null"/>.</param>
internal sealed record ManagementCommandLine(ManagementCommand? Command, string? Instance, string? Service, bool Purge, IReadOnlyList<string> ProgramArguments, string? Error)
{
  public const string InstanceFlag = "--instance";
  public const string ServiceFlag = "--service";
  public const string PurgeFlag = "--purge";
  private const string InstanceName = "instance";
  private const string ServiceName = "service";
  private const string PurgeName = "purge";

  private static readonly Dictionary<string, ManagementCommand> Commands =
    new(Enum.GetValues<ManagementCommand>().ToDictionary(c => c.ToString()), StringComparer.OrdinalIgnoreCase)
    {
      ["h"] = ManagementCommand.Help,
      ["?"] = ManagementCommand.Help,
    };

  public static string FlagOf(ManagementCommand command) => $"--{command.ToString().ToLowerInvariant()}";

  /// <param name="args">The arguments of the program.</param>
  /// <param name="program">
  /// Decides which flags there are. <c>--instance</c> and <c>--service</c> belong to a program that has no
  /// instances or only one service.
  /// </param>
  /// <param name="allowSlash">Whether <c>/install</c> is a flag. On Linux it is a normal path.</param>
  public static ManagementCommandLine Parse(IReadOnlyList<string> args, ManagedProgram program, bool allowSlash)
  {
    // Before anything can be wrong with the other arguments, as this is what somebody tries who is lost.
    if (args.Any(a => Split(a, allowSlash) is ("--" or "-" or "/", var flag, null) && Commands.TryGetValue(flag, out var help) && help == ManagementCommand.Help))
    {
      return new(ManagementCommand.Help, null, null, false, [], null);
    }

    var commands = new List<(ManagementCommand Command, string Text)>();
    var instances = new List<string>();
    var chosenServices = new List<string>();
    var rest = new List<string>();
    for (var i = 0; i < args.Count; i++)
    {
      var (prefix, name, value) = Split(args[i], allowSlash);
      var isCommand = Commands.TryGetValue(name, out var command) && value is null;
      var isInstance = program.AllowInstances && name.Equals(InstanceName, StringComparison.OrdinalIgnoreCase);
      var isService = program.HasSeveral && name.Equals(ServiceName, StringComparison.OrdinalIgnoreCase);
      if (prefix.Length == 0 || !(isCommand || isInstance || isService))
      {
        rest.Add(args[i]);
        continue;
      }
      if (prefix is not ("--" or "-" or "/"))
      {
        return Refuse($"'{args[i]}' is not a flag. Did you mean {(isCommand ? FlagOf(command) : isInstance ? InstanceFlag : ServiceFlag)}?");
      }
      if (isCommand)
      {
        commands.Add((command, args[i]));
        continue;
      }
      value ??= ++i < args.Count ? args[i] : "";
      if (isService)
      {
        if (program.Services.FirstOrDefault(s => value.Equals(s.Key, StringComparison.OrdinalIgnoreCase)) is not { Key: { } key })
        {
          return Refuse($"There is no service '{value}'. Choose from: {string.Join(", ", program.Services.Select(s => s.Key))}.");
        }
        chosenServices.Add(key);
        continue;
      }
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
    if (chosenServices.Count > 1)
    {
      return Refuse($"Use {ServiceFlag} only once, or leave it out for all services, but got: {string.Join(", ", chosenServices)}.");
    }
    var instance = instances.SingleOrDefault();
    var service = chosenServices.SingleOrDefault();
    if (commands.Count == 0)
    {
      return new(null, instance, service, false, rest, null);
    }
    var (chosen, text) = commands[0];
    // Anywhere else, it belongs to the program.
    var purge = false;
    if (chosen == ManagementCommand.Uninstall)
    {
      (rest, purge) = TakePurge(rest, allowSlash);
    }
    if (service is not null && !program.AllowSeparateInstall && chosen is (ManagementCommand.Install or ManagementCommand.Uninstall))
    {
      return Refuse($"The services of this program belong together. Use {text} without {ServiceFlag}.");
    }
    // Anywhere else, the arguments would be silently ignored, and somebody would expect them to work.
    var takesArguments = chosen == ManagementCommand.Install
      || (chosen == ManagementCommand.Uninstall
        && (program.BeforeUninstall is not null || program.AfterUninstall is not null
          || program.Services.Any(s => (service is null || s.Key == service) && s.Definition.Account.AfterUninstall is not null)));
    return !takesArguments && rest.Count > 0
      ? Refuse($"{text} takes no other arguments, but got: {string.Join(" ", rest)}.")
      : new(chosen, instance, service, purge, rest, null);
  }

  /// <summary>Takes <c>--purge</c> out of the arguments of <c>--uninstall</c>, in any style.</summary>
  public static (List<string> Others, bool Purge) TakePurge(IReadOnlyList<string> arguments, bool allowSlash)
  {
    List<string> rest = [.. arguments.Where(a => !(Split(a, allowSlash) is ("--" or "-" or "/", var name, null) && name.Equals(PurgeName, StringComparison.OrdinalIgnoreCase)))];
    return (rest, rest.Count < arguments.Count);
  }

  private static ManagementCommandLine Refuse(string error) => new(null, null, null, false, [], error);

  /// <summary>Takes <c>--name=value</c> apart. The prefix is empty when the argument cannot be a flag.</summary>
  private static (string Prefix, string Name, string? Value) Split(string argument, bool allowSlash)
  {
    var name = argument.TrimStart(allowSlash ? ['-', '/'] : ['-']);
    var prefix = argument[..^name.Length];
    var equals = name.IndexOf('=', StringComparison.Ordinal);
    return equals < 0 ? (prefix, name, null) : (prefix, name[..equals], name[(equals + 1)..]);
  }
}
