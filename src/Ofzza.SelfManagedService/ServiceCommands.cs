using System.Runtime.InteropServices;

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

  private ServiceDirectories DirectoriesOf(IServiceManager services) => new(program.Name, instance, services.Directories);

  /// <summary>The program with its instance. All its services run from the folder with this name.</summary>
  private string ProgramName => instance is null ? program.Name : program.Name + InstanceSeparator + instance;

  /// <param name="command">What to do.</param>
  /// <param name="programArguments">The arguments to keep for the service.</param>
  /// <param name="allArguments">The whole command line, to repeat it with administrator rights.</param>
  /// <param name="purge">Whether uninstalling also deletes the directories of the services.</param>
  public int Execute(ManagementCommand command, IReadOnlyList<string> programArguments, IReadOnlyList<string> allArguments, bool purge = false)
  {
    if (environment.Services is not { } services)
    {
      return Fail($"{ManagementCommandLine.FlagOf(command)} is not supported on this system yet, only on Windows.");
    }
    try
    {
      if (command == ManagementCommand.Install && WhyNotInstallable() is { } reason)
      {
        return Fail(reason);
      }
      if (command == ManagementCommand.Install || purge)
      {
        // Refuses when there are several, before anything is asked or changed.
        _ = DirectoriesOf(services).Find();
      }
      var setup = FindSetup(services, programArguments) with { Purge = purge };
      // The approved copy gets the answers as its arguments, and has no terminal to ask in.
      if (environment.CanAskForApproval && Question(command) is { } ask)
      {
        if (Call($"prepare {ManagementCommandLine.FlagOf(command)}", () => ask(setup)) is { } answer)
        {
          if (command == ManagementCommand.Uninstall)
          {
            var (rest, isAdded) = ManagementCommandLine.TakePurge(answer, environment.AllowSlash);
            setup = setup with { Purge = purge || isAdded };
            answer = rest;
          }
          setup = setup with { Arguments = answer };
          allArguments = CommandLine(command, setup);
        }
        // With --purge, the program may have asked whether to delete something, so this can mean no.
        else if (command == ManagementCommand.Uninstall && setup.InstalledBefore.Count == 0 && !HasSomethingToPurge(services, setup))
        {
          return Uninstall(services, [.. FindTargets(services).Where(t => t.IsChosen)], setup, cleansUpAgain: false);
        }
        else
        {
          return Fail("It was cancelled. Nothing was changed.");
        }
      }
      return Execute(command, services, setup);
    }
    catch (ServiceManagerException e) when (NeedsApproval(e, services))
    {
      return AskForApproval(command, services, allArguments);
    }
    catch (Exception e) when (IsExpected(e))
    {
      return Fail(e.Message);
    }
  }

  private Func<SetupContext, Task<IReadOnlyList<string>?>>? Question(ManagementCommand command) => command switch
  {
    ManagementCommand.Install => program.BeforeInstall,
    ManagementCommand.Uninstall => program.BeforeUninstall,
    _ => null,
  };

  /// <summary>Checked before the program asks anything, or Windows asks for approval.</summary>
  private string? WhyNotInstallable()
  {
    if (OwnProgram is not { } path)
    {
      return "Start the program through its own executable to install it, not through 'dotnet <file>.dll'.";
    }
    // The service would otherwise point to a place outside its folder, where other users may be able to put a program.
    return environment.ProgramFolder is { } folder && !InstalledFiles.IsInside(path, folder)
      ? $"{path} only leads to the program, for example as a link. Start the program itself to install it, in {folder}"
      : null;
  }

  private SetupContext FindSetup(IServiceManager services, IReadOnlyList<string> arguments)
  {
    var (working, shared) = DirectoriesOf(services).FindExisting();
    List<Target> installed = [.. FindTargets(services).Where(t => t.IsInstalled)];
    var isNeeded = program.BeforeInstall is not null || program.AfterInstall is not null || program.BeforeUninstall is not null || program.AfterUninstall is not null;
    List<string> names = [.. installed.Select(NameFor)];
    return new()
    {
      Arguments = arguments,
      Instance = instance,
      Service = service,
      InstalledBefore = names,
      InstalledNow = names,
      InstalledArguments = isNeeded
        ? installed.ToDictionary(NameFor, t => ProgramArguments(t, services.GetInstalled(t.Name)), StringComparer.OrdinalIgnoreCase)
        : new Dictionary<string, IReadOnlyList<string>>(),
      WorkingDirectory = working,
      SharedDirectory = shared,
      Output = environment.Output,
    };
  }

  /// <summary>What the program itself calls the service.</summary>
  private static string NameFor(Target target) => target.Service.Key ?? target.Service.Definition.Name;

  private IReadOnlyList<string> ProgramArguments(Target target, InstalledService installed) =>
    [.. installed.Arguments.Skip(ForService(target, []).Count)];

  /// <summary>Not when the rights are there already, as Windows also refuses access for other reasons.</summary>
  private static bool NeedsApproval(ServiceManagerException problem, IServiceManager services) =>
    problem.NeedsAdministrator && !services.HasAdministratorRights;

  private IReadOnlyList<string> CommandLine(ManagementCommand command, SetupContext setup) =>
  [
    ManagementCommandLine.FlagOf(command),
    .. service is null ? (string[])[] : [ManagementCommandLine.ServiceFlag, service],
    .. instance is null ? (string[])[] : [ManagementCommandLine.InstanceFlag, instance],
    .. setup.Purge ? (string[])[ManagementCommandLine.PurgeFlag] : [],
    .. setup.Arguments,
  ];

  private List<Target> FindTargets(IServiceManager services) =>
    [.. program.Services.Select(s =>
    {
      var definition = s.Definition.ForInstance(instance);
      return new Target(s, definition, services.GetState(definition.Name), service is null || s.Key == service);
    })];

  private int Execute(ManagementCommand command, IServiceManager services, SetupContext setup)
  {
    var all = FindTargets(services);
    List<Target> chosen = [.. all.Where(t => t.IsChosen)];
    return command switch
    {
      ManagementCommand.Install => Install(services, all, setup),
      ManagementCommand.Uninstall => Uninstall(services, chosen, setup, cleansUpAgain: program.BeforeUninstall is not null && program.AfterUninstall is not null),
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
  private int Install(IServiceManager services, IReadOnlyList<Target> all, SetupContext setup)
  {
    var arguments = setup.Arguments;
    var path = OwnProgram!;
    var files = new InstalledFiles(services.InstallRoot, ProgramName, services);
    if (FindUnknown(services, files) is { Count: > 0 } unknown)
    {
      return Fail(Explain(unknown));
    }
    var isInPlace = files.Contains(path);
    var isFirst = all.All(t => !t.IsInstalled);
    if (isFirst && !isInPlace && files.HasFiles && !files.IsOurs)
    {
      return NotOurFolder(files);
    }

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
      // The installed copy has no newer files to offer, unless it still has to prove itself after an update that
      // was cut off.
      if (isInPlace && !hasNewArguments && !files.HasOld)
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
    if (!isFirst && files.HasFiles && !files.IsOurs && !isInPlace && !changes.Any(c => c.Old is { } old && files.Contains(old.ProgramPath)))
    {
      return NotOurFolder(files);
    }

    var directories = DirectoriesOf(services);
    var isMissing = directories.FindBoth() is null;
    RequireAdministratorFor(services, changes.Count > 0 || isMissing || unchanged.Any(t => t.IsChosen && t.State != ServiceState.Running));
    var result = changes.Count == 0 ? ExitCodes.Done : Apply(services, files, changes, isFirst, path, isInPlace, arguments);
    if (result == ExitCodes.Done)
    {
      if (changes.Count == 0 && isMissing)
      {
        Say($"Created {Prepare(services).WorkingDirectory}, where it works.");
      }
      foreach (var target in unchanged.Where(t => t.IsChosen))
      {
        Say($"{target.Name} is already installed.");
        result = Math.Max(result, Start(services, [target]));
      }
    }
    return result == ExitCodes.Done && changes.Count > 0 && !TryCallback("finish its installation", program.AfterInstall, setup, services)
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
    using var interrupts = new Interrupts(environment);
    try
    {
      var (working, shared) = DirectoriesOf(services).FindExisting();
      foreach (var change in added)
      {
        if (change.Target.Account.GetAccount is { } getAccount)
        {
          change.Credentials = Call("choose an account", () => getAccount(new()
          {
            Arguments = arguments,
            Instance = instance,
            WorkingDirectory = working,
            SharedDirectory = shared,
            Output = environment.Output,
          }))
            ?? throw new ServiceManagerException("It was cancelled.");
        }
      }

      interrupts.AreIgnored = true;
      var installedPath = isInPlace ? path : files.Stage(path, environment.ProgramFolder);
      hasBegun = true;
      foreach (var change in updated.AsEnumerable().Reverse().Where(c => !c.Target.IsStopped))
      {
        services.Stop(change.Name);
      }
      if (!isInPlace)
      {
        files.Swap(hasOldVersion: !isFirst);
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
      // Only now, as Windows does not know the accounts of new services before.
      var works = Prepare(services).WorkingDirectory;
      if (staysWhenNotStarting)
      {
        isComplete = true;
        Say($"Its files belong in {works}, where it is started.");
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
    // Whatever it was, the old version has to come back.
    catch (Exception e) when (!isComplete)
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
        if (!services.Delete(change.Name))
        {
          throw new ServiceManagerException(IsRemovedLater(change.Name));
        }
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
    catch (Exception e)
    {
      Fail(updated.Count > 0 ? $"The old version could not be put back either: {e.Message}" : $"Not everything could be undone: {e.Message}");
      updated = [];
    }
    if (hasBegun)
    {
      TryUpdateDirectories(services);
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
      catch (Exception e)
      {
        Fail($"The old version of {change.Name} is back, but does not start: {e.Message}");
      }
    }
    foreach (var change in added.Reverse())
    {
      if (change.Credentials is { } credentials)
      {
        TryAfterUninstall(change.Target, arguments, [], credentials.Name, DirectoriesOf(services).FindExisting());
      }
    }
    return ExitCodes.Failed;
  }

  /// <summary>Creates the directories of this instance, and gives its services access.</summary>
  private InstalledDirectories Prepare(IServiceManager services)
  {
    var (own, all) = FindAccounts(services);
    return DirectoriesOf(services).Prepare(own, all);
  }

  /// <summary>
  /// Takes access away from services that are gone, and removes what they never used. Returns whether it worked,
  /// as nothing else depends on it.
  /// </summary>
  private bool TryUpdateDirectories(IServiceManager services)
  {
    try
    {
      var directories = DirectoriesOf(services);
      var (own, all) = FindAccounts(services);
      if (own.Count == 0)
      {
        directories.RemoveEmpty(isLast: all.Count == 0);
      }
      directories.SetAccess(own, all);
      return true;
    }
    catch (Exception e) when (IsExpected(e))
    {
      Fail($"Who can use the directories of its services could not be updated: {e.Message}");
      return false;
    }
  }

  /// <summary>The accounts of the installed services, of this instance and of all of them.</summary>
  private (HashSet<string> Own, HashSet<string> All) FindAccounts(IServiceManager services)
  {
    HashSet<string> own = new(FindTargets(services).Where(t => t.IsInstalled).Select(t => services.GetInstalled(t.Name).AccountName), StringComparer.OrdinalIgnoreCase);
    HashSet<string> all = new(own, StringComparer.OrdinalIgnoreCase);
    var known = program.Services.Select(s => s.Definition.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var (name, _) in services.Find(program.Name))
    {
      var parts = name.Split(InstanceSeparator, 2);
      var installed = services.GetInstalled(name);
      // Another program can have a name that looks like one of these services.
      var isOurs = known.Contains(parts[0])
        || (parts[0].StartsWith(program.ServicePrefix, StringComparison.OrdinalIgnoreCase) || parts[0].Equals(program.Name, StringComparison.OrdinalIgnoreCase))
          && new InstalledFiles(services.InstallRoot, parts.Length == 1 ? program.Name : program.Name + InstanceSeparator + parts[1], services).Contains(installed.ProgramPath);
      if (!isOurs)
      {
        continue;
      }
      all.Add(installed.AccountName);
      if (string.Equals(parts.ElementAtOrDefault(1), instance, StringComparison.OrdinalIgnoreCase))
      {
        own.Add(installed.AccountName);
      }
    }
    return (own, all);
  }

  private bool HasSomethingToPurge(IServiceManager services, SetupContext setup) =>
    setup.Purge && DirectoriesOf(services).HasSomethingToPurge(isLast: FindAccounts(services).All.Count == 0);

  private static void StopIfNeeded(IServiceManager services, string name)
  {
    if (services.GetState(name) != ServiceState.Stopped)
    {
      services.Stop(name);
    }
  }

  private bool TryAfterUninstall(Target target, IReadOnlyList<string> installedArguments, IReadOnlyList<string> arguments, string accountName, (string? Working, string? Shared) directories) =>
    target.Account.AfterUninstall is not { } callback || TryCall("clean up after its service", () => callback(new()
    {
      InstalledArguments = installedArguments,
      Arguments = arguments,
      Instance = instance,
      WorkingDirectory = directories.Working,
      SharedDirectory = directories.Shared,
      AccountName = accountName,
      Output = environment.Output,
    }));

  private bool TryCallback(string purpose, Func<SetupContext, Task>? callback, SetupContext setup, IServiceManager services) =>
    callback is null || TryCall(purpose, () =>
    {
      var (working, shared) = DirectoriesOf(services).FindExisting();
      return callback(setup with
      {
        InstalledNow = [.. FindTargets(services).Where(t => t.IsInstalled).Select(NameFor)],
        WorkingDirectory = working,
        SharedDirectory = shared,
      });
    });

  private bool TryCall(string purpose, Func<Task> callback)
  {
    try
    {
      return Call(purpose, async () =>
      {
        await callback();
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
  private static T Call<T>(string purpose, Func<Task<T>> callback)
  {
    try
    {
      // Everything here happens one after another, so there is nothing else to do while it waits.
      return callback().GetAwaiter().GetResult();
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
  /// <param name="setup">What the callbacks of the program are told.</param>
  /// <param name="cleansUpAgain">
  /// Whether the program cleans up although nothing is installed. It has said that something was left, for
  /// example because it could only be deleted after a restart.
  /// </param>
  private int Uninstall(IServiceManager services, IReadOnlyList<Target> chosen, SetupContext setup, bool cleansUpAgain)
  {
    var files = new InstalledFiles(services.InstallRoot, ProgramName, services);
    if (service is null && FindUnknown(services, files) is { Count: > 0 } unknown)
    {
      return Fail(Explain(unknown));
    }
    List<Target> targets = [.. chosen.Where(t => t.IsInstalled).Reverse()];
    // Something ended the last attempt after the service was gone, and so before the program could clean up.
    var hasLeftovers = targets.Count == 0 && files.HasLeftovers && !IsStillUsed(services, files);
    var purges = !IsStillUsedByOthers(services, files, targets) && HasSomethingToPurge(services, setup);
    if (setup.Purge && service is not null && IsStillUsedByOthers(services, files, targets))
    {
      return Fail($"The other services still use what {ManagementCommandLine.PurgeFlag} would delete. Leave out {ManagementCommandLine.ServiceFlag}, or uninstall them first.");
    }
    var finishes = hasLeftovers || (targets.Count == 0 && purges) || (cleansUpAgain && setup.InstalledBefore.Count == 0);
    if (targets.Count > 0 || finishes)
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

    using var interrupts = new Interrupts(environment) { AreIgnored = targets.Count > 0 || finishes };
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
      if (services.Delete(target.Name))
      {
        Say($"Removed {target.Name}.");
      }
      else
      {
        result = Fail($"{IsRemovedLater(target.Name)} Then use --uninstall{FlagsFor([target])}{(setup.Purge ? " " + ManagementCommandLine.PurgeFlag : "")} again, to remove its files.");
      }
      if (profile is not null)
      {
        Say($"Windows keeps the folder of its account, as the program may have stored something there: {profile}");
      }
      // Right away, as it would never be called if removing the next service failed.
      if (installed.Account == AccountKind.Custom && !TryAfterUninstall(target, ProgramArguments(target, installed), setup.Arguments, installed.AccountName, DirectoriesOf(services).FindExisting()))
      {
        result = ExitCodes.Failed;
      }
    }
    if (left is not null)
    {
      Say(left);
    }
    if ((targets.Count == 0 && !finishes) || IsStillUsed(services, files))
    {
      return targets.Count == 0 || TryUpdateDirectories(services) ? result : ExitCodes.Failed;
    }
    if (!TryCallback("clean up", program.AfterUninstall, setup, services))
    {
      result = ExitCodes.Failed;
    }
    // Last, as this can include the files of the running program, which can then load nothing new.
    if (files.Remove(inUse: environment.ProgramPath is { } path && files.Contains(path), withFolder: ranFromFolder || files.IsOurs))
    {
      Say("Some of its files are still in use. They are removed when the system is restarted.");
    }
    else if (hasLeftovers)
    {
      Say($"Removed what was left of it in {services.InstallRoot}.");
    }
    if (setup.Purge)
    {
      Purge(services);
    }
    else
    {
      SayWhatStays(services);
    }
    return TryUpdateDirectories(services) ? result : ExitCodes.Failed;
  }

  private void Purge(IServiceManager services)
  {
    var (deleted, left) = DirectoriesOf(services).Purge(isLast: FindAccounts(services).All.Count == 0);
    foreach (var directory in deleted)
    {
      Say($"Deleted {directory}.");
    }
    if (left.Count > 0)
    {
      Say($"What the instances share stays, as an uninstalled one still has files: {string.Join(", ", left)}.");
    }
  }

  private void SayWhatStays(IServiceManager services)
  {
    if (DirectoriesOf(services).RemoveEmpty(isLast: FindAccounts(services).All.Count == 0) is { Count: > 0 } kept)
    {
      Say($"Its files stay in {string.Join(" and ", kept)}. Use --uninstall {ManagementCommandLine.PurgeFlag}{_instanceFlag} to delete them.");
    }
  }

  /// <summary>Whether something stays installed that is not about to be removed.</summary>
  private bool IsStillUsedByOthers(IServiceManager services, InstalledFiles files, IReadOnlyList<Target> targets) =>
    FindTargets(services).Any(t => t.IsInstalled && targets.All(r => r.Name != t.Name)) || FindUnknown(services, files).Count > 0;

  private static string IsRemovedLater(string name) =>
    $"{name} is only removed once other programs, such as the Services window, let go of it. Close them, or restart Windows.";

  /// <summary>Whether any service of the program is installed, also one that this version does not know.</summary>
  private bool IsStillUsed(IServiceManager services, InstalledFiles files) =>
    FindTargets(services).Any(t => t.IsInstalled) || FindUnknown(services, files).Count > 0;

  private int Start(IServiceManager services, IReadOnlyList<Target> targets)
  {
    RequireAdministratorFor(services, targets.Any(t => t.State != ServiceState.Running));
    return ForEach(services, targets, target =>
    {
      if (target.State == ServiceState.Running)
      {
        Say($"{target.Name} is already running.");
        return;
      }
      services.Start(target.Name);
      Say($"{target.Name} is running.");
    });
  }

  private int Stop(IServiceManager services, IReadOnlyList<Target> targets)
  {
    RequireAdministratorFor(services, targets.Any(t => t.State != ServiceState.Stopped));
    return ForEach(services, targets.Reverse(), target =>
    {
      if (target.State == ServiceState.Stopped)
      {
        Say(services.EndedWithError(target.Name)
          ? $"{target.Name} is already stopped, but because of an error. The system may start it again within 5 minutes. Use --stop again once it runs."
          : $"{target.Name} is already stopped.");
        return;
      }
      services.Stop(target.Name);
      Say($"{target.Name} has stopped.");
    });
  }

  private int Restart(IServiceManager services, IReadOnlyList<Target> targets)
  {
    RequireAdministrator(services);
    HashSet<string> stopped = [.. targets.Where(t => t.IsStopped).Select(t => t.Name)];
    var stopping = ForEach(services, targets.Reverse().Where(t => !t.IsStopped), target =>
    {
      services.Stop(target.Name);
      stopped.Add(target.Name);
    });
    var starting = ForEach(services, targets.Where(t => stopped.Contains(t.Name)), target =>
    {
      services.Start(target.Name);
      Say($"{target.Name} is running again.");
    });
    return Math.Max(stopping, starting);
  }

  /// <summary>A problem with one service does not keep the others from getting their turn.</summary>
  private int ForEach(IServiceManager services, IEnumerable<Target> targets, Action<Target> action)
  {
    var result = ExitCodes.Done;
    foreach (var target in targets)
    {
      try
      {
        action(target);
      }
      catch (ServiceManagerException e) when (!NeedsApproval(e, services))
      {
        result = Fail(e.Message);
      }
    }
    return result;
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

  /// <summary>Before anything is said, as the approved copy says it again.</summary>
  private static void RequireAdministratorFor(IServiceManager services, bool isNeeded)
  {
    if (isNeeded)
    {
      RequireAdministrator(services);
    }
  }

  /// <summary>
  /// Keeps Ctrl+C from ending the program while files and services are being changed, which would leave a mix of
  /// the old and the new version.
  /// </summary>
  private sealed class Interrupts : IDisposable
  {
    private readonly PosixSignalRegistration _registration;

    public Interrupts(ProgramEnvironment environment) => _registration = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
    {
      if (AreIgnored)
      {
        context.Cancel = true;
        environment.Error.WriteLine("It cannot be interrupted now, and ends by itself in a moment.");
      }
    });

    public bool AreIgnored { get; set; }

    public void Dispose() => _registration.Dispose();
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
