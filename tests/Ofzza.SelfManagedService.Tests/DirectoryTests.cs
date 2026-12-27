using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>Where services work, with real directories and a stand-in for the rights of Windows.</summary>
public sealed class DirectoryTests : IDisposable
{
  private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("self managed service ");
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly List<string> _seen = [];
  private readonly FakeServices _services;
  private string _program;
  private readonly string _data;
  private string? _entered;
  private bool _endsAfterSetup;

  public DirectoryTests()
  {
    _data = _temp.CreateSubdirectory("Data").FullName;
    _services = new() { InstallRoot = _temp.CreateSubdirectory("Programs").FullName, Directories = new FakeDirectories(_data) };
    _program = Path.Combine(_temp.CreateSubdirectory("Downloads").FullName, "example.exe");
    File.WriteAllText(_program, "1");
  }

  public void Dispose() => _temp.Delete(recursive: true);

  private FakeDirectories Directories => (FakeDirectories)_services.Directories;

  private string Main => Path.Combine(_data, "example", "main");
  private string Shared => Path.Combine(_data, "example", "shared");
  private string Test => Path.Combine(_data, "example", "$test");

  private ProgramDefinition Program => new()
  {
    Name = "example",
    AllowInstances = true,
    AllowSeparateInstall = true,
    Services =
    [
      new() { Name = "watcher", Account = Account("user1"), Configure = See },
      new() { Name = "jobs", Account = Account("user2"), Configure = (_, _) => { } },
    ],
  };

  private static ServiceAccount Account(string name) => ServiceAccount.Custom(install => Task.FromResult<AccountCredentials?>(new(name + install.Instance, "")));

  private void See(HostApplicationBuilder builder, ServiceContext service)
  {
    builder.Logging.ClearProviders();
    _seen.Add($"{service.Instance} {service.WorkingDirectory} {service.SharedDirectory} {service.Installed}");
    if (_endsAfterSetup)
    {
      throw new NotSupportedException();
    }
    builder.Services.AddHostedService<Nothing>();
  }

