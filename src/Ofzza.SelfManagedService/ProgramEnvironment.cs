namespace Ofzza.SelfManagedService;

/// <summary>What the library needs from the outside, so that tests can replace it.</summary>
/// <param name="Services">The system's services, or <see langword="null"/> on a system that is not supported yet.</param>
/// <param name="ProgramPath">The file the system has to start.</param>
/// <param name="AllowSlash">Whether flags can start with a slash, as is usual on Windows.</param>
/// <param name="Output">Where results go.</param>
/// <param name="Error">Where problems go.</param>
internal sealed record ProgramEnvironment(IServiceManager? Services, string? ProgramPath, bool AllowSlash, TextWriter Output, TextWriter Error)
{
  public static ProgramEnvironment Current() =>
    new(OperatingSystem.IsWindows() ? new WindowsServiceManager() : null, Environment.ProcessPath, OperatingSystem.IsWindows(), Console.Out, Console.Error);
}
