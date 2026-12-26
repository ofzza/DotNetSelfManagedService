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
      ManagementCommand.Uninstall => Uninstall(services, state, programArguments),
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
    AccountCredentials? credentials = null;
    if (main.Account.GetAccount is { } getAccount)
    {
      credentials = Call("choose an account", () => getAccount(new(arguments, instance, environment.Output)));
      if (credentials is null)
      {
        return Fail("The installation was cancelled. Nothing was changed.");
      }
    }

    var isCreated = false;
    try
    {
      var installed = isInPlace ? program : files.Stage(program, environment.ProgramFolder);
      if (!isInPlace)
      {
        files.Swap();
      }
      services.Create(_definition, installed, ForService(arguments), credentials);
      isCreated = true;
      if (credentials is null)
      {
        SayInstalled(files);
      }
      services.Start(Name);
    }
    catch (Exception e) when (IsExpected(e) && (!isCreated || credentials is not null))
    {
      return UndoInstall(services, files, isCreated, isInPlace, arguments, credentials, e.Message);
    }
    if (credentials is not null)
    {
      SayInstalled(files);
    }
    return Say($"{Name} is running.");
  }

  private int SayInstalled(InstalledFiles files) => Say($"Installed {Name} in {files.Folder}. It starts with the system from now on.");

  /// <summary>
  /// A service that was created but does not start is normally left in place, so that somebody can find out why.
  /// With a custom account it is removed, as a wrong password can only be corrected by installing again.
  /// </summary>
  private int UndoInstall(IServiceManager services, InstalledFiles files, bool isCreated, bool isInPlace, IReadOnlyList<string> arguments, AccountCredentials? credentials, string reason)
  {
    Fail($"{Name} could not be installed: {reason}");
    try
    {
      if (isCreated)
      {
        if (services.GetState(Name) != ServiceState.Stopped)
        {
          services.Stop(Name);
        }
        services.Delete(Name);
      }
      if (!isInPlace)
      {
        files.PutBack();
      }
    }
    catch (Exception e) when (IsExpected(e))
    {
      Fail($"Not everything could be undone: {e.Message}");
    }
    if (credentials is not null)
    {
      AfterUninstall(arguments, [], credentials.Name);
    }
    return ExitCodes.Failed;
  }

  private void AfterUninstall(IReadOnlyList<string> installArguments, IReadOnlyList<string> arguments, string accountName) =>
    Call("clean up after its service", () =>
    {
      main.Account.AfterUninstall?.Invoke(new(installArguments, arguments, instance, accountName, environment.Output));
      return true;
    });

  /// <summary>Whatever goes wrong in the program must not leave the library's own work half done.</summary>
  private static T Call<T>(string purpose, Func<T> callback)
  {
    try
    {
      return callback();
    }
    catch (Exception e)
    {
      throw new ServiceManagerException($"The program failed to {purpose}: {e.Message}");
    }
  }

  private int Update(IServiceManager services, ServiceState state, IReadOnlyList<string> arguments)
  {
    if (OwnProgram is not { } program)
    {
      return NoOwnProgram();
    }
    RequireAdministrator(services);
    var files = new InstalledFiles(services.InstallRoot, Name, services);
    var old = services.GetInstalled(Name);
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

    var kind = _definition.Account.Kind;
    if (old.Account != kind && (old.Account == AccountKind.Custom || kind == AccountKind.Custom))
    {
      return Fail($"{Name} runs as {old.AccountName}, and an update cannot change that to the account of this version. Use --uninstall{_instanceFlag} first, and install it again.");
    }
    // Otherwise a service that was made safer in a new version would quietly keep its full rights.
    AccountKind? newAccount = old.Account == kind ? null : kind;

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
      services.Change(_definition, updated, arguments.Count > 0 ? ForService(arguments) : old.Arguments, newAccount, restartAfterCrash: false);
      services.Start(Name);
      if (!services.StaysRunning(Name))
      {
        throw new ServiceManagerException($"{Name} stopped again right after it was started.");
      }
    }
    catch (Exception e) when (IsExpected(e))
    {
      return GoBack(services, files, old, newAccount is null ? null : old.Account, state != ServiceState.Stopped, e.Message);
    }
    services.Change(_definition, updated, arguments.Count > 0 ? ForService(arguments) : old.Arguments, null, restartAfterCrash: true);
    files.Keep();
    return Say($"Updated {Name} in {files.Folder}. It is running.");
  }

  private int GoBack(IServiceManager services, InstalledFiles files, InstalledService old, AccountKind? oldAccount, bool start, string reason)
  {
    Fail($"The update failed: {reason}");
    try
    {
      if (services.GetState(Name) != ServiceState.Stopped)
      {
        services.Stop(Name);
      }
      files.PutBack();
      services.Change(_definition, old.ProgramPath, old.Arguments, oldAccount, restartAfterCrash: true);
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

  private int Uninstall(IServiceManager services, ServiceState state, IReadOnlyList<string> arguments)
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
    var installed = services.GetInstalled(Name);
    // Only for the account that belongs to this service alone. Looked up now, as it goes away with the service.
    var profile = installed.Account == AccountKind.Limited ? services.FindProfileFolder(installed.AccountName) : null;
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
    if (profile is not null)
    {
      Say($"Windows keeps the folder of its account, as the program may have stored something there: {profile}");
    }
    var result = ExitCodes.Done;
    if (installed.Account == AccountKind.Custom)
    {
      try
      {
        AfterUninstall(instance is null ? installed.Arguments : [.. installed.Arguments.Skip(2)], arguments, installed.AccountName);
      }
      catch (ServiceManagerException e)
      {
        result = Fail(e.Message);
      }
    }
    // Last, as this can include the files of the running program, which can then load nothing new.
    if (files.Contains(installed.ProgramPath) && files.Remove(inUse: environment.ProgramPath is { } path && files.Contains(path)))
    {
      Say("Some of its files are still in use. They are removed when the system is restarted.");
    }
    return result;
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
