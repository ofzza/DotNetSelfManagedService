namespace Ofzza.SelfManagedService;

internal enum ServiceState
{
  NotInstalled,
  Stopped,
  Starting,
  Running,
  Stopping,
  Paused,
}

/// <summary>
/// The services of one operating system. Everything specific to a system stays behind this interface, so that
/// another one can be added without changing the rest.
/// </summary>
/// <remarks>Its methods throw <see cref="ServiceManagerException"/> when the system refuses.</remarks>
internal interface IServiceManager
{
  /// <summary>Must work without administrator rights.</summary>
  ServiceState GetState(string name);

  /// <summary>Finds the installed services whose name starts with <paramref name="prefix"/>. Must work without administrator rights.</summary>
  IReadOnlyList<(string Name, ServiceState State)> Find(string prefix);

  /// <summary>Registers a service that starts with the system. Does not start it yet.</summary>
  void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments);

  /// <summary>Removes a stopped service.</summary>
  void Delete(string name);

  /// <summary>Starts a service, and returns once it runs.</summary>
  void Start(string name);

  /// <summary>Stops a service, and returns once it has stopped.</summary>
  void Stop(string name);
}

internal sealed class ServiceManagerException(string message, bool needsAdministrator = false) : Exception(message)
{
  public bool NeedsAdministrator { get; } = needsAdministrator;
}
