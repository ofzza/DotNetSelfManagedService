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

  /// <param name="command">What to do.</param>
  /// <param name="programArguments">The arguments to keep for the service.</param>
  /// <param name="allArguments">The whole command line, to repeat it with administrator rights.</param>
  public int Execute(ManagementCommand command, IReadOnlyList<string> programArguments, IReadOnlyList<string> allArguments)
  {
    if (environment.Services is not { } services)
    {
      return Fail($"{ManagementCommandLine.FlagOf(command)} is not supported on this system yet, only on Windows.");
    }
    try
    {
      return Execute(command, services, programArguments);
    }
    catch (ServiceManagerException e) when (e.NeedsAdministrator)
    {
      return AskForApproval(command, services, allArguments);
    }
    catch (Exception e) when (IsExpected(e))
    {
      return Fail(e.Message);
    }
  }

  private int Execute(ManagementCommand command, IServiceManager services, IReadOnlyList<string> programArguments)
  {
    var state = services.GetState(Name);
    return command switch
    {
      ManagementCommand.Install => state == ServiceState.NotInstalled
        ? Install(services, programArguments)
        : Update(services, state, programArguments),
      ManagementCommand.Uninstall => Uninstall(services, state),
      ManagementCommand.Status => Status(services, state),
      _ when state == ServiceState.NotInstalled => Fail($"{Name} is not installed. Use --install{_instanceFlag} first."),
      ManagementCommand.Start => Start(services, state),
      ManagementCommand.Stop => Stop(services, state),
      ManagementCommand.Restart => Restart(services, state),
      _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
    };
  }

  private int AskForApproval(ManagementCommand command, IServiceManager services, IReadOnlyList<string> allArguments)
  {
    var flag = ManagementCommandLine.FlagOf(command);
    if (!environment.CanAskForApproval || OwnProgram is not { } program)
    {
      return Fail($"{flag} needs administrator rights. Open a terminal as administrator and try again.");
    }
    try
    {
      return services.RunAsAdministrator(program, allArguments, environment.Output, environment.Error);
    }
    catch (ServiceManagerException e)
    {
      return Fail($"{flag} needs administrator rights. {e.Message}");
    }
  }

  /// <summary>
  /// The program's own executable, or <see langword="null"/> when it was started as <c>dotnet program.dll</c>.
  /// Otherwise <c>dotnet</c> itself would become the service.
  /// </summary>
  private string? OwnProgram =>
    environment.ProgramPath is { } path && !Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? path : null;

  private int Install(IServiceManager services, IReadOnlyList<string> arguments)
  {
    if (OwnProgram is not { } program)
    {
      return NoOwnProgram();
    }
    var files = new InstalledFiles(services.InstallRoot, Name, services);
    var isInPlace = files.Contains(program);
    if (!isInPlace && files.HasFiles)
    {
      return NotOurFolder(files);
    }
    RequireAdministrator(services);
    if (isInPlace)
    {
      services.Create(_definition, program, ForService(arguments));
    }
    else
    {
      var installed = files.Stage(program, environment.ProgramFolder);
      try
      {
        files.Swap();
        services.Create(_definition, installed, ForService(arguments));
      }
      catch (Exception e) when (IsExpected(e))
      {
        files.PutBack();
        throw;
      }
    }
    Say($"Installed {Name} in {files.Folder}. It starts with the system from now on.");
    services.Start(Name);
    return Say($"{Name} is running.");
  }

  private int Update(IServiceManager services, ServiceState state, IReadOnlyList<string> arguments)
  {
    if (OwnProgram is not { } program)
    {
      return NoOwnProgram();
    }
    RequireAdministrator(services);
    var files = new InstalledFiles(services.InstallRoot, Name, services);
    var old = services.GetProgram(Name);
    if (files.HasFiles && !files.Contains(old.ProgramPath))
    {
      return NotOurFolder(files);
    }
    var isInPlace = files.Contains(program);
    if (isInPlace && arguments.Count == 0)
    {
      // The installed copy has nothing newer to offer.
      Say($"{Name} is already installed.");
      return Start(services, state);
    }

    var updated = isInPlace ? program : files.Stage(program, environment.ProgramFolder);
    try
    {
      if (state != ServiceState.Stopped)
      {
        services.Stop(Name);
      }
      if (!isInPlace)
      {
        files.Swap();
      }
      // Until the new version has proven itself, a restart after a crash would get in the way of the old one.
      services.Change(_definition, updated, arguments.Count > 0 ? ForService(arguments) : old.Arguments, restartAfterCrash: false);
      services.Start(Name);
      if (!services.StaysRunning(Name))
      {
        throw new ServiceManagerException($"{Name} stopped again right after it was started.");
      }
    }
    catch (Exception e) when (IsExpected(e))
    {
      return GoBack(services, files, old, state != ServiceState.Stopped, e.Message);
    }
    services.Change(_definition, updated, arguments.Count > 0 ? ForService(arguments) : old.Arguments, restartAfterCrash: true);
    files.Keep();
    return Say($"Updated {Name} in {files.Folder}. It is running.");
  }

  private int GoBack(IServiceManager services, InstalledFiles files, (string ProgramPath, IReadOnlyList<string> Arguments) old, bool start, string reason)
  {
    Fail($"The update failed: {reason}");
    try
    {
      if (services.GetState(Name) != ServiceState.Stopped)
      {
        services.Stop(Name);
      }
      files.PutBack();
      services.Change(_definition, old.ProgramPath, old.Arguments, restartAfterCrash: true);
      if (start)
      {
        services.Start(Name);
      }
      return Fail($"The old version of {Name} is back{(start ? ", and running" : "")}.");
    }
    catch (Exception e) when (IsExpected(e))
    {
      return Fail($"The old version could not be put back either: {e.Message}");
    }
  }

  private int Uninstall(IServiceManager services, ServiceState state)
  {
    // Otherwise they are easily forgotten, and keep running.
    var instances = Instances(services);
    var left = instances.Count == 0 ? null : $"Still installed: {string.Join(", ", instances.Select(s => s.Name))}. Use --uninstall {ManagementCommandLine.InstanceFlag} <name> to remove one.";
    if (state == ServiceState.NotInstalled)
    {
      Say($"{Name} is not installed.");
      return left is null ? ExitCodes.Done : Say(left);
    }

    RequireAdministrator(services);
    var files = new InstalledFiles(services.InstallRoot, Name, services);
    var ownsFolder = files.Contains(services.GetProgram(Name).ProgramPath);
    if (state != ServiceState.Stopped)
    {
      services.Stop(Name);
    }
    services.Delete(Name);
    Say($"Removed {Name}.");
    if (left is not null)
    {
      Say(left);
    }
    // Last, as this can include the files of the running program, which can then load nothing new.
    return ownsFolder && files.Remove(inUse: environment.ProgramPath is { } path && files.Contains(path))
      ? Say("Some of its files are still in use. They are removed when the system is restarted.")
      : ExitCodes.Done;
  }

  private int Start(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.Running)
    {
      return Say($"{Name} is already running.");
    }
    RequireAdministrator(services);
    services.Start(Name);
    return Say($"{Name} is running.");
  }

  private int Stop(IServiceManager services, ServiceState state)
  {
    if (state == ServiceState.Stopped)
    {
      return Say($"{Name} is already stopped.");
    }
    RequireAdministrator(services);
    services.Stop(Name);
    return Say($"{Name} has stopped.");
  }

  private int Restart(IServiceManager services, ServiceState state)
  {
    RequireAdministrator(services);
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

  /// <summary>The instance is part of what Windows starts, so that the service knows which one it is.</summary>
  private IReadOnlyList<string> ForService(IReadOnlyList<string> arguments) =>
    instance is null ? arguments : [ManagementCommandLine.InstanceFlag, instance, .. arguments];

  /// <summary>Called before the first change, so that nothing is left half done.</summary>
  private static void RequireAdministrator(IServiceManager services)
  {
    if (!services.HasAdministratorRights)
    {
      throw new ServiceManagerException("Administrator rights are needed.", needsAdministrator: true);
    }
  }

  private static bool IsExpected(Exception e) => e is ServiceManagerException || InstalledFiles.IsFileProblem(e);

  private int NoOwnProgram() => Fail("Start the program through its own executable to install it, not through 'dotnet <file>.dll'.");

  private int NotOurFolder(InstalledFiles files) =>
    Fail($"{files.Folder} already holds files that do not belong to the installed service. Move or delete that folder first.");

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
