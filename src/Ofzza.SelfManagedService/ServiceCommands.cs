namespace Ofzza.SelfManagedService;

/// <summary>
/// Decides what each management flag does, whatever the operating system. A command that finds nothing left to
/// do succeeds, so that scripts can repeat it.
/// </summary>
/// <param name="program">The program and its services.</param>
/// <param name="instance">The instance to manage, or <see langword="null"/> for the main one.</param>
/// <param name="service">The only service to manage, or <see langword="null"/> for all of them.</param>
/// <param name="environment">What the library needs from the outside.</param>
internal sealed class ServiceCommands(ManagedProgram program, string? instance, string? service, ProgramEnvironment environment)
{
  private const char InstanceSeparator = '$';

  private readonly string _instanceFlag = instance is null ? "" : $" {ManagementCommandLine.InstanceFlag} {instance}";

  /// <summary>The program with its instance. All its services run from the folder with this name.</summary>
  private string ProgramName => instance is null ? program.Name : program.Name + InstanceSeparator + instance;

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
      var installed = Installed(services);
      // The approved copy gets the answers as its arguments, and has no terminal to ask in.
      if (environment.CanAskForApproval && Question(command) is { } ask)
      {
        if (Call($"prepare {ManagementCommandLine.FlagOf(command)}", () => ask(Setup(programArguments, installed, installed))) is { } answer)
        {
          programArguments = answer;
          allArguments = CommandLine(command, answer);
        }
        else if (command == ManagementCommand.Uninstall && installed.Count == 0)
        {
          return Uninstall(services, FindTargets(services), programArguments, installed, cleansUpAgain: false);
        }
        else
        {
          return Fail("It was cancelled. Nothing was changed.");
        }
      }
      return Execute(command, services, programArguments, installed);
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

  private Func<SetupContext, IReadOnlyList<string>?>? Question(ManagementCommand command) => command switch
  {
    // Installing is refused anyway without an own program, so there is nothing to ask.
    ManagementCommand.Install when OwnProgram is not null => program.BeforeInstall,
    ManagementCommand.Uninstall => program.BeforeUninstall,
    _ => null,
  };

  private SetupContext Setup(IReadOnlyList<string> arguments, IReadOnlyList<string> before, IReadOnlyList<string> now) => new()
  {
    Arguments = arguments,
    Instance = instance,
    Service = service,
    InstalledBefore = before,
    InstalledNow = now,
    Output = environment.Output,
  };

  /// <summary>The installed services, by the names that the program uses for them.</summary>
  private List<string> Installed(IServiceManager services) =>
    [.. FindTargets(services).Where(t => t.IsInstalled).Select(t => t.Service.Key ?? t.Service.Definition.Name)];

  private IReadOnlyList<string> CommandLine(ManagementCommand command, IReadOnlyList<string> arguments) =>
  [
    ManagementCommandLine.FlagOf(command),
    .. service is null ? (string[])[] : [ManagementCommandLine.ServiceFlag, service],
    .. instance is null ? (string[])[] : [ManagementCommandLine.InstanceFlag, instance],
    .. arguments,
  ];

  private List<Target> FindTargets(IServiceManager services) =>
    [.. program.Services.Select(s =>
    {
      var definition = s.Definition.ForInstance(instance);
      return new Target(s, definition, services.GetState(definition.Name), service is null || s.Key == service);
    })];

  private int Execute(ManagementCommand command, IServiceManager services, IReadOnlyList<string> programArguments, IReadOnlyList<string> installed)
  {
    var all = FindTargets(services);
    List<Target> chosen = [.. all.Where(t => t.IsChosen)];
    return command switch
    {
      ManagementCommand.Install => Install(services, all, programArguments, installed),
      ManagementCommand.Uninstall => Uninstall(services, chosen, programArguments, installed, cleansUpAgain: program.BeforeUninstall is not null && program.AfterUninstall is not null),
      ManagementCommand.Status => Status(services, chosen),
      _ when chosen.All(t => !t.IsInstalled) => Fail($"{(chosen.Count == 1 ? chosen[0].Name : ProgramName)} is not installed. Use --install{FlagsFor(chosen)} first."),
      // Somebody who only installed some of the services does not have to name them each time.
      ManagementCommand.Start => Start(services, [.. chosen.Where(t => t.IsInstalled)]),
      ManagementCommand.Stop => Stop(services, [.. chosen.Where(t => t.IsInstalled)]),
      ManagementCommand.Restart => Restart(services, [.. chosen.Where(t => t.IsInstalled)]),
      _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
    };
  }

