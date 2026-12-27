namespace Ofzza.SelfManagedService;

/// <summary>What a program offers. What is installed is up to <c>--status</c>.</summary>
internal static class HelpText
{
  public static void Write(ManagedProgram program, ProgramEnvironment environment)
  {
    var name = Path.GetFileNameWithoutExtension(environment.ProgramPath) ?? program.Name;
    var service = program.HasSeveral ? $" [{ManagementCommandLine.ServiceFlag} <name>]" : "";
    var instance = program.AllowInstances ? $" [{ManagementCommandLine.InstanceFlag} <name>]" : "";
    List<(string Flag, string Meaning)> flags = program.HasSeveral
      ?
      [
        ("--install", "Install the services, which start with the system, or update them"),
        ("--uninstall", "Stop the services and remove them"),
        ("--purge", "With --uninstall: also delete the files that they keep"),
        ("--start", "Start the services"),
        ("--stop", "Stop the services, until they are started again or the system restarts"),
        ("--restart", "Stop the services and start them again"),
        ("--status", "Show which services are installed and running"),
        ("--help", "Show this text"),
        ($"{ManagementCommandLine.ServiceFlag} <name>", $"Only for one of the services below{(program.AllowSeparateInstall ? "" : ", but not with --install or --uninstall")}"),
      ]
      :
      [
        ("--install", "Install it as a service that starts with the system, or update it"),
        ("--uninstall", "Stop the service and remove it"),
        ("--purge", "With --uninstall: also delete the files that it keeps"),
        ("--start", "Start the service"),
        ("--stop", "Stop the service, until it is started again or the system restarts"),
        ("--restart", "Stop the service and start it again"),
        ("--status", "Show whether it is installed and running"),
        ("--help", "Show this text"),
      ];
    if (program.AllowInstances)
    {
      flags.Add(($"{ManagementCommandLine.InstanceFlag} <name>", $"Use a separate copy of the service{(program.HasSeveral ? "s" : "")}, with a name of its own"));
    }

    List<string> lines = [program.DisplayName ?? program.Name];
    if (program.Description is { } description)
    {
      lines.Add(description);
    }
    lines.AddRange(["", $"Usage: {name} [flag]{service}{instance} [arguments]", "", $"Without a flag, {(program.HasSeveral ? "the services run" : "it runs")} in this window until Ctrl+C is pressed.", ""]);
    lines.AddRange(Align(flags));
    if (environment.AllowSlash)
    {
      lines.AddRange(["", "Flags can also be written like /install."]);
    }
    if (program.HasSeveral)
    {
      lines.AddRange(["", "Services:"]);
      lines.AddRange(Align([.. program.Services.Select(s => (s.Key!, $"{(s.Definition.Description is { } about && about != program.Description ? $"{about} " : "")}Runs with {Describe(s)}."))]));
    }
    else
    {
      lines.AddRange(["", $"The service runs with {Describe(program.Services[0])}."]);
    }
    if (program.ArgumentsHelp is { } arguments)
    {
      lines.AddRange(["", $"Arguments, which --install keeps for the service{(program.HasSeveral ? "s" : "")}:", arguments.TrimEnd()]);
    }
    foreach (var line in lines)
    {
      environment.Output.WriteLine(line);
    }
  }

  private static IEnumerable<string> Align(List<(string Name, string Meaning)> entries)
  {
    var width = entries.Max(e => e.Name.Length);
    return entries.Select(e => $"  {e.Name.PadRight(width)}  {e.Meaning}");
  }

  private static string Describe(ManagedService service) => service.Definition.Account.Kind switch
  {
    AccountKind.FullRights => "full rights",
    AccountKind.Limited => "a limited account",
    _ => "an account that is chosen when it is installed",
  };
}
