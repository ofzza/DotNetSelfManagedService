using System.Diagnostics;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>
/// Installs the example program as a real Windows service, and removes it again. Skipped unless the environment
/// variable <c>SELF_MANAGED_SERVICE_TESTS</c> is 1, so that running the tests never changes a developer's PC by
/// accident. Needs administrator rights.
/// </summary>
[Collection(Collection)]
public sealed class RealServiceTests : IDisposable
{
  /// <summary>Keeps all tests that install real services from running at the same time.</summary>
  internal const string Collection = "Real services";

  internal const string NotEnabled = "Installs a real Windows service. Set SELF_MANAGED_SERVICE_TESTS=1 to run it, as administrator.";
  private const string Name = "SelfManagedServiceExample";
  private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "Example.exe");

  // The space checks that the command line survives being stored by Windows.
  // It is not in the temporary folder of the user, as the limited account of the service cannot write there.
  private readonly DirectoryInfo _folder = Directory.CreateDirectory(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), $"self managed service {Guid.NewGuid():N}"));

  public static bool Enabled => OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("SELF_MANAGED_SERVICE_TESTS") == "1";

  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AProgram_ManagesItselfAsAService()
  {
    var file = Path.Combine(_folder.FullName, "example.log");

    Run(0, "is not installed", "--status");
    Run(1, "is not installed", "--start");

    Run(0, "is running", "--install", "--file", file);
    Run(0, "installed: running", "--status");
    Run(1, "already runs as a service");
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

  // Without --file, the example writes to a file without a path.
  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AFileWithoutAPath_EndsUpInTheWorkingDirectory_AndOutlivesTheService()
  {
    var working = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Name, "main");
    var file = Path.Combine(working, "example.log");

    Run(0, working, "--install");
    WaitForNewLine(file);
    var lines = Lines(file);
    Run(0, "Updated", "--install");
    WaitForNewLine(file, lines);

    Run(0, $"Its files stay in {working}.", "--uninstall");
    Assert.True(File.Exists(file));
    Run(0, $"Deleted {working}.", "--uninstall", "--purge");
    Assert.False(Directory.Exists(Path.GetDirectoryName(working)));
  }

  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AnUpdate_KeepsTheArguments_AndABrokenOneIsUndone()
  {
    var file = Path.Combine(_folder.FullName, "example.log");
    var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
    Run(0, installed, "--install", "--file", file);
    var leftover = Path.Combine(installed, "only in the old version.txt");
    File.WriteAllText(leftover, "");

    Run(1, "The old version of SelfManagedServiceExample is back, and running", "--install", "--file", file, "--fail-after", "1");
    Assert.True(File.Exists(leftover), "The old files were not put back.");
    WaitForNewLine(file, Lines(file));

    Run(0, "Updated", "--install");
    Assert.False(File.Exists(leftover), "The old files were not replaced.");
    WaitForNewLine(file, Lines(file));

    Run(0, "Removed", "--uninstall");
    Assert.False(Directory.Exists(installed), "The installed files are still there.");
  }

  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AServiceThatFails_IsStartedAgain()
  {
    var file = Path.Combine(_folder.FullName, "example.log");

    Run(0, "is running", "--install", "--file", file, "--fail-after", "2");
    var clock = Stopwatch.StartNew();
    while (!Start("--status").Text.Contains("installed: stopped", StringComparison.Ordinal))
    {
      Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "The service did not fail.");
      Thread.Sleep(200);
    }
    WaitForNewLine(file, Lines(file));
  }

  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void AProgramRunByHand_EndsWhenItsServiceStarts()
  {
    var file = Path.Combine(_folder.FullName, "by hand.log");
    Run(0, "is running", "--install", "--file", Path.Combine(_folder.FullName, "example.log"));
    Run(0, "has stopped", "--stop");

    using var byHand = Process.Start(new ProcessStartInfo(Program, ["--file", file]))!;
    WaitForNewLine(file);
    Run(0, "is running", "--start");

    var ended = byHand.WaitForExit(TimeSpan.FromSeconds(20));
    if (!ended)
    {
      byHand.Kill();
    }
    Assert.True(ended, "The program run by hand did not end.");
    Assert.Equal(0, byHand.ExitCode);
  }

  // Leaves a few files in Program Files that Windows deletes at the next restart.
  [Fact(Skip = NotEnabled, SkipUnless = nameof(Enabled))]
  public void TheInstalledCopy_CanRemoveItself_AndBeInstalledAgain()
  {
    var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name, "Example.exe");
    Run(0, "is running", "--install", "--file", Path.Combine(_folder.FullName, "example.log"));

    var (exitCode, text) = StartProgram(installed, ["--uninstall"], []);
    Assert.True(exitCode == 0 && text.Contains("when the system is restarted", StringComparison.Ordinal), $"--uninstall gave {exitCode}: {text}");
    Run(0, "is not installed", "--status");
    Assert.False(File.Exists(installed));

    Run(0, "is running", "--install");
  }

  public void Dispose()
  {
    if (Enabled)
    {
      // Leaves nothing behind when the test fails halfway.
      Start("--uninstall", "--purge", "--instance", "test");
      Start("--uninstall", "--purge");
    }
    _folder.Delete(recursive: true);
  }

  private static void Run(int exitCode, string message, params string[] arguments)
  {
    var (actual, text) = Start(arguments);
    Assert.True(actual == exitCode && text.Contains(message, StringComparison.Ordinal), $"{string.Join(" ", arguments)} gave {actual}, not {exitCode} with '{message}': {text}");
  }

  private static (int ExitCode, string Text) Start(params string[] arguments) => StartProgram(Program, arguments, []);

  internal static (int ExitCode, string Text) StartProgram(string program, string[] arguments, Dictionary<string, string> variables)
  {
    var start = new ProcessStartInfo(program, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var (name, value) in variables)
    {
      start.Environment[name] = value;
    }
    using var process = Process.Start(start)!;
    // Otherwise a program that asks something would wait forever, as nobody sees its question.
    process.StandardInput.Close();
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
