namespace Ofzza.SelfManagedService.Tests;

/// <summary>Stands in for Windows. Remembers one service, and what was done to it.</summary>
internal sealed class FakeServiceManager(ServiceState state = ServiceState.NotInstalled) : IServiceManager
{
  public ServiceState State { get; set; } = state;
  public List<string> Calls { get; } = [];
  public ServiceManagerException? Refusal { get; init; }

  /// <summary>The action <see cref="Refusal"/> applies to, or everything when it is null.</summary>
  public string? RefusedAction { get; init; }

  /// <summary>Other services on the system.</summary>
  public List<(string Name, ServiceState State)> Others { get; } = [];

  public string InstallRoot { get; init; } = Path.Combine(Path.GetTempPath(), "self-managed-service-not-used");
  public IProtectedDirectories Directories { get; init; } = FakeDirectories.Somewhere();
  public bool HasAdministratorRights { get; init; } = true;

  public InstalledService Installed { get; set; } = new("/elsewhere/example.exe", [], AccountKind.FullRights, "FullRights");

  /// <summary>Decides from the arguments whether a started service keeps running.</summary>
  public Func<IReadOnlyList<string>, bool> Works { get; init; } = _ => true;

  public bool RestartsAfterCrash { get; private set; }
  public List<string> DeletedAtRestart { get; } = [];

  public int RunAsAdministrator(string programPath, IReadOnlyList<string> arguments, TextWriter output, TextWriter error)
  {
    Do("ask", State, $"ask {string.Join("|", arguments)}");
    output.WriteLine("said by the approved copy");
    return 7;
  }

  public ServiceState GetState(string name) => State;

  public IReadOnlyList<(string Name, ServiceState State)> Find(string prefix) =>
    [.. Others.Where(s => s.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];

  public string? FindProfileFolder(string accountName) => $"/profiles/{accountName}";

  public InstalledService GetInstalled(string name) => Installed;

  public void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountCredentials? credentials)
  {
    Do("create", ServiceState.Stopped, $"create {definition.Name} ({definition.DisplayName}) [{string.Join("|", arguments)}]{(credentials is null ? "" : $" {credentials.Name}")}");
    Installed = new(programPath, arguments, definition.Account.Kind, credentials?.Name ?? $"{definition.Account.Kind}");
    RestartsAfterCrash = true;
  }

  public void Change(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountKind? account, bool restartAfterCrash)
  {
    Do("change", State);
    Installed = Installed with { ProgramPath = programPath, Arguments = arguments };
    if (account is { } kind)
    {
      Installed = Installed with { Account = kind, AccountName = $"{kind}" };
    }
    RestartsAfterCrash = restartAfterCrash;
  }

  public bool Delete(string name)
  {
    Do("delete", ServiceState.NotInstalled);
    return true;
  }

  public bool EndedWithError(string name) => false;
  public void Start(string name) => Do("start", ServiceState.Running);
  public bool StaysRunning(string name) => Works(Installed.Arguments);
  public void Stop(string name) => Do("stop", ServiceState.Stopped);
  public void DeleteAtRestart(string path) => DeletedAtRestart.Add(path);

  private void Do(string action, ServiceState result, string? record = null)
  {
    if (Refusal is not null && (RefusedAction ?? action) == action)
    {
      throw Refusal;
    }
    Calls.Add(record ?? action);
    State = result;
  }
}
