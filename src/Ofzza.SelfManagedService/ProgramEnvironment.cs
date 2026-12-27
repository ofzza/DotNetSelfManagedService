using Microsoft.Extensions.Hosting.WindowsServices;

namespace Ofzza.SelfManagedService;

/// <summary>What the library needs from the outside, so that tests can replace it.</summary>
internal sealed record ProgramEnvironment
{
  /// <summary>The system's services, or <see langword="null"/> on a system that is not supported yet.</summary>
  public IServiceManager? Services { get; init; }

  /// <summary>The file the system has to start.</summary>
  public string? ProgramPath { get; init; }

  /// <summary>The folder that belongs to the program, or <see langword="null"/> when the program is a single file.</summary>
  public string? ProgramFolder { get; init; }

  /// <summary>Whether flags can start with a slash, as is usual on Windows.</summary>
  public bool AllowSlash { get; init; }

  /// <summary>Whether the system started the program as a service.</summary>
  public bool IsService { get; init; }

  /// <summary>
  /// Off in the copy that was approved, so that it can never ask again, neither for approval nor in the name of the
  /// program.
  /// </summary>
  public bool CanAskForApproval { get; init; } = true;

  /// <summary>What the program has set as its exit code.</summary>
  public Func<int> ExitCode { get; init; } = () => Environment.ExitCode;

  /// <summary>Makes a directory the current one.</summary>
  public Action<string> EnterDirectory { get; init; } = directory =>
  {
    if (OperatingSystem.IsWindows())
    {
      WindowsDirectories.Enter(directory);
    }
    else
    {
      Directory.SetCurrentDirectory(directory);
    }
  };

  /// <summary>How often running by hand looks whether the service has started.</summary>
  public TimeSpan WatchInterval { get; init; } = TimeSpan.FromSeconds(2);

  /// <summary>Where results go.</summary>
  public TextWriter Output { get; init; } = Console.Out;

  /// <summary>Where problems go.</summary>
  public TextWriter Error { get; init; } = Console.Error;

  public static ProgramEnvironment Current() => new()
  {
    Services = OperatingSystem.IsWindows() ? new WindowsServiceManager() : null,
    ProgramPath = Environment.ProcessPath,
    // The parts of a program that was built as a single file have no place of their own.
    ProgramFolder = typeof(ProgramEnvironment).Assembly.Location.Length == 0 ? null : AppContext.BaseDirectory,
    AllowSlash = OperatingSystem.IsWindows(),
    IsService = WindowsServiceHelpers.IsWindowsService(),
  };
}