  private sealed class Nothing(IHostApplicationLifetime lifetime) : BackgroundService
  {
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
      lifetime.StopApplication();
      return Task.CompletedTask;
    }
  }

  private Task Run(int exitCode, string commandLine, bool isService = false) => Run(exitCode, Program, commandLine, isService);

  private async Task Run(int exitCode, ProgramDefinition program, string commandLine, bool isService = false)
  {
    _services.Calls.Clear();
    _output.GetStringBuilder().Clear();
    _error.GetStringBuilder().Clear();
    var actual = await ServiceProgram.RunAsync(commandLine.Split(' '), ManagedProgram.From(program), new()
    {
      Services = _services,
      ProgramPath = _program,
      ProgramFolder = Path.GetDirectoryName(_program),
      AllowSlash = true,
      IsService = isService,
      EnterDirectory = directory => _entered = directory,
      Output = _output,
      Error = _error,
    }, TestContext.Current.CancellationToken);
    Assert.True(exitCode == actual, $"{commandLine} gave {actual}, not {exitCode}: {_output}{_error}");
  }

  private static void Store(string directory) => File.WriteAllText(Path.Combine(directory, "kept.txt"), "kept");

  [Fact]
  public async Task Installing_CreatesTheDirectories_AndOnlyLetsTheRightServicesIn()
  {
    await Run(0, "--install");
    Assert.Equal(["user1", "user2"], Directories.Access[Main]);
    Assert.Equal(["(names)"], Directories.Access[Path.Combine(_data, "example")]);

    await Run(0, "--install --instance test");
    Assert.Equal(["user1", "user2"], Directories.Access[Main]);
    Assert.Equal(["user1test", "user2test"], Directories.Access[Test]);
    Assert.Equal(["user1", "user1test", "user2", "user2test"], Directories.Access[Shared]);
  }

  // A service that starts without them would fail at once.
  [Fact]
  public async Task TheDirectories_AreReady_BeforeTheFirstStart()
  {
    _services.Refused = "start example.watcher";

    await Run(1, "--install --service watcher");

    Assert.Equal(["user1"], Directories.Access[Main]);
  }

  [Fact]
  public async Task AddingAndRemovingServices_ChangesWhoCanUseThem()
  {
    await Run(0, "--install --service watcher");
    Store(Main);
    Assert.Equal(["user1"], Directories.Access[Main]);
    await Run(0, "--install");
    Assert.Equal(["user1", "user2"], Directories.Access[Main]);
    await Run(0, "--install --instance test");

    await Run(0, "--uninstall --service watcher");
    Assert.Equal(["user2"], Directories.Access[Main]);
    Assert.Equal(["user1test", "user2", "user2test"], Directories.Access[Shared]);

    await Run(0, "--uninstall");
    Assert.Empty(Directories.Access[Main]);
    Assert.Equal(["user1test", "user2test"], Directories.Access[Shared]);
  }

  [Fact]
  public async Task AnUpdate_KeepsWhatIsStored()
  {
    await Run(0, "--install");
    Store(Main);
    Store(Shared);

    await Run(0, "--install");

    Assert.True(File.Exists(Path.Combine(Main, "kept.txt")));
    Assert.True(File.Exists(Path.Combine(Shared, "kept.txt")));
    Assert.Single(Directory.GetDirectories(_data));
  }

  // Every user can create directories there, also with a copy of the marker.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task ADirectoryOfSomebodyElse_IsLeftAlone(bool hasMarker)
  {
    var foreign = Path.Combine(_data, "example");
    Directory.CreateDirectory(foreign);
    Store(foreign);
    if (hasMarker)
    {
      File.WriteAllText(Path.Combine(foreign, ".self-managed-service"), "example");
      Directories.Foreign.Add(foreign);
    }

    await Run(0, "--install");
    await Run(0, "--install --instance test");

    var own = Assert.Single(Directory.GetDirectories(_data), d => d != foreign);
    Assert.Matches("^example-[0-9a-f]{8}$", Path.GetFileName(own));
    Assert.Equal(["$test", "main", "shared"], Directory.GetDirectories(own).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal));
    Assert.Empty(Directory.GetDirectories(foreign));

    await Run(0, "--uninstall --purge");
    await Run(0, "--uninstall --purge --instance test");
    Assert.Equal([foreign], Directory.GetDirectories(_data));
    Assert.True(File.Exists(Path.Combine(foreign, "kept.txt")));
  }

  // An administrator can have created the directory, and still let every user put files into it.
  [Fact]
  public async Task AMarkerOfSomebodyElse_InATrustedDirectory_IsNotEnough()
  {
    var other = Path.Combine(_data, "example");
    Directory.CreateDirectory(other);
    var marker = Path.Combine(other, ".self-managed-service");
    File.WriteAllText(marker, "example");
    Directories.Foreign.Add(marker);

    await Run(0, "--install");

    Assert.Empty(Directory.GetDirectories(other));
  }

  [Fact]
  public async Task SomebodyWhoIsQuicker_IsNotTrusted()
  {
    Directories.TakenAtTheLastMoment = Path.Combine(_data, "example");

    await Run(0, "--install");

    Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_data, "example")));
    Assert.Equal(2, Directory.GetDirectories(_data).Length);
  }

  [Fact]
  public async Task OtherPrograms_WithSimilarNames_AreNotMixedUp()
  {
    await Run(0, "--install");
    await Run(0, Program with { Name = "example-12345678" }, "--install");
    await Run(0, Program with { Name = "example2" }, "--install");

    Assert.Equal(["example", "example-12345678", "example2"], Directory.GetDirectories(_data).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal));
    Store(Main);
    await Run(0, "--install");
  }

  // Guessing could give the services old settings, or those of a test.
  [Fact]
  public async Task WhenThereAreSeveral_NothingIsChanged()
  {
    await Run(0, "--install");
    Store(Main);
    var copy = Path.Combine(_data, "example-0123abcd");
    Directory.CreateDirectory(copy);
    File.Copy(Path.Combine(_data, "example", ".self-managed-service"), Path.Combine(copy, ".self-managed-service"));

    // Not even a question, as the answer would be for nothing.
    await Run(1, Program with { BeforeInstall = _ => throw new InvalidOperationException("It asked something.") }, "--install");
    Assert.Empty(_services.Calls);
    Assert.Contains(copy, _error.ToString(), StringComparison.Ordinal);
    await Run(1, "--uninstall --purge");
    Assert.Empty(_services.Calls);

    await Run(0, "--stop");
    await Run(0, "--uninstall");
    Assert.True(File.Exists(Path.Combine(Main, "kept.txt")));
  }

  [Fact]
  public async Task ALink_InPlaceOfADirectory_IsRefused()
  {
    await Run(0, "--install");
    Directory.Delete(Main);
    var target = _temp.CreateSubdirectory("Elsewhere").FullName;
    Store(target);
    Link(Main, target);

    await Run(1, "--install");
    Assert.Contains("is a link", _error.ToString(), StringComparison.Ordinal);

    await Run(0, "--uninstall --purge");
    Assert.False(Path.Exists(Main));
    Assert.True(File.Exists(Path.Combine(target, "kept.txt")), "Something behind a link was deleted.");
  }

  private static void Link(string path, string target)
  {
    try
    {
      Directory.CreateSymbolicLink(path, target);
    }
    catch (IOException) when (OperatingSystem.IsWindows())
    {
      Assert.Skip("Windows only lets administrators create symbolic links.");
    }
  }

  [Fact]
  public async Task AsAService_ItWorksInItsDirectory()
  {
    await Run(0, "--install");
    await Run(0, "--install --instance test");

    // Only Windows itself can start a service, so this ends once its work is set up.
    _endsAfterSetup = true;
    await Assert.ThrowsAsync<NotSupportedException>(() => Run(0, "--service watcher --instance test", isService: true));

    Assert.Equal(Test, _entered);
    Assert.Equal([$"test {Test} {Shared} {new InstalledDirectories(Test, Shared)}"], _seen);
  }

  // Working somewhere else would mean to run without its settings, and nobody would notice.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task AsAService_WithoutItsDirectories_ItDoesNotStart(bool isForeign)
  {
    await Run(0, "--install --instance test");
    if (isForeign)
    {
      Directories.Foreign.Add(Path.Combine(_data, "example"));
    }
    else
    {
      Directory.Delete(Test);
    }

    var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(0, "--service watcher --instance test", isService: true));

    Assert.Contains("--install --instance test", problem.Message, StringComparison.Ordinal);
    Assert.Empty(_seen);
    Assert.Null(_entered);
  }

  // The installed copy has nothing to update, but still has to do this.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task InstallingAgain_BringsMissingDirectoriesBack(bool fromInstalledCopy)
  {
    await Run(0, "--install");
    if (fromInstalledCopy)
    {
      _program = Path.Combine(_services.InstallRoot, "example", "example.exe");
    }
    Directory.Delete(Path.Combine(_data, "example"), recursive: true);

    await Run(0, "--install");

    Assert.True(Directory.Exists(Main));
    Assert.True(Directory.Exists(Shared));
  }

  [Fact]
  public async Task ByHand_ItWorksWhereItWasStarted_ButKnowsTheInstalledOnes()
  {
    var current = Directory.GetCurrentDirectory();
    await Run(0, "--service watcher");
    await Run(0, "--install");
    await Run(0, "--stop");
    await Run(0, "--service watcher");

    Assert.Null(_entered);
    Assert.Equal([$" {current} {current} ", $" {current} {current} {new InstalledDirectories(Main, Shared)}"], _seen);
  }

  [Fact]
  public async Task Uninstalling_KeepsFiles_AndSaysWhere()
  {
    await Run(0, "--install");
    Store(Main);

    await Run(0, "--uninstall");

    Assert.True(File.Exists(Path.Combine(Main, "kept.txt")));
    Assert.False(Directory.Exists(Shared));
    Assert.Contains($"Its files stay in {Main}. Use --uninstall --purge to delete them.", _output.ToString(), StringComparison.Ordinal);

    await Run(0, "--install");
    Assert.True(File.Exists(Path.Combine(Main, "kept.txt")));
    Assert.True(Directory.Exists(Shared));
  }

  [Fact]
  public async Task Uninstalling_RemovesWhatWasNeverUsed()
  {
    await Run(0, "--install");

    await Run(0, "--uninstall");

    Assert.Empty(Directory.GetDirectories(_data));
    Assert.DoesNotContain("--purge", _output.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("--uninstall --purge")]
  [InlineData("/PURGE /Uninstall")]
  public async Task Purging_DeletesEverything_WithTheLastInstance(string commandLine)
  {
    await Run(0, "--install");
    await Run(0, "--install --instance test");
    Store(Main);
    Store(Shared);
    Store(Test);
    File.SetAttributes(Path.Combine(Main, "kept.txt"), FileAttributes.ReadOnly);

    await Run(0, commandLine);
    Assert.False(Directory.Exists(Main));
    Assert.True(File.Exists(Path.Combine(Shared, "kept.txt")));
    Assert.True(File.Exists(Path.Combine(Test, "kept.txt")));

    await Run(0, commandLine + " --instance test");
    Assert.Empty(Directory.GetDirectories(_data));
  }

  [Fact]
  public async Task Purging_AlsoWorksLater_AndOnlyAsksForApprovalWhenNeeded()
  {
    await Run(0, "--install");
    Store(Main);
    await Run(0, "--uninstall");

    _services.HasAdministratorRights = false;
    await Run(7, "--uninstall --purge");
    Assert.Equal(["ask --uninstall --purge"], _services.Calls);
    _services.HasAdministratorRights = true;
    await Run(0, "--uninstall --purge");
    Assert.Empty(Directory.GetDirectories(_data));

    _services.HasAdministratorRights = false;
    await Run(0, "--uninstall --purge");
    Assert.Empty(_services.Calls);
  }

  // Somebody has decided to keep them.
  [Fact]
  public async Task Purging_NeverDeletesWhatAnotherInstanceHasLeft()
  {
    await Run(0, "--install");
    await Run(0, "--install --instance test");
    Store(Test);
    Store(Shared);
    await Run(0, "--uninstall --instance test");

    await Run(0, "--uninstall --purge");
    Assert.True(File.Exists(Path.Combine(Test, "kept.txt")));
    Assert.True(File.Exists(Path.Combine(Shared, "kept.txt")));
    Assert.Contains(Test, _output.ToString(), StringComparison.Ordinal);

    await Run(0, "--uninstall --purge --instance test");
    Assert.Empty(Directory.GetDirectories(_data));
  }

  [Fact]
  public async Task Purging_IsRefused_WhileOtherServicesUseTheFiles()
  {
    await Run(0, "--install");

    await Run(1, "--uninstall --purge --service watcher");
    Assert.Empty(_services.Calls);

    await Run(0, "--uninstall --service watcher");
    await Run(0, "--uninstall --purge --service jobs");
    Assert.Empty(Directory.GetDirectories(_data));
  }

  [Fact]
  public async Task Purge_BelongsToTheProgram_WithoutUninstall()
  {
    await Run(0, "--install --purge");

    Assert.Contains("example.jobs Running Custom [--service jobs --purge]", _services.Installed);
  }

  [Fact]
  public async Task TheProgram_CanAskFirst_AndAddPurgeItself()
  {
    IReadOnlyList<string>? answer = ["-Purge", "--port", "80"];
    List<string> seen = [];
    var program = Program with
    {
      BeforeUninstall = setup =>
      {
        seen.Add($"before {setup.Purge} {setup.WorkingDirectory}");
        return Task.FromResult<IReadOnlyList<string>?>(answer);
      },
      AfterUninstall = setup =>
      {
        seen.Add($"after {setup.Purge} [{string.Join(" ", setup.Arguments)}] {File.Exists(Path.Combine(setup.WorkingDirectory!, "kept.txt"))}");
        return Task.CompletedTask;
      },
    };
    await Run(0, program, "--install");
    Store(Main);

    _services.HasAdministratorRights = false;
    await Run(7, program, "--uninstall");
    Assert.Equal(["ask --uninstall --purge --port 80"], _services.Calls);
    _services.HasAdministratorRights = true;
    await Run(0, program, "--uninstall");
    Assert.Equal([$"before False {Main}", $"before False {Main}", "after True [--port 80] True"], seen);
    Assert.Empty(Directory.GetDirectories(_data));

    // It has nothing left to do, which is fine.
    answer = null;
    await Run(0, program, "--uninstall --purge");
  }

  // The program may have asked whether to really delete it.
  [Fact]
  public async Task ANo_WithPurge_DeletesNothing()
  {
    await Run(0, "--install");
    Store(Main);
    await Run(0, "--uninstall");

    await Run(1, Program with { BeforeUninstall = _ => Task.FromResult<IReadOnlyList<string>?>(null) }, "--uninstall --purge");

    Assert.True(File.Exists(Path.Combine(Main, "kept.txt")));
  }

  [Fact]
  public async Task Callbacks_KnowTheDirectories_OnceTheyExist()
  {
    List<string?> seen = [];
    var program = Program with
    {
      BeforeInstall = setup =>
      {
        seen.Add(setup.WorkingDirectory);
        return Task.FromResult<IReadOnlyList<string>?>(setup.Arguments);
      },
      AfterInstall = setup =>
      {
        seen.Add(setup.SharedDirectory);
        return Task.CompletedTask;
      },
    };

    await Run(0, program, "--install");
    await Run(0, program, "--install");

    Assert.Equal([null, Shared, Main, Shared], seen);
  }

  [Fact]
  public async Task AFailedFirstInstallation_LeavesNoDirectories()
  {
    _services.Refused = "start example.jobs";

    await Run(1, "--install");

    Assert.Empty(_services.Installed);
    Assert.Empty(Directory.GetDirectories(_data));
  }
}
