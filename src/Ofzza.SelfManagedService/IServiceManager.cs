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
  /// <summary>Where programs are installed. Only administrators can change it.</summary>
  string InstallRoot { get; }

  /// <summary>Whether this program may change services.</summary>
  bool HasAdministratorRights { get; }

  /// <summary>
  /// Asks for approval, runs the program again with administrator rights, passes on what it says, and returns
  /// its exit code.
  /// </summary>
  int RunAsAdministrator(string programPath, IReadOnlyList<string> arguments, TextWriter output, TextWriter error);

  /// <summary>Must work without administrator rights.</summary>
  ServiceState GetState(string name);

  /// <summary>Finds the installed services whose name starts with <paramref name="prefix"/>. Must work without administrator rights.</summary>
  IReadOnlyList<(string Name, ServiceState State)> Find(string prefix);

  /// <summary>What an installed service runs.</summary>
  (string ProgramPath, IReadOnlyList<string> Arguments) GetProgram(string name);

  /// <summary>Registers a service that starts with the system, and again after a crash. Does not start it yet.</summary>
  void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments);

  /// <summary>Changes what an installed service runs, and whether the system starts it again after a crash.</summary>
  void Change(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, bool restartAfterCrash);

  /// <summary>Removes a stopped service.</summary>
  void Delete(string name);

  /// <summary>Starts a service, and returns once it runs.</summary>
  void Start(string name);

  /// <summary>Waits a few seconds, and returns whether a started service was running all the time.</summary>
  bool StaysRunning(string name);

  /// <summary>Stops a service, and returns once it has stopped.</summary>
  void Stop(string name);

  /// <summary>Deletes a file, or an empty folder, when the system is restarted.</summary>
  void DeleteAtRestart(string path);
}

internal sealed class ServiceManagerException(string message, bool needsAdministrator = false) : Exception(message)
{
  public bool NeedsAdministrator { get; } = needsAdministrator;
}
