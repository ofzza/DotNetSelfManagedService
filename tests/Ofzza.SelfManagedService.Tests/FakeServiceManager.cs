namespace Ofzza.SelfManagedService.Tests;

/// <summary>Stands in for Windows. Remembers one service, and what was done to it.</summary>
internal sealed class FakeServiceManager(ServiceState state = ServiceState.NotInstalled) : IServiceManager
{
  public ServiceState State { get; private set; } = state;
  public List<string> Calls { get; } = [];
  public ServiceManagerException? Refusal { get; init; }

  /// <summary>The action <see cref="Refusal"/> applies to, or everything when it is null.</summary>
  public string? RefusedAction { get; init; }

  /// <summary>Other services on the system.</summary>
  public List<(string Name, ServiceState State)> Others { get; } = [];

  public ServiceState GetState(string name) => State;

  public IReadOnlyList<(string Name, ServiceState State)> Find(string prefix) =>
    [.. Others.Where(s => s.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];

  public void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments) =>
    Do("create", ServiceState.Stopped, $"create {definition.Name} ({definition.DisplayName}) {programPath} [{string.Join("|", arguments)}]");

  public void Delete(string name) => Do("delete", ServiceState.NotInstalled);
  public void Start(string name) => Do("start", ServiceState.Running);
  public void Stop(string name) => Do("stop", ServiceState.Stopped);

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