  /// <summary>One service, and what was found out about it before anything changes.</summary>
  private sealed record Target(ManagedService Service, ServiceDefinition Definition, ServiceState State, bool IsChosen)
  {
    public string Name => Definition.Name;
    public ServiceAccount Account => Definition.Account;
    public bool IsInstalled => State != ServiceState.NotInstalled;
    public bool IsStopped => State is ServiceState.NotInstalled or ServiceState.Stopped;
  }

  /// <summary>What to add to <c>--install</c> or <c>--uninstall</c> to mean only these services.</summary>
  private string FlagsFor(IReadOnlyList<Target> targets) =>
    (program.AllowSeparateInstall && targets is [{ Service.Key: { } key }] ? $" {ManagementCommandLine.ServiceFlag} {key}" : "") + _instanceFlag;

  private int AskForApproval(ManagementCommand command, IServiceManager services, IReadOnlyList<string> allArguments)
  {
    var flag = ManagementCommandLine.FlagOf(command);
    if (!environment.CanAskForApproval || OwnProgram is not { } path)
    {
      return Fail($"{flag} needs administrator rights. Open a terminal as administrator and try again.");
    }
    try
    {
      return services.RunAsAdministrator(path, allArguments, environment.Output, environment.Error);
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

  /// <summary>
  /// Adds the chosen services that are missing. As all services run from the same files, a new version also
  /// updates the installed ones that were not chosen.
  /// </summary>
  private int Install(IServiceManager services, IReadOnlyList<Target> all, IReadOnlyList<string> arguments, IReadOnlyList<string> installed)
  {
    if (OwnProgram is not { } path)
    {
      return Fail("Start the program through its own executable to install it, not through 'dotnet <file>.dll'.");
    }
    var files = new InstalledFiles(services.InstallRoot, ProgramName, services);
    if (FindUnknown(services, files) is { Count: > 0 } unknown)
    {
      return Fail(Explain(unknown));
    }
    var isInPlace = files.Contains(path);
    var isFirst = all.All(t => !t.IsInstalled);
    if (isFirst && !isInPlace && files.HasFiles)
    {
      return NotOurFolder(files);
    }
    RequireAdministrator(services);

    List<Change> changes = [];
    List<Target> unchanged = [];
    foreach (var target in all)
    {
      if (!target.IsInstalled)
      {
        if (target.IsChosen)
        {
          changes.Add(new(target, null, ForService(target, arguments), null));
        }
        continue;
      }
      var old = services.GetInstalled(target.Name);
      var hasNewArguments = target.IsChosen && arguments.Count > 0;
      // The installed copy has no newer files to offer.
      if (isInPlace && !hasNewArguments)
      {
        unchanged.Add(target);
        continue;
      }
      var kind = target.Account.Kind;
      if (old.Account != kind && (old.Account == AccountKind.Custom || kind == AccountKind.Custom))
      {
        return Fail($"{target.Name} runs as {old.AccountName}, and an update cannot change that to the account of this version. Use --uninstall{FlagsFor([target])} first, and install it again.");
      }
      // Otherwise a service that was made safer in a new version would quietly keep its full rights.
      changes.Add(new(target, old, hasNewArguments ? ForService(target, arguments) : old.Arguments, old.Account == kind ? null : kind));
    }
    if (!isFirst && files.HasFiles && !isInPlace && !changes.Any(c => c.Old is { } old && files.Contains(old.ProgramPath)))
    {
      return NotOurFolder(files);
    }

    var result = changes.Count == 0 ? ExitCodes.Done : Apply(services, files, changes, isFirst, path, isInPlace, arguments);
    if (result == ExitCodes.Done)
    {
      foreach (var target in unchanged.Where(t => t.IsChosen))
      {
        Say($"{target.Name} is already installed.");
        Start(services, [target]);
      }
    }
    return result == ExitCodes.Done && changes.Count > 0 && !TryCallback("finish its installation", program.AfterInstall, arguments, installed, services)
      ? ExitCodes.Failed
      : result;
  }

  /// <summary>What an installation does to one service.</summary>
  /// <param name="Target">The service.</param>
  /// <param name="Old">What is installed now, or <see langword="null"/> when the service is added.</param>
  /// <param name="Arguments">What it is started with from now on.</param>
  /// <param name="NewAccount">The kind of account to change to, or <see langword="null"/> to keep the account.</param>
  private sealed record Change(Target Target, InstalledService? Old, IReadOnlyList<string> Arguments, AccountKind? NewAccount)
  {
    public string Name => Target.Name;

    /// <summary>A service that nobody asked for keeps being stopped.</summary>
    public bool Starts => Target.IsChosen || !Target.IsStopped;

    public AccountCredentials? Credentials { get; set; }
    public bool IsCreated { get; set; }
  }

  /// <summary>Makes all changes, or none.</summary>
  private int Apply(IServiceManager services, InstalledFiles files, IReadOnlyList<Change> changes, bool isFirst, string path, bool isInPlace, IReadOnlyList<string> arguments)
  {
    List<Change> added = [.. changes.Where(c => c.Old is null)];
    List<Change> updated = [.. changes.Where(c => c.Old is not null)];
    // What somebody chose for the account cannot be corrected later, so such a service is not left behind.
    var staysWhenNotStarting = isFirst && added.All(c => c.Target.Account.Kind != AccountKind.Custom);
    var hasBegun = false;
    var isComplete = false;
    try
    {
      foreach (var change in added)
      {
        if (change.Target.Account.GetAccount is { } getAccount)
        {
          change.Credentials = Call("choose an account", () => getAccount(new(arguments, instance, environment.Output)))
            ?? throw new ServiceManagerException("It was cancelled.");
        }
      }

      var installedPath = isInPlace ? path : files.Stage(path, environment.ProgramFolder);
      hasBegun = true;
      foreach (var change in updated.AsEnumerable().Reverse().Where(c => !c.Target.IsStopped))
      {
        services.Stop(change.Name);
      }
      if (!isInPlace)
      {
        files.Swap();
      }
      foreach (var change in changes)
      {
        if (change.Old is null)
        {
          services.Create(change.Target.Definition, installedPath, change.Arguments, change.Credentials);
          change.IsCreated = true;
        }
        else
        {
          // Until the new version has proven itself, a restart after a crash would get in the way of the old one.
          services.Change(change.Target.Definition, installedPath, change.Arguments, change.NewAccount, restartAfterCrash: false);
        }
      }
      if (staysWhenNotStarting)
      {
        isComplete = true;
        return StartFirst(services, files, added);
      }

      List<Change> starting = [.. changes.Where(c => c.Starts)];
      foreach (var change in starting)
      {
        services.Start(change.Name);
      }
      // A first installation has nothing better to go back to.
      if (!isFirst && starting.Find(c => !services.StaysRunning(c.Name)) is { } stopped)
      {
        throw new ServiceManagerException($"{stopped.Name} stopped again right after it was started.");
      }
      foreach (var change in updated)
      {
        services.Change(change.Target.Definition, installedPath, change.Arguments, null, restartAfterCrash: true);
      }
      isComplete = true;
    }
    catch (Exception e) when (!isComplete && IsExpected(e))
    {
      return GoBack(services, files, added, updated, hasBegun, isInPlace, arguments, e.Message);
    }

    files.Keep();
    foreach (var change in changes)
    {
      if (change.Old is null)
      {
        SayInstalled(change, files);
        Say($"{change.Name} is running.");
      }
      else
      {
        Say($"Updated {change.Name} in {files.Folder}. It is {(change.Starts ? "running" : "stopped, as before")}.");
      }
    }
    return ExitCodes.Done;
  }

  /// <summary>
  /// A service that does not start in its first installation is left in place, so that somebody can find out why.
  /// </summary>
  private int StartFirst(IServiceManager services, InstalledFiles files, IReadOnlyList<Change> added)
  {
    foreach (var change in added)
    {
      SayInstalled(change, files);
    }
    var result = ExitCodes.Done;
    foreach (var change in added)
    {
      try
      {
        services.Start(change.Name);
        Say($"{change.Name} is running.");
      }
      catch (Exception e) when (IsExpected(e))
      {
        result = Fail(e.Message);
      }
    }
    return result;
  }

  private int SayInstalled(Change change, InstalledFiles files) =>
    Say($"Installed {change.Name} in {files.Folder}. It starts with the system from now on.");

  /// <summary>Removes the services that were just added, and puts the old version of the others back.</summary>
  private int GoBack(IServiceManager services, InstalledFiles files, IReadOnlyList<Change> added, IReadOnlyList<Change> updated, bool hasBegun, bool isInPlace, IReadOnlyList<string> arguments, string reason)
  {
    Fail(updated.Count > 0 ? $"The update failed: {reason}" : $"{string.Join(" and ", added.Select(c => c.Name))} could not be installed: {reason}");
    try
    {
      foreach (var change in added.Reverse().Where(c => c.IsCreated))
      {
        StopIfNeeded(services, change.Name);
        services.Delete(change.Name);
      }
      if (hasBegun)
      {
        foreach (var change in updated.Reverse())
        {
          StopIfNeeded(services, change.Name);
        }
      }
      if (!isInPlace)
      {
        files.PutBack();
      }
      if (hasBegun)
      {
        foreach (var change in updated)
        {
          var old = change.Old!;
          services.Change(change.Target.Definition, old.ProgramPath, old.Arguments, change.NewAccount is null ? null : old.Account, restartAfterCrash: true);
        }
      }
    }
    catch (Exception e) when (IsExpected(e))
    {
      Fail(updated.Count > 0 ? $"The old version could not be put back either: {e.Message}" : $"Not everything could be undone: {e.Message}");
      updated = [];
    }
    // One that does not start must not keep the others from starting.
    foreach (var change in hasBegun ? updated : [])
    {
      try
      {
        if (!change.Target.IsStopped)
        {
          services.Start(change.Name);
        }
        Fail($"The old version of {change.Name} is back{(change.Target.IsStopped ? "" : ", and running")}.");
      }
      catch (Exception e) when (IsExpected(e))
      {
        Fail($"The old version of {change.Name} is back, but does not start: {e.Message}");
      }
    }
    foreach (var change in added.Reverse())
    {
      if (change.Credentials is { } credentials)
      {
        TryAfterUninstall(change.Target, arguments, [], credentials.Name);
      }
    }
    return ExitCodes.Failed;
  }

  private static void StopIfNeeded(IServiceManager services, string name)
  {
    if (services.GetState(name) != ServiceState.Stopped)
    {
      services.Stop(name);
    }
  }

  private bool TryAfterUninstall(Target target, IReadOnlyList<string> installArguments, IReadOnlyList<string> arguments, string accountName) =>
    TryCall("clean up after its service", () => target.Account.AfterUninstall?.Invoke(new(installArguments, arguments, instance, accountName, environment.Output)));

  private bool TryCallback(string purpose, Action<SetupContext>? callback, IReadOnlyList<string> arguments, IReadOnlyList<string> before, IServiceManager services) =>
    callback is null || TryCall(purpose, () => callback(Setup(arguments, before, Installed(services))));

  private bool TryCall(string purpose, Action callback)
  {
    try
    {
      return Call(purpose, () =>
      {
        callback();
        return true;
      });
    }
    catch (ServiceManagerException e)
    {
      Fail(e.Message);
      return false;
    }
  }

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

  /// <summary>
  /// Services that run from the installed files, but that this version does not have. Replacing the files would
  /// break them, and only the version that has them can clean up their accounts.
  /// </summary>
  private List<(string Name, ServiceState State, string ProgramPath)> FindUnknown(IServiceManager services, InstalledFiles files)
  {
    var known = program.Services.Select(s => s.Definition.ForInstance(instance).Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var suffix = instance is null ? "" : InstanceSeparator + instance;
    return [.. services.Find(program.Name)
      .Where(s => !known.Contains(s.Name) && s.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
      .Where(s =>
      {
        var name = s.Name[..^suffix.Length];
        return !name.Contains(InstanceSeparator, StringComparison.Ordinal)
          && (name.Equals(program.Name, StringComparison.OrdinalIgnoreCase) || name.StartsWith(program.ServicePrefix, StringComparison.OrdinalIgnoreCase));
      })
      .Select(s => (s.Name, s.State, services.GetInstalled(s.Name).ProgramPath))
      // Another program can have a name that looks like one of these services.
      .Where(s => files.Contains(s.ProgramPath))
      .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
  }

  private string Explain(List<(string Name, ServiceState State, string ProgramPath)> unknown)
  {
    var names = string.Join(" and ", unknown.Select(s => s.Name));
    // Without the others, when both versions allow that. The installed one says so when it does not.
    var separate = program.AllowSeparateInstall && unknown is [var only] && only.Name.StartsWith(program.ServicePrefix, StringComparison.OrdinalIgnoreCase)
      ? $" {ManagementCommandLine.ServiceFlag} {only.Name[program.ServicePrefix.Length..].Split(InstanceSeparator)[0]}"
      : "";
    return $"{names} {(unknown.Count == 1 ? "is" : "are")} installed, but not part of this version. Use the installed version to remove {(unknown.Count == 1 ? "it" : "them")} first: \"{unknown[0].ProgramPath}\" --uninstall{separate}{_instanceFlag}";
  }

  /// <param name="services">The services of the system.</param>
  /// <param name="chosen">What to remove.</param>
  /// <param name="arguments">The program arguments given with the flag.</param>
  /// <param name="installedBefore">The services of the program that are installed.</param>
  /// <param name="cleansUpAgain">
  /// Whether the program cleans up although nothing is installed. It has said that something was left, for
  /// example because it could only be deleted after a restart.
  /// </param>
  private int Uninstall(IServiceManager services, IReadOnlyList<Target> chosen, IReadOnlyList<string> arguments, IReadOnlyList<string> installedBefore, bool cleansUpAgain)
  {
    var files = new InstalledFiles(services.InstallRoot, ProgramName, services);
    if (service is null && FindUnknown(services, files) is { Count: > 0 } unknown)
    {
      return Fail(Explain(unknown));
    }
    cleansUpAgain &= installedBefore.Count == 0;
    if (cleansUpAgain)
    {
      RequireAdministrator(services);
    }
    // Otherwise they are easily forgotten, and keep running.
    var instances = Instances(services, chosen);
    var left = instances.Count == 0 ? null : $"Still installed: {string.Join(", ", instances.Select(s => s.Name))}. Use --uninstall {ManagementCommandLine.InstanceFlag} <name> to remove one.";
    foreach (var target in chosen.Where(t => !t.IsInstalled))
    {
      Say($"{target.Name} is not installed.");
    }
    List<Target> targets = [.. chosen.Where(t => t.IsInstalled).Reverse()];
    if (targets.Count == 0)
    {
      if (left is not null)
      {
        Say(left);
      }
      return !cleansUpAgain || TryCallback("clean up", program.AfterUninstall, arguments, installedBefore, services) ? ExitCodes.Done : ExitCodes.Failed;
    }

    RequireAdministrator(services);
    foreach (var target in targets.Where(t => !t.IsStopped))
    {
      services.Stop(target.Name);
    }
    var result = ExitCodes.Done;
    var ranFromFolder = false;
    foreach (var target in targets)
    {
      var installed = services.GetInstalled(target.Name);
      ranFromFolder |= files.Contains(installed.ProgramPath);
      // Only for the account that belongs to this service alone. Looked up now, as it goes away with the service.
      var profile = installed.Account == AccountKind.Limited ? services.FindProfileFolder(installed.AccountName) : null;
      services.Delete(target.Name);
      Say($"Removed {target.Name}.");
      if (profile is not null)
      {
        Say($"Windows keeps the folder of its account, as the program may have stored something there: {profile}");
      }
      // Right away, as it would never be called if removing the next service failed.
      if (installed.Account == AccountKind.Custom && !TryAfterUninstall(target, [.. installed.Arguments.Skip(ForService(target, []).Count)], arguments, installed.AccountName))
      {
        result = ExitCodes.Failed;
      }
    }
    if (left is not null)
    {
      Say(left);
    }
    if (Installed(services).Count == 0 && !TryCallback("clean up", program.AfterUninstall, arguments, installedBefore, services))
    {
      result = ExitCodes.Failed;
    }
    // Last, as this can include the files of the running program, which can then load nothing new.
    if (ranFromFolder && !IsStillUsed(services, files) && files.Remove(inUse: environment.ProgramPath is { } path && files.Contains(path)))
    {
      Say("Some of its files are still in use. They are removed when the system is restarted.");
    }
    return result;
  }

  private bool IsStillUsed(IServiceManager services, InstalledFiles files) =>
    program.HasSeveral && (FindUnknown(services, files).Count > 0
      || program.Services.Any(s => services.GetState(s.Definition.ForInstance(instance).Name) != ServiceState.NotInstalled));

  private int Start(IServiceManager services, IReadOnlyList<Target> targets)
  {
    foreach (var target in targets)
    {
      if (target.State == ServiceState.Running)
      {
        Say($"{target.Name} is already running.");
        continue;
      }
      RequireAdministrator(services);
      services.Start(target.Name);
      Say($"{target.Name} is running.");
    }
    return ExitCodes.Done;
  }

  private int Stop(IServiceManager services, IReadOnlyList<Target> targets)
  {
    foreach (var target in targets.Reverse())
    {
      if (target.State == ServiceState.Stopped)
      {
        Say($"{target.Name} is already stopped.");
        continue;
      }
      RequireAdministrator(services);
      services.Stop(target.Name);
      Say($"{target.Name} has stopped.");
    }
    return ExitCodes.Done;
  }

  private int Restart(IServiceManager services, IReadOnlyList<Target> targets)
  {
    RequireAdministrator(services);
    foreach (var target in targets.Reverse().Where(t => !t.IsStopped))
    {
      services.Stop(target.Name);
    }
    foreach (var target in targets)
    {
      services.Start(target.Name);
      Say($"{target.Name} is running again.");
    }
    return ExitCodes.Done;
  }

  private int Status(IServiceManager services, IReadOnlyList<Target> targets)
  {
    foreach (var (name, state) in targets.Select(t => (t.Name, t.State)).Concat(Instances(services, targets)))
    {
      Say(state == ServiceState.NotInstalled
        ? $"{name} is not installed."
        : $"{name} is installed: {state.ToString().ToLowerInvariant()}.");
    }
    if (service is null)
    {
      foreach (var unknown in FindUnknown(services, new(services.InstallRoot, ProgramName, services)))
      {
        Say($"{unknown.Name} is installed, but not part of this version: {unknown.State.ToString().ToLowerInvariant()}.");
      }
    }
    return ExitCodes.Done;
  }

  /// <summary>The installed instances, when the flag was not about a single one.</summary>
  private List<(string Name, ServiceState State)> Instances(IServiceManager services, IReadOnlyList<Target> targets) =>
    program.AllowInstances && instance is null
      ? [.. targets.SelectMany(t => services.Find(t.Definition.InstancePrefix)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)]
      : [];

  /// <summary>The service and the instance are part of what Windows starts, so that the program knows which one it is.</summary>
  private IReadOnlyList<string> ForService(Target target, IReadOnlyList<string> arguments) =>
  [
    .. target.Service.Key is { } key ? (string[])[ManagementCommandLine.ServiceFlag, key] : [],
    .. instance is null ? (string[])[] : [ManagementCommandLine.InstanceFlag, instance],
    .. arguments,
  ];

  /// <summary>Called before the first change, so that nothing is left half done.</summary>
  private static void RequireAdministrator(IServiceManager services)
  {
    if (!services.HasAdministratorRights)
    {
      throw new ServiceManagerException("Administrator rights are needed.", needsAdministrator: true);
    }
  }

  private static bool IsExpected(Exception e) => e is ServiceManagerException || InstalledFiles.IsFileProblem(e);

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
