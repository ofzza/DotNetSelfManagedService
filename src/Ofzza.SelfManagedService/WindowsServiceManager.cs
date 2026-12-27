using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Ofzza.SelfManagedService;

/// <summary>Manages services by calling Windows directly.</summary>
/// <remarks>
/// <c>sc.exe</c> would need less code, but it reports errors as text in the system's language, and would show
/// the password of a service's own account on its command line.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class WindowsServiceManager : IServiceManager
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
  /// <summary>Clearly longer than the 30 seconds after which .NET itself gives up on slow work.</summary>
  private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(90);
  private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

  /// <summary>The time a new version has to keep running to be accepted. Shorter than the wait after a crash.</summary>
  private static readonly TimeSpan ProofTime = TimeSpan.FromSeconds(5);

  public string InstallRoot => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

  public IProtectedDirectories Directories { get; } = new WindowsDirectories();

  public bool HasAdministratorRights => Environment.IsPrivilegedProcess;

  public int RunAsAdministrator(string programPath, IReadOnlyList<string> arguments, TextWriter output, TextWriter error) =>
    ApprovedCopy.RunAsync(arguments, all => StartAsAdministratorAsync(programPath, all), output, error).GetAwaiter().GetResult();

  public ServiceState GetState(string name)
  {
    using var service = TryOpen(name, ServiceAccess.QueryStatus);
    return service is null ? ServiceState.NotInstalled : ToState(Query(service).CurrentState);
  }

  public IReadOnlyList<(string Name, ServiceState State)> Find(string prefix)
  {
    using var manager = OpenManager(ManagerAccess.Connect | ManagerAccess.Enumerate);
    var found = new List<(string Name, ServiceState State)>();
    var buffer = Marshal.AllocHGlobal(EnumerationBufferSize);
    try
    {
      uint resume = 0;
      bool done;
      do
      {
        done = EnumServicesStatusExW(manager, 0, AllServices, AllStates, buffer, EnumerationBufferSize, out _, out var count, ref resume, null);
        if (!done && Marshal.GetLastPInvokeError() != MoreData)
        {
          throw Failure("Windows did not list its services");
        }
        for (var i = 0; i < count; i++)
        {
          var service = Marshal.PtrToStructure<ListedService>(buffer + (i * Marshal.SizeOf<ListedService>()));
          var name = Marshal.PtrToStringUni(service.Name)!;
          // Windows ignores capitals in the names of services.
          if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
          {
            found.Add((name, ToState(service.Status.CurrentState)));
          }
        }
      }
      while (!done);
      return found;
    }
    finally
    {
      Marshal.FreeHGlobal(buffer);
    }
  }

  public string? FindProfileFolder(string accountName) => WindowsAccounts.FindProfileFolder(accountName);

  public void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountCredentials? credentials)
  {
    var account = credentials is null ? WindowsAccounts.NameOf(definition.Account.Kind, definition.Name) : WindowsAccounts.Complete(credentials.Name);
    if (credentials is not null)
    {
      WindowsAccounts.AllowToRunServices(account);
    }
    using var manager = OpenManager(ManagerAccess.Connect | ManagerAccess.CreateService);
    using var service = CreateServiceW(
      manager,
      definition.Name,
      definition.DisplayName ?? definition.Name,
      ServiceAccess.ChangeConfig | ServiceAccess.Start,
      OwnProcess,
      StartAutomatically,
      NormalErrorControl,
      WindowsCommandLine.Join(programPath, arguments),
      null,
      0,
      null,
      account,
      string.IsNullOrEmpty(credentials?.Password) ? null : credentials.Password);
    if (service.IsInvalid)
    {
      throw Failure($"Windows could not create {definition.Name}");
    }
    Configure(service, definition, restartAfterCrash: true);
  }

  public InstalledService GetInstalled(string name)
  {
    using var service = Open(name, ServiceAccess.QueryConfig);
    _ = QueryServiceConfigW(service, 0, 0, out var size);
    var buffer = Marshal.AllocHGlobal((int)size);
    try
    {
      if (!QueryServiceConfigW(service, buffer, size, out _))
      {
        throw Failure($"Windows did not say what {name} runs");
      }
      var config = Marshal.PtrToStructure<ServiceConfig>(buffer);
      var parts = WindowsCommandLine.Split(Marshal.PtrToStringUni(config.CommandLine)!);
      var account = Marshal.PtrToStringUni(config.Account) ?? "";
      return new(parts[0], parts[1..], WindowsAccounts.KindOf(account), account);
    }
    finally
    {
      Marshal.FreeHGlobal(buffer);
    }
  }

  public void Change(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments, AccountKind? account, bool restartAfterCrash)
  {
    var accountName = account is { } kind ? WindowsAccounts.NameOf(kind, definition.Name) : null;
    // Windows wants the right to start a service from whoever tells it to do so after a crash.
    using var service = Open(definition.Name, ServiceAccess.ChangeConfig | ServiceAccess.Start);
    // No password at all, as Windows refuses even an empty one for the accounts that it manages itself.
    if (!ChangeServiceConfigW(service, NoChange, NoChange, NoChange, WindowsCommandLine.Join(programPath, arguments), null, 0, null, accountName, null, definition.DisplayName ?? definition.Name))
    {
      throw Failure($"Windows could not change {definition.Name}");
    }
    Configure(service, definition, restartAfterCrash);
  }

  /// <summary>What Windows only accepts for a service that exists already.</summary>
  private static void Configure(ServiceHandle service, ServiceDefinition definition, bool restartAfterCrash)
  {
    var description = new ServiceDescription { Text = definition.Description ?? "" };
    if (!ChangeServiceConfig2W(service, DescriptionLevel, ref description))
    {
      throw Failure($"Windows did not accept the description of {definition.Name}");
    }

    // The last one is repeated for every further crash, until there was none for a day.
    CrashAction[] actions = restartAfterCrash
      ? [new(RestartService, 5_000), new(RestartService, 30_000), new(RestartService, 300_000)]
      : [new(DoNothing, 0)];
    var pinned = GCHandle.Alloc(actions, GCHandleType.Pinned);
    try
    {
      var crashes = new CrashActions { ResetSeconds = 24 * 60 * 60, Count = (uint)actions.Length, Actions = pinned.AddrOfPinnedObject() };
      // Also when the program ends by itself with an exit code, as failed work does.
      var alsoWithExitCode = 1;
      if (!ChangeServiceConfig2W(service, CrashActionsLevel, ref crashes) || !ChangeServiceConfig2W(service, CrashActionsFlagLevel, ref alsoWithExitCode))
      {
        throw Failure($"Windows did not accept what to do when {definition.Name} crashes");
      }
    }
    finally
    {
      pinned.Free();
    }
  }

  public bool Delete(string name)
  {
    using (var service = Open(name, ServiceAccess.Delete))
    {
      if (!DeleteService(service))
      {
        if (Marshal.GetLastPInvokeError() == AlreadyDeleted)
        {
          throw new ServiceManagerException($"{name} is already being removed. Close other programs that use it, such as the Services window, or restart Windows.");
        }
        throw Failure($"Windows could not remove {name}");
      }
    }
    // Windows only removes it once every program has let go of it.
    return WaitUntil(() => GetState(name) == ServiceState.NotInstalled);
  }

  public void Start(string name)
  {
    using var service = Open(name, ServiceAccess.Start | ServiceAccess.QueryStatus);
    if (!StartServiceW(service, 0, 0) && Marshal.GetLastPInvokeError() != AlreadyRunning)
    {
      throw Failure($"{name} could not be started");
    }
    var status = Query(service);
    WaitUntil(() => (status = Query(service)).CurrentState is not StartPending);
    if (status.CurrentState != StateRunning)
    {
      throw new ServiceManagerException(status.CurrentState == StartPending
        ? $"{name} is still starting after {Timeout.TotalSeconds:0} seconds."
        : $"{name} stopped again right after it was started (code {status.ExitCode}). Look into the Application log of Windows' Event Viewer, or run it by hand to see why.");
    }
  }

  public void Stop(string name)
  {
    using var service = Open(name, ServiceAccess.Stop | ServiceAccess.QueryStatus);
    if (!ControlService(service, ControlStop, out _) && Marshal.GetLastPInvokeError() is not (NotActive or CannotAcceptControl))
    {
      throw Failure($"{name} could not be stopped");
    }
    if (!WaitUntil(() => Query(service).CurrentState == StateStopped, StopTimeout))
    {
      throw new ServiceManagerException($"{name} has not stopped after {StopTimeout.TotalSeconds:0} seconds.");
    }
  }

  public bool EndedWithError(string name)
  {
    using var service = TryOpen(name, ServiceAccess.QueryStatus);
    return service is not null && Query(service) is { CurrentState: StateStopped, ExitCode: not (0 or NeverStarted) };
  }

  public bool StaysRunning(string name) => !WaitUntil(() => GetState(name) != ServiceState.Running, ProofTime);

  public void DeleteAtRestart(string path)
  {
    if (!MoveFileExW(path, null, DelayUntilRestart))
    {
      throw Failure($"Windows did not agree to delete {path} at the next restart");
    }
  }

  private static async Task<int> StartAsAdministratorAsync(string programPath, IReadOnlyList<string> arguments)
  {
    try
    {
      using var process = Process.Start(new ProcessStartInfo(programPath, arguments)
      {
        UseShellExecute = true, // the only way to get Windows' prompt
        Verb = "runas",
        WindowStyle = ProcessWindowStyle.Hidden,
      }) ?? throw new ServiceManagerException("Windows did not start the program.");
      await process.WaitForExitAsync();
      return process.ExitCode;
    }
    catch (Win32Exception e)
    {
      throw new ServiceManagerException(e.NativeErrorCode == Declined
        ? "They were not approved."
        : $"Windows could not ask for approval: {e.Message} Open a terminal as administrator and try again.");
    }
  }

  private static bool WaitUntil(Func<bool> condition, TimeSpan? timeout = null)
  {
    var clock = Stopwatch.StartNew();
    while (!condition())
    {
      if (clock.Elapsed > (timeout ?? Timeout))
      {
        return false;
      }
      Thread.Sleep(PollInterval);
    }
    return true;
  }

  private static ServiceState ToState(uint state) => state switch
  {
    StateStopped => ServiceState.Stopped,
    StartPending => ServiceState.Starting,
    StopPending => ServiceState.Stopping,
    StateRunning => ServiceState.Running,
    _ => ServiceState.Paused,
  };

  private static ServiceStatus Query(ServiceHandle service) =>
    QueryServiceStatus(service, out var status) ? status : throw Failure("Windows did not report the service's state");

  private static ServiceHandle OpenManager(ManagerAccess access)
  {
    var manager = OpenSCManagerW(null, null, access);
    return manager.IsInvalid ? throw Failure("Windows did not give access to its services") : manager;
  }

  private static ServiceHandle Open(string name, ServiceAccess access) =>
    TryOpen(name, access) ?? throw new ServiceManagerException($"{name} is not installed.");

  private static ServiceHandle? TryOpen(string name, ServiceAccess access)
  {
    using var manager = OpenManager(ManagerAccess.Connect);
    var service = OpenServiceW(manager, name, access);
    if (!service.IsInvalid)
    {
      return service;
    }
    return Marshal.GetLastPInvokeError() == DoesNotExist ? null : throw Failure($"Windows did not give access to {name}");
  }

  private static ServiceManagerException Failure(string what)
  {
    var code = Marshal.GetLastPInvokeError();
    return new($"{what}: {new Win32Exception(code).Message} (code {code})", needsAdministrator: code == AccessDenied);
  }

  private const int EnumerationBufferSize = 256 * 1024; // the most Windows accepts
  private const uint AllServices = 0x30;
  private const uint AllStates = 3;
  private const uint OwnProcess = 0x10;
  private const uint StartAutomatically = 2;
  private const uint NormalErrorControl = 1;
  private const uint NoChange = 0xFFFFFFFF;
  private const uint DescriptionLevel = 1;
  private const uint CrashActionsLevel = 2;
  private const uint CrashActionsFlagLevel = 4;
  private const uint DoNothing = 0;
  private const uint RestartService = 1;
  private const uint DelayUntilRestart = 4;
  private const uint ControlStop = 1;

  private const uint StateStopped = 1;
  private const uint StartPending = 2;
  private const uint StopPending = 3;
  private const uint StateRunning = 4;

  private const int AccessDenied = 5;
  private const int MoreData = 234;
  private const int AlreadyRunning = 1056;
  private const int DoesNotExist = 1060;
  private const int CannotAcceptControl = 1061;
  private const int NotActive = 1062;
  private const int AlreadyDeleted = 1072;
  private const uint NeverStarted = 1077;
  private const int Declined = 1223;

  [Flags]
  private enum ManagerAccess : uint
  {
    Connect = 0x1,
    CreateService = 0x2,
    Enumerate = 0x4,
  }

  [Flags]
  private enum ServiceAccess : uint
  {
    QueryConfig = 0x1,
    ChangeConfig = 0x2,
    QueryStatus = 0x4,
    Start = 0x10,
    Stop = 0x20,
    Delete = 0x10000,
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct ServiceStatus
  {
    public uint Type, CurrentState, ControlsAccepted, ExitCode, ServiceExitCode, CheckPoint, WaitHint;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct ListedService
  {
    public nint Name, DisplayName;
    public ServiceStatus Status;
    public uint ProcessId, Flags;
  }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  private struct ServiceDescription
  {
    public string Text;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct ServiceConfig
  {
    public uint Type, Start, ErrorControl;
    public nint CommandLine, Group;
    public uint Tag;
    public nint Dependencies, Account, DisplayName;
  }

  [StructLayout(LayoutKind.Sequential)]
  private record struct CrashAction(uint Type, uint DelayMilliseconds);

  [StructLayout(LayoutKind.Sequential)]
  private struct CrashActions
  {
    public uint ResetSeconds;
    public nint RestartMessage, Command;
    public uint Count;
    public nint Actions;
  }

  private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
  {
    protected override bool ReleaseHandle() => CloseServiceHandle(handle);
  }

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern ServiceHandle OpenSCManagerW(string? machine, string? database, ManagerAccess access);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern ServiceHandle OpenServiceW(ServiceHandle manager, string name, ServiceAccess access);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool EnumServicesStatusExW(ServiceHandle manager, uint level, uint type, uint state, nint buffer, uint size, out uint needed, out uint count, ref uint resume, string? group);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern ServiceHandle CreateServiceW(ServiceHandle manager, string name, string displayName, ServiceAccess access, uint type, uint start, uint errorControl, string commandLine, string? group, nint tag, string? dependencies, string? account, string? password);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool ChangeServiceConfig2W(ServiceHandle service, uint level, ref ServiceDescription description);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool ChangeServiceConfig2W(ServiceHandle service, uint level, ref CrashActions actions);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool ChangeServiceConfig2W(ServiceHandle service, uint level, ref int flag);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool ChangeServiceConfigW(ServiceHandle service, uint type, uint start, uint errorControl, string commandLine, string? group, nint tag, string? dependencies, string? account, string? password, string displayName);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool QueryServiceConfigW(ServiceHandle service, nint buffer, uint size, out uint needed);

  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool MoveFileExW(string from, string? to, uint flags);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool StartServiceW(ServiceHandle service, uint count, nint arguments);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool ControlService(ServiceHandle service, uint control, out ServiceStatus status);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool DeleteService(ServiceHandle service);

  [DllImport("advapi32.dll", ExactSpelling = true)]
  private static extern bool CloseServiceHandle(nint handle);
}
