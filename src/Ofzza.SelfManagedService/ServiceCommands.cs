namespace Ofzza.SelfManagedService;

/// <summary>
/// Decides what each management flag does, whatever the operating system. A command that finds nothing left to
/// do succeeds, so that scripts can repeat it.
/// </summary>
internal sealed class ServiceCommands(ServiceDefinition main, string? instance, ProgramEnvironment environment)
{
  private readonly ServiceDefinition _definition = main.ForInstance(instance);
  private readonly string _instanceFlag = instance is null ? "" : $" {ManagementCommandLine.InstanceFlag} {instance}";

  private string Name => _definition.Name;

  public int Execute(ManagementCommand command, IReadOnlyList<string> programArguments)
  {
    if (environment.Services is not { } services)
    {
      return Fail($"{ManagementCommandLine.FlagOf(command)} is not supported on this system yet, only on Windows.");
    }
    try
    {
      var state = services.GetState(Name);
      return command switch
      {
        ManagementCommand.Install => Install(services, state, programArguments),
        ManagementCommand.Uninstall => Uninstall(services, state),
        ManagementCommand.Status => Status(services, state),
        _ when state == ServiceState.NotInstalled => Fail($"{Name} is not installed. Use --install{_instanceFlag} first."),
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
      return Fail($"{Name} is already installed. Use --uninstall{_instanceFlag} first to install it again.");
    }
    if (environment.ProgramPath is not { } path || Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
    {
      // Otherwise "dotnet" itself would be registered as the service.
      return Fail("Start the program through its own executable to install it, not through 'dotnet <file>.dll'.");
    }
    // The instance is part of what Windows starts, so that the service knows which one it is.
    services.Create(_definition, path, instance is null ? arguments : [ManagementCommandLine.InstanceFlag, instance, .. arguments]);
    Say($"Installed {Name}. It starts with the system from now on.");
    services.Start(Name);
    return Say($"{Name} is running.");
  }

  private int Uninstall(IServiceManager services, ServiceState state)
  {
    if (state is not (ServiceState.NotInstalled or ServiceState.Stopped))
    {
      services.Stop(Name);
    }
    if (state != ServiceState.NotInstalled)
    {
      services.Delete(Name);
    }
    Say(state == ServiceState.NotInstalled ? $"{Name} is not installed." : $"Removed {Name}.");
    // Otherwise they are easily forgotten, and keep running.
    var left = Instances(services);
    return left.Count == 0 ? ExitCodes.Done : Say($"Still installed: {string.Join(", ", left.Select(s => s.Name))}. Use --uninstall {ManagementCommandLine.InstanceFlag} <name> to remove one.");
  }

  private int Start(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.Running)
    {
      return Say($"{Name} is already running.");
    }
    services.Start(Name);
    return Say($"{Name} is running.");
  }

  private int Stop(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.Stopped)
    {
      return Say($"{Name} is already stopped.");
    }
    services.Stop(Name);
    return Say($"{Name} has stopped.");
  }

  private int Restart(IServiceManager services, ServiceState state)
  {
    if (state != ServiceState.Stopped)
    {
      services.Stop(Name);
    }
    services.Start(Name);
    return Say($"{Name} is running again.");
  }

  private int Status(IServiceManager services, ServiceState state)
  {
    foreach (var service in Instances(services).Prepend((Name, State: state)))
    {
      Say(service.State == ServiceState.NotInstalled
        ? $"{service.Name} is not installed."
        : $"{service.Name} is installed: {service.State.ToString().ToLowerInvariant()}.");
    }
    return ExitCodes.Done;
  }

  /// <summary>The installed instances, when the flag was not about a single one.</summary>
  private List<(string Name, ServiceState State)> Instances(IServiceManager services) =>
    main.AllowInstances && instance is null
      ? [.. services.Find(main.InstancePrefix).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)]
      : [];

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
