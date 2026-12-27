namespace Ofzza.SelfManagedService.Tests;

/// <summary>Stands in for Windows, with as many services as needed. Can refuse one action on one of them.</summary>
internal sealed class FakeServices : IServiceManager
{
  private readonly Dictionary<string, (InstalledService Service, ServiceState State, bool Restarts)> _services = new(StringComparer.OrdinalIgnoreCase);

  public required string InstallRoot { get; init; }
  public IProtectedDirectories Directories { get; init; } = FakeDirectories.Somewhere();
  public bool HasAdministratorRights { get; set; } = true;
  public List<string> Calls { get; } = [];

  /// <summary>What Windows refuses, such as <c>start example.watcher</c>.</summary>
  public string? Refused { get; set; }

  /// <summary>Whether it works the next time, so that going back can succeed.</summary>
  public bool RefusesOnce { get; set; }

  /// <summary>The name of a service that stops again right after it was started with <c>--broken</c>.</summary>
  public string? Breaks { get; set; }

  /// <summary>The name of a service that another program holds on to, so that Windows only removes it later.</summary>
  public string? Held { get; set; }

  /// <summary>The name of a stopped service that has ended with an error.</summary>
  public string? Crashed { get; set; }

  /// <summary>What is thrown instead, when <see cref="Refused"/> is not something the library expects.</summary>
  public Exception? Problem { get; set; }

  /// <summary>Forgets a service, as if another program had finally let go of it.</summary>
  public void Vanish(string name) => _services.Remove(name);

  /// <summary>All services, with their state, account and arguments.</summary>
  public string[] Installed =>
    [.. _services.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key} {s.Value.State} {s.Value.Service.Account} [{string.Join(" ", s.Value.Service.Arguments)}]")];

  public bool AllRestartAfterCrash => _services.Values.All(s => s.Restarts);

  public void Add(string name, string programPath, params string[] arguments) =>
    _services[name] = (new(programPath, arguments, AccountKind.Limited, "Limited"), ServiceState.Running, true);

  public int RunAsAdministrator(string programPath, IReadOnlyList<string> arguments, TextWriter output, TextWriter error)
  {
    Calls.Add($"ask {string.Join(" ", arguments)}");
    return 7;
  }

  public ServiceState GetState(string name) => _services.TryGetValue(name, out var found) ? found.State : ServiceState.NotInstalled;

  public IReadOnlyList<(string Name, ServiceState State)> Find(string prefix) =>
    [.. _services.Where(s => s.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(s => (s.Key, s.Value.State))];

  public InstalledService GetInstalled(string name) => _services[name].Service;
  public string? FindProfileFolder(string accountName) => null;

  public void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountCredentials? credentials)
  {
    Do("create", definition.Name);
    _services.Add(definition.Name, (new(programPath, arguments, definition.Account.Kind, credentials?.Name ?? $"{definition.Account.Kind}"), ServiceState.Stopped, true));
  }

  public void Change(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountKind? account, bool restartAfterCrash)
  {
    Do("change", definition.Name);
    var (service, state, _) = _services[definition.Name];
    _services[definition.Name] = (service with { ProgramPath = programPath, Arguments = arguments, Account = account ?? service.Account }, state, restartAfterCrash);
  }

  public bool Delete(string name)
  {
    Do("delete", name);
    Assert.Equal(ServiceState.Stopped, GetState(name));
    return name != Held && _services.Remove(name);
  }

  public bool EndedWithError(string name) => name == Crashed;

  public void Start(string name)
  {
    Do("start", name);
    _services[name] = _services[name] with { State = ServiceState.Running };
  }

  public void Stop(string name)
  {
    Do("stop", name);
    _services[name] = _services[name] with { State = ServiceState.Stopped };
  }

  public bool StaysRunning(string name)
  {
    if (name != Breaks || !_services[name].Service.Arguments.Contains("--broken", StringComparer.Ordinal))
    {
      return true;
    }
    _services[name] = _services[name] with { State = ServiceState.Stopped };
    return false;
  }

  public void DeleteAtRestart(string path)
  {
  }

  private void Do(string action, string name)
  {
    if (Refused == $"{action} {name}")
    {
      Refused = RefusesOnce ? null : Refused;
      throw Problem ?? new ServiceManagerException($"Refused to {action} {name}.");
    }
    Calls.Add($"{action} {name}");
  }
}
