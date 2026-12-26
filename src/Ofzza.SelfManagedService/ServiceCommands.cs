namespace Ofzza.SelfManagedService;

/// <summary>
/// Decides what each management flag does, whatever the operating system. A command that finds nothing left to
/// do succeeds, so that scripts can repeat it.
/// </summary>
internal sealed class ServiceCommands(ServiceDefinition definition, ProgramEnvironment environment)
{
  private readonly string _name = definition.Name;

  public int Execute(ManagementCommand command, IReadOnlyList<string> programArguments)
  {
    if (environment.Services is not { } services)
    {
      return Fail($"{ManagementCommandLine.FlagOf(command)} is not supported on this system yet, only on Windows.");
    }
    try
    {
      var state = services.GetState(_name);
      return command switch
      {
        ManagementCommand.Install => Install(services, state, programArguments),
        ManagementCommand.Uninstall => Uninstall(services, state),
        ManagementCommand.Status => Say(Describe(state)),
        _ when state == ServiceState.NotInstalled => Fail($"{_name} is not installed. Use --install first."),
        ManagementCommand.Start => Start(services, state),
        ManagementCommand.Stop => Stop(services, state),
        ManagementCommand.Restart => Restart(services, state),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
      };
    }
    catch (ServiceManagerException e)
    {
      return Fail(e.NeedsAdministrator
        ? $"{ManagementCommandLine.FlagOf(command)} needs administrator rights. Open a terminal as administrator and try again."
        : e.Message);
    }
  }

  private int Install(IServiceManager services, ServiceState state, IReadOnlyList<string> arguments)
  {
    if (state != ServiceState.NotInstalled)
    {
      return Fail($"{_name} is already installed. Use --uninstall first to install it again.");
    }
    if (environment.ProgramPath is not { } path || Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
    {
      // Otherwise "dotnet" itself would be registered as the service.
      return Fail("Start the program through its own executable to install it, not through 'dotnet <file>.dll'.");
    }
    services.Create(definition, path, arguments);
    Say($"Installed {_name}. It starts with the system from now on.");
    services.Start(_name);
    return Say($"{_name} is running.");
  }

  private int Uninstall(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.NotInstalled)
    {
      return Say($"{_name} is not installed.");
    }
    if (state != ServiceState.Stopped)
    {
      services.Stop(_name);
    }
    services.Delete(_name);
    return Say($"Removed {_name}.");
  }

  private int Start(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.Running)
    {
      return Say($"{_name} is already running.");
    }
    services.Start(_name);
    return Say($"{_name} is running.");
  }

  private int Stop(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.Stopped)
    {
      return Say($"{_name} is already stopped.");
    }
    services.Stop(_name);
    return Say($"{_name} has stopped.");
  }

  private int Restart(IServiceManager services, ServiceState state)
  {
    if (state != ServiceState.Stopped)
    {
      services.Stop(_name);
    }
    services.Start(_name);
    return Say($"{_name} is running again.");
  }

  private string Describe(ServiceState state) => state switch
  {
    ServiceState.NotInstalled => $"{_name} is not installed.",
    _ => $"{_name} is installed: {state.ToString().ToLowerInvariant()}.",
  };

  private int Say(string text)
  {
    environment.Output.WriteLine(text);
    return ExitCodes.Done;
  }

  private int Fail(string text)
  {
    environment.Error.WriteLine(text);
    return ExitCodes.Failed;
  }
}
