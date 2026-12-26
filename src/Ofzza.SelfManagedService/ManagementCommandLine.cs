namespace Ofzza.SelfManagedService;

internal enum ManagementCommand
{
  Install,
  Uninstall,
  Start,
  Stop,
  Restart,
  Status,
}

/// <summary>A command line, split into what this library handles and what belongs to the program.</summary>
/// <param name="Command">The management flag, or <see langword="null"/> to run the program's work.</param>
/// <param name="ProgramArguments">Everything else, in its original order.</param>
/// <param name="Error">Why the command line cannot be carried out, or <see langword="null"/>.</param>
internal sealed record ManagementCommandLine(ManagementCommand? Command, IReadOnlyList<string> ProgramArguments, string? Error)
{
  private static readonly Dictionary<string, ManagementCommand> Flags =
    Enum.GetValues<ManagementCommand>().ToDictionary(FlagOf, StringComparer.Ordinal);

  public static string FlagOf(ManagementCommand command) => $"--{command.ToString().ToLowerInvariant()}";

  public static ManagementCommandLine Parse(IReadOnlyList<string> args)
  {
    var commands = args.Where(Flags.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
    var rest = args.Where(a => !Flags.ContainsKey(a)).ToList();
    if (commands.Count > 1)
    {
      return new(null, rest, $"Use one of these at a time: {string.Join(", ", commands)}.");
    }
    if (commands.Count == 0)
    {
      return new(null, rest, null);
    }
    var command = Flags[commands[0]];
    // Anywhere else, the arguments would be silently ignored, and somebody would expect them to work.
    return command != ManagementCommand.Install && rest.Count > 0
      ? new(null, rest, $"{commands[0]} takes no other arguments, but got: {string.Join(" ", rest)}")
      : new(command, rest, null);
  }
}
