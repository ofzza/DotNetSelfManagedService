using System.Diagnostics;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>
/// Installs the example program as a real Windows service, and removes it again. Skipped unless the environment
/// variable <c>SELF_MANAGED_SERVICE_TESTS</c> is 1, so that running the tests never changes a developer's PC by
/// accident. Needs administrator rights.
/// </summary>
public sealed class RealServiceTests : IDisposable
{
  private const string NotEnabled = "Installs a real Windows service. Set SELF_MANAGED_SERVICE_TESTS=1 to run it, as administrator.";
  private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "Example.exe");

  // The space checks that the command line survives being stored by Windows.
  private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("self managed service ");

  public static bool Enabled => OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("SELF_MANAGED_SERVICE_TESTS") == "1";

  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AProgram_ManagesItselfAsAService()
  {
    var file = Path.Combine(_folder.FullName, "example.log");

    Run(0, "is not installed", "--status");
    Run(1, "is not installed", "--start");

    Run(0, "is running", "--install", "--file", file);
    Run(0, "installed: running", "--status");
    Run(1, "already installed", "--install");
    WaitForNewLine(file);

    Run(0, "has stopped", "--stop");
    Run(0, "installed: stopped", "--status");
    var linesWhenStopped = Lines(file);
    Run(0, "is running", "--start");
    WaitForNewLine(file, linesWhenStopped);
    Run(0, "is running again", "--restart");

    Run(0, "Removed", "--uninstall");
    Run(0, "is not installed", "--status");
  }

  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AnInstance_RunsNextToTheMainService()
  {
    var mainFile = Path.Combine(_folder.FullName, "main.log");
    var testFile = Path.Combine(_folder.FullName, "test.log");

    Run(0, "is running", "--install", "--file", mainFile);
    Run(0, "Example$test is running", "--install", "--instance", "Test", "--file", testFile);
    WaitForNewLine(mainFile);
    WaitForNewLine(testFile);

    Run(0, "has stopped", "/Stop", "-Instance=test");
    Run(0, "Example is installed: running", "--status");
    Run(0, "Example$test is installed: stopped", "--status");
    WaitForNewLine(mainFile, Lines(mainFile));

    Run(0, "is running", "--start", "--instance", "test");
    Run(0, "Still installed: SelfManagedServiceExample$test", "--uninstall");
    WaitForNewLine(testFile, Lines(testFile));
    Run(0, "Removed", "--uninstall", "--instance", "test");
    Run(0, "Example is not installed", "--status");
  }

  public void Dispose()
  {
    if (Enabled)
    {
      // Leaves nothing behind when the test fails halfway.
      Start("--uninstall", "--instance", "test");
      Start("--uninstall");
    }
    _folder.Delete(recursive: true);
  }

  private static void Run(int exitCode, string message, params string[] arguments)
  {
    var (actual, text) = Start(arguments);
    Assert.True(actual == exitCode && text.Contains(message, StringComparison.Ordinal), $"{string.Join(" ", arguments)} gave {actual}, not {exitCode} with '{message}': {text}");
  }

  private static (int ExitCode, string Text) Start(params string[] arguments)
  {
    using var process = Process.Start(new ProcessStartInfo(Program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
    var error = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return (process.ExitCode, output + error.Result);
  }

  private static void WaitForNewLine(string file, int after = 0)
  {
    var clock = Stopwatch.StartNew();
    while (Lines(file) <= after)
    {
      Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"The service wrote nothing new to {file}.");
      Thread.Sleep(200);
    }
  }

  private static int Lines(string file)
  {
    if (!File.Exists(file))
    {
      return 0;
    }
    using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
    return reader.ReadToEnd().Count(c => c == '\n');
  }
}
