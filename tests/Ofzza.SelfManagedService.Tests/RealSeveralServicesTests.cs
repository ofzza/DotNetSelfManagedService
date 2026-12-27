using System.Diagnostics;
using System.Runtime.Versioning;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>
/// Installs the two services of the second example. Skipped like <see cref="RealServiceTests"/>, and never runs
/// at the same time.
/// </summary>
[Collection(RealServiceTests.Collection)]
[SupportedOSPlatform("windows")]
public sealed class RealSeveralServicesTests : IDisposable
{
  private const string Clock = "SelfManagedServicePair.clock";
  private const string Cleaner = "SelfManagedServicePair.cleaner";
  private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "SeveralServices.exe");
  private static readonly string Installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SelfManagedServicePair");

  private readonly DirectoryInfo _folder = Directory.CreateDirectory(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), $"self managed service {Guid.NewGuid():N}"));

  public static bool Enabled => RealServiceTests.Enabled;

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void BothServices_RunWithTheirOwnAccounts_AndAreRemovedTogether()
  {
    var installed = Run(0, $"{Cleaner} is running", "--install", "--folder", _folder.FullName, "--keep", "3");
    Assert.Contains("Installed now: clock, cleaner.", installed, StringComparison.Ordinal);
    WaitFor("clock.log", $"running as {Clock}");
    WaitFor("cleaner.log", $"keeps 3 lines, running as {Environment.MachineName}$");

    Run(0, $"{Clock} has stopped", "--stop", "--service", "clock");
    var status = Run(0, $"{Clock} is installed: stopped", "--status");
    Assert.Contains($"{Cleaner} is installed: running", status, StringComparison.Ordinal);
    Run(0, $"{Clock} is running", "--start");
    Run(0, $"{Cleaner} is running again", "--restart");

    Run(0, $"Removed {Clock}", "--uninstall");
    Assert.False(Directory.Exists(Installed), "The installed files are still there.");
  }

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void OneService_CanBeAddedAndRemovedAlone()
  {
    Run(0, $"{Clock} is running", "--install", "--service", "clock", "--folder", _folder.FullName);
    Run(0, $"{Cleaner} is not installed", "--status");

    var added = Run(0, $"Installed {Cleaner}", "--install", "--service", "cleaner", "--folder", _folder.FullName, "--keep", "4");
    Assert.Contains($"Updated {Clock}", added, StringComparison.Ordinal);
    WaitFor("cleaner.log", "keeps 4 lines");

    Run(0, $"Updated {Cleaner}", "--install", "--service", "cleaner", "--folder", _folder.FullName, "--keep", "5");
    WaitFor("cleaner.log", "keeps 5 lines");

    Run(0, $"Removed {Clock}", "--uninstall", "--service", "clock");
    Run(0, $"{Cleaner} is installed: running", "--status");
    Assert.True(Directory.Exists(Installed), "The files that the other service needs are gone.");

    Run(0, $"Installed {Clock}", "--install");
    Run(0, $"Removed {Clock}", "--uninstall");
  }

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void WhenOneServiceFails_BothGoBack()
  {
    Run(0, "is running", "--install", "--folder", _folder.FullName, "--keep", "6");
    var leftover = Path.Combine(Installed, "only in the old version.txt");
    File.WriteAllText(leftover, "");

    var failed = Run(1, $"The old version of {Clock} is back, and running", "--install", "--service", "cleaner", "--fail-after", "1");
    Assert.Contains($"The old version of {Cleaner} is back, and running", failed, StringComparison.Ordinal);
    Assert.True(File.Exists(leftover), "The old files were not put back.");
    File.Delete(Path.Combine(_folder.FullName, "cleaner.log"));
    WaitFor("cleaner.log", "keeps 6 lines");

    // An added service that fails is removed again.
    Run(0, $"Removed {Cleaner}", "--uninstall", "--service", "cleaner");
    Run(1, $"The old version of {Clock} is back, and running", "--install", "--service", "cleaner", "--fail-after", "1");
    Run(0, $"{Cleaner} is not installed", "--status");
  }

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void Settings_AreShared_ButEachInstanceHasItsOwnFiles()
  {
    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SelfManagedServicePair");
    var own = Path.Combine(root, "$callbacks");
    Run(0, own, "--install", "--instance", "callbacks");
    WaitFor(Path.Combine(own, "cleaner.log"), "keeps 100 lines");
    File.WriteAllText(Path.Combine(root, "shared", "keep.txt"), "7");
    WaitFor(Path.Combine(own, "cleaner.log"), "keeps 7 lines");

    var removed = Run(0, $"Its files stay in {own} and {Path.Combine(root, "shared")}.", "--uninstall", "--instance", "callbacks");
    Assert.Contains($"Removed {Clock}$callbacks", removed, StringComparison.Ordinal);
    Run(0, $"Deleted {own}.", "--uninstall", "--purge", "--instance", "callbacks");
    Assert.False(Directory.Exists(root));
    Run(0, "is not installed", "--uninstall", "--instance", "callbacks");
  }

  public void Dispose()
  {
    if (Enabled)
    {
      RealServiceTests.StartProgram(Program, ["--uninstall", "--purge"], []);
      RealServiceTests.StartProgram(Program, ["--uninstall", "--purge", "--instance", "callbacks"], []);
    }
    _folder.Delete(recursive: true);
  }

  private static string Run(int exitCode, string message, params string[] arguments)
  {
    var (actual, text) = RealServiceTests.StartProgram(Program, arguments, []);
    Assert.True(actual == exitCode && text.Contains(message, StringComparison.Ordinal), $"{string.Join(" ", arguments)} gave {actual}, not {exitCode} with '{message}': {text}");
    return text;
  }

  private void WaitFor(string file, string text)
  {
    var clock = Stopwatch.StartNew();
    while (!Contains(Path.Combine(_folder.FullName, file), text))
    {
      Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"{file} does not contain '{text}'.");
      Thread.Sleep(200);
    }
  }

  private static bool Contains(string file, string text)
  {
    try
    {
      return File.ReadAllText(file).Contains(text, StringComparison.Ordinal);
    }
    catch (IOException)
    {
      // Not there yet, or one of the services writes to it.
      return false;
    }
  }
}
