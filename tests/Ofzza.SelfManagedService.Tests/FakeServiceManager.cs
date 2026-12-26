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
  public bool HasAdministratorRights { get; init; } = true;

  /// <summary>The program and arguments of the service.</summary>
  public (string ProgramPath, IReadOnlyList<string> Arguments) Program { get; set; } = ("/elsewhere/example.exe", []);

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

  public (string ProgramPath, IReadOnlyList<string> Arguments) GetProgram(string name) => Program;

  public void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments)
  {
    Do("create", ServiceState.Stopped, $"create {definition.Name} ({definition.DisplayName}) [{string.Join("|", arguments)}]");
    (Program, RestartsAfterCrash) = ((programPath, arguments), true);
  }

  public void Change(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, bool restartAfterCrash)
  {
    Do("change", State);
    (Program, RestartsAfterCrash) = ((programPath, arguments), restartAfterCrash);
  }

  public void Delete(string name) => Do("delete", ServiceState.NotInstalled);
  public void Start(string name) => Do("start", ServiceState.Running);
  public bool StaysRunning(string name) => Works(Program.Arguments);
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
