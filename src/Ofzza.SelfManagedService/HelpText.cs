namespace Ofzza.SelfManagedService;

/// <summary>What a program offers. What is installed is up to <c>--status</c>.</summary>
internal static class HelpText
{
  public static void Write(ServiceDefinition definition, ProgramEnvironment environment)
  {
    var program = Path.GetFileNameWithoutExtension(environment.ProgramPath) ?? definition.Name;
    var instance = definition.AllowInstances ? $" [{ManagementCommandLine.InstanceFlag} <name>]" : "";
    List<(string Flag, string Meaning)> flags =
    [
      ("--install", "Install it as a service that starts with the system, or update it"),
      ("--uninstall", "Stop the service and remove it"),
      ("--start", "Start the service"),
      ("--stop", "Stop the service, until it is started again or the system restarts"),
      ("--restart", "Stop the service and start it again"),
      ("--status", "Show whether it is installed and running"),
      ("--help", "Show this text"),
    ];
    if (definition.AllowInstances)
    {
      flags.Add(($"{ManagementCommandLine.InstanceFlag} <name>", "Use a separate copy of the service, with a name of its own"));
    }
    var width = flags.Max(f => f.Flag.Length);

    List<string> lines = [definition.DisplayName ?? definition.Name];
    if (definition.Description is { } description)
    {
      lines.Add(description);
    }
    lines.AddRange(["", $"Usage: {program} [flag]{instance} [arguments]", "", "Without a flag, it runs in this window until Ctrl+C is pressed.", ""]);
    lines.AddRange(flags.Select(f => $"  {f.Flag.PadRight(width)}  {f.Meaning}"));
    if (environment.AllowSlash)
    {
      lines.AddRange(["", "Flags can also be written like /install."]);
    }
    lines.AddRange(["", $"The service runs with {Describe(definition.Account.Kind)}."]);
    if (definition.ArgumentsHelp is { } arguments)
    {
      lines.AddRange(["", "Arguments, which --install keeps for the service:", arguments.TrimEnd()]);
    }
    foreach (var line in lines)
    {
      environment.Output.WriteLine(line);
    }
  }

  private static string Describe(AccountKind account) => account switch
  {
    AccountKind.FullRights => "full rights",
    AccountKind.Limited => "a limited account",
    _ => "an account that is chosen when it is installed",
  };
}
