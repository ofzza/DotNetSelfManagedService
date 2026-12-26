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
  private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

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

  public void Create(ServiceDefinition definition, string programPath, IReadOnlyList<string> arguments)
  {
    using var manager = OpenManager(ManagerAccess.Connect | ManagerAccess.CreateService);
    using var service = CreateServiceW(
      manager,
      definition.Name,
      definition.DisplayName ?? definition.Name,
      ServiceAccess.ChangeConfig,
      OwnProcess,
      StartAutomatically,
      NormalErrorControl,
      WindowsCommandLine.Join(programPath, arguments),
      null,
      0,
      null,
      null, // no account: the service runs as LocalSystem
      null);
    if (service.IsInvalid)
    {
      throw Failure($"Windows could not create {definition.Name}");
    }
    if (definition.Description is { } text)
    {
      var description = new ServiceDescription { Text = text };
      if (!ChangeServiceConfig2W(service, DescriptionLevel, ref description))
      {
        throw Failure($"{definition.Name} was installed, but Windows did not accept its description");
      }
    }
  }

  public void Delete(string name)
  {
    using (var service = Open(name, ServiceAccess.Delete))
    {
      if (!DeleteService(service))
      {
        throw Failure($"Windows could not remove {name}");
      }
    }
    // Windows only removes it once every program has let go of it.
    if (!WaitUntil(() => GetState(name) == ServiceState.NotInstalled))
    {
      throw new ServiceManagerException($"{name} will be removed once other programs, such as the Services window, let go of it. Close them, or restart Windows.");
    }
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
        : $"{name} stopped again right after it was started (code {status.ExitCode}). Run it by hand to see why.");
    }
  }

  public void Stop(string name)
  {
    using var service = Open(name, ServiceAccess.Stop | ServiceAccess.QueryStatus);
    if (!ControlService(service, ControlStop, out _) && Marshal.GetLastPInvokeError() is not (NotActive or CannotAcceptControl))
    {
      throw Failure($"{name} could not be stopped");
    }
    if (!WaitUntil(() => Query(service).CurrentState == StateStopped))
    {
      throw new ServiceManagerException($"{name} has not stopped after {Timeout.TotalSeconds:0} seconds.");
    }
  }

  private static bool WaitUntil(Func<bool> condition)
  {
    var clock = Stopwatch.StartNew();
    while (!condition())
    {
      if (clock.Elapsed > Timeout)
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
  private const uint DescriptionLevel = 1;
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
