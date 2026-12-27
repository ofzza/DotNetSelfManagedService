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

  /// <summary>Directories for the files of the services.</summary>
  IProtectedDirectories Directories { get; }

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

  /// <summary>How an installed service is set up.</summary>
  InstalledService GetInstalled(string name);

  /// <summary>
  /// The folder where the system keeps the personal files of an account, or <see langword="null"/> when it has none.
  /// </summary>
  string? FindProfileFolder(string accountName);

  /// <summary>Registers a service that starts with the system, and again after a crash. Does not start it yet.</summary>
  /// <param name="definition">The service.</param>
  /// <param name="programPath">The file to start.</param>
  /// <param name="arguments">What to start it with.</param>
  /// <param name="credentials">The account, for a service with a custom one.</param>
  void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountCredentials? credentials);

  /// <summary>Changes what an installed service runs, and whether the system starts it again after a crash.</summary>
  /// <param name="definition">The service.</param>
  /// <param name="programPath">The file to start.</param>
  /// <param name="arguments">What to start it with.</param>
  /// <param name="account">The kind of account to change to, but not a custom one, or <see langword="null"/> to keep the account.</param>
  /// <param name="restartAfterCrash">Whether the system starts it again after a crash.</param>
  void Change(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountKind? account, bool restartAfterCrash);

  /// <summary>
  /// Removes a stopped service. Returns <see langword="false"/> when the system has accepted that, but only does it
  /// once other programs let go of the service.
  /// </summary>
  bool Delete(string name);

  /// <summary>Starts a service, and returns once it runs.</summary>
  void Start(string name);

  /// <summary>Whether a stopped service ended with an error, so that the system may start it again. Must work without administrator rights.</summary>
  bool EndedWithError(string name);

  /// <summary>Waits a few seconds, and returns whether a started service was running all the time.</summary>
  bool StaysRunning(string name);

  /// <summary>Stops a service, and returns once it has stopped.</summary>
  void Stop(string name);

  /// <summary>Deletes a file, or an empty folder, when the system is restarted.</summary>
  void DeleteAtRestart(string path);
}

internal sealed record InstalledService(string ProgramPath, IReadOnlyList<string> Arguments, AccountKind Account, string AccountName);

internal sealed class ServiceManagerException(string message, bool needsAdministrator = false) : Exception(message)
{
  public bool NeedsAdministrator { get; } = needsAdministrator;
}
