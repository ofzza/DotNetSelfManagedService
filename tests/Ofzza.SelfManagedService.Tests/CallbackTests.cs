namespace Ofzza.SelfManagedService.Tests;

/// <summary>What a program does before and after it is installed and uninstalled, with a stand-in for Windows.</summary>
public sealed class CallbackTests : IDisposable
{
  private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("self managed service ");
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly FakeServices _services;
  private readonly string _program;

  /// <summary>What <c>Before…</c> adds to the arguments, or null to cancel.</summary>
  private string[]? _answer = ["--answer"];

  private bool _fails;

  public CallbackTests()
  {
    _services = new() { InstallRoot = _temp.CreateSubdirectory("Programs").FullName };
    _program = Path.Combine(_temp.CreateSubdirectory("Downloads").FullName, "example.exe");
    File.WriteAllText(_program, "1");
  }

  public void Dispose() => _temp.Delete(recursive: true);

  /// <summary>Notes its calls between those to Windows, so that the order can be checked.</summary>
  private void Note(string name, SetupContext setup) => _services.Calls.Add(
    $"{name} [{string.Join(" ", setup.Arguments)}] {setup.Instance}/{setup.Service} [{string.Join(" ", setup.InstalledBefore)}] [{string.Join(" ", setup.InstalledNow)}]");

  private Func<SetupContext, Task<IReadOnlyList<string>?>> Before(string name) => async setup =>
  {
    // Not done at once, so the rest only works when the library waits for it.
    await Task.Delay(20);
    Note(name, setup);
    return _answer is null ? null : [.. setup.Arguments, .. _answer];
  };

  private Func<SetupContext, Task> After(string name) => async setup =>
  {
    await Task.Delay(20);
    Note(name, setup);
    if (_fails)
    {
      throw new InvalidOperationException("no space left");
    }
  };

  private ProgramDefinition Program => new()
  {
    Name = "example",
    AllowInstances = true,
    AllowSeparateInstall = true,
    BeforeInstall = Before("before install"),
    AfterInstall = After("after install"),
    BeforeUninstall = Before("before uninstall"),
    AfterUninstall = After("after uninstall"),
    Services =
    [
      new() { Name = "watcher", Account = ServiceAccount.Limited, Configure = (_, _) => { } },
      new() { Name = "jobs", Account = ServiceAccount.Limited, Configure = (_, _) => { } },
    ],
  };

  private Task Run(int exitCode, string commandLine, bool isApprovedCopy = false) => Run(exitCode, ManagedProgram.From(Program), commandLine, isApprovedCopy);

  private async Task Run(int exitCode, ManagedProgram program, string commandLine, bool isApprovedCopy = false)
  {
    _services.Calls.Clear();
    _output.GetStringBuilder().Clear();
    _error.GetStringBuilder().Clear();
    var actual = await ServiceProgram.RunAsync(commandLine.Split(' '), program, new()
    {
      Services = _services,
      ProgramPath = _program,
      ProgramFolder = Path.GetDirectoryName(_program),
      CanAskForApproval = !isApprovedCopy,
      Output = _output,
      Error = _error,
    }, TestContext.Current.CancellationToken);
    Assert.True(exitCode == actual, $"{commandLine} gave {actual}, not {exitCode}: {_output}{_error}");
  }

  [Fact]
  public async Task Installing_IsSurroundedByTheCallbacks_AndUsesTheAnswer()
  {
    await Run(0, "--install --port 80");

    Assert.Equal("before install [--port 80] / [] []", _services.Calls[0]);
    Assert.Equal("after install [--port 80 --answer] / [] [watcher jobs]", _services.Calls[^1]);
    Assert.Contains("example.watcher Running Limited [--service watcher --port 80 --answer]", _services.Installed);
  }

  [Fact]
  public async Task AnUpdate_CanBeToldFromAFirstInstallation()
  {
    await Run(0, "--install --service watcher --instance test");
    await Run(0, "--install --instance test");

    Assert.Equal("before install [] test/ [watcher] [watcher]", _services.Calls[0]);
    Assert.Equal("after install [--answer] test/ [watcher] [watcher jobs]", _services.Calls[^1]);
  }

  // The approved copy has no terminal, and must not ask what has already been answered.
  [Fact]
  public async Task TheAnswer_GoesToTheApprovedCopy_WhichDoesNotAskAgain()
  {
    _services.HasAdministratorRights = false;
    await Run(7, "-Install -Service=watcher --port 80 --instance TEST");
    Assert.Equal(["before install [--port 80] test/watcher [] []", "ask --install --service watcher --instance test --port 80 --answer"], _services.Calls);

    _services.HasAdministratorRights = true;
    await Run(0, "--install --service watcher --instance test --port 80 --answer", isApprovedCopy: true);
    Assert.DoesNotContain(_services.Calls, c => c.StartsWith("before", StringComparison.Ordinal));
    Assert.Equal("after install [--port 80 --answer] test/watcher [] [watcher]", _services.Calls[^1]);
  }

  [Fact]
  public async Task Cancelling_ChangesNothing_AndNobodyIsAskedForApproval()
  {
    await Run(0, "--install");
    _services.HasAdministratorRights = false;
    _answer = null;

    await Run(1, "--install");
    Assert.Single(_services.Calls);
    await Run(1, "--uninstall");
    Assert.Single(_services.Calls);
    Assert.Contains("cancelled", _error.ToString(), StringComparison.Ordinal);
    Assert.Equal(2, _services.Installed.Length);
  }

  [Fact]
  public async Task AfterUninstall_OnlyRuns_WhenTheLastServiceIsGone()
  {
    await Run(0, "--install");

    await Run(0, "--uninstall --service watcher");
    Assert.Equal(["before uninstall [] /watcher [watcher jobs] [watcher jobs]", "stop example.watcher", "delete example.watcher"], _services.Calls);

    await Run(0, "--uninstall --remove-data");
    Assert.Equal(["before uninstall [--remove-data] / [jobs] [jobs]", "stop example.jobs", "delete example.jobs", "after uninstall [--remove-data --answer] / [jobs] []"], _services.Calls);
    Assert.Empty(Directory.GetDirectories(_services.InstallRoot));
  }

  // Some things can only be deleted after a restart, so the program gets another chance.
  [Fact]
  public async Task UninstallingAgain_LetsTheProgramFinishItsCleanUp()
  {
    await Run(0, "--uninstall");
    Assert.Equal(["before uninstall [] / [] []", "after uninstall [--answer] / [] []"], _services.Calls);

    _services.HasAdministratorRights = false;
    await Run(7, "--uninstall");
    Assert.Equal("ask --uninstall --answer", _services.Calls[^1]);
    Assert.Empty(_output.ToString());

    // Nothing is left, which is what was asked for.
    _answer = null;
    await Run(0, "--uninstall");
    Assert.Single(_services.Calls);
    Assert.Contains("is not installed", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task WithoutAQuestion_UninstallingNothing_DoesNothing()
  {
    var program = ManagedProgram.From(Program with { BeforeUninstall = null });
    _services.HasAdministratorRights = false;

    await Run(0, program, "--uninstall");

    Assert.Empty(_services.Calls);
  }

  [Fact]
  public async Task AFailedCallback_IsReported_ButUndoesNothing()
  {
    _fails = true;

    await Run(1, "--install");
    Assert.Equal(2, _services.Installed.Length);
    Assert.Contains("no space left", _error.ToString(), StringComparison.Ordinal);

    await Run(1, "--uninstall");
    Assert.Empty(_services.Installed);
    Assert.Empty(Directory.GetDirectories(_services.InstallRoot));
  }

  [Fact]
  public async Task AFailedInstallation_IsNotReportedAsInstalled()
  {
    _services.Refused = "start example.jobs";

    await Run(1, "--install");

    Assert.DoesNotContain(_services.Calls, c => c.StartsWith("after", StringComparison.Ordinal));
  }

  [Fact]
  public async Task AProgramWithOneService_HasTheSameCallbacks()
  {
    var program = ManagedProgram.From(new ServiceDefinition
    {
      Name = "example",
      Account = ServiceAccount.Limited,
      BeforeInstall = Before("before install"),
      AfterInstall = After("after install"),
      AfterUninstall = After("after uninstall"),
    }, (_, _) => { });

    await Run(0, program, "--install");
    Assert.Equal("after install [--answer] / [] [example]", _services.Calls[^1]);
    await Run(0, program, "--uninstall --remove-data");
    Assert.Equal("after uninstall [--remove-data] / [example] []", _services.Calls[^1]);
  }

  // Otherwise an answer that is added in an update would silently replace everything that was kept.
  [Fact]
  public async Task TheCallbacks_KnowWhatEachServiceWasInstalledWith()
  {
    List<string> seen = [];
    var program = ManagedProgram.From(Program with
    {
      BeforeInstall = setup =>
      {
        Look("before", setup);
        return Task.FromResult<IReadOnlyList<string>?>(setup.Arguments);
      },
      AfterUninstall = setup =>
      {
        Look("after", setup);
        return Task.CompletedTask;
      },
    });
    void Look(string when, SetupContext setup) =>
      seen.Add($"{when} {string.Join(", ", setup.InstalledArguments.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}: {string.Join(" ", s.Value)}"))}");

    _answer = [];
    await Run(0, program, "--install --instance test --service watcher --port 80");
    await Run(0, program, "--install --instance test --service jobs --port 81");
    await Run(0, program, "--uninstall --instance test");

    Assert.Equal(["before ", "before watcher: --port 80", "after jobs: --port 81, watcher: --port 80"], seen);
  }

  [Fact]
  public async Task AfterUninstall_WaitsForAServiceOfAnotherVersion()
  {
    var older = Program with { Services = [.. Program.Services, new() { Name = "old", Account = ServiceAccount.Limited, Configure = (_, _) => { } }] };
    var newer = Program with { Services = [Program.Services[0]] };
    await Run(0, ManagedProgram.From(older), "--install");
    await Run(0, ManagedProgram.From(older), "--uninstall --service jobs");

    await Run(0, ManagedProgram.From(newer), "--uninstall --service watcher");

    Assert.DoesNotContain(_services.Calls, c => c.StartsWith("after", StringComparison.Ordinal));
    Assert.Single(_services.Installed);
  }

  [Fact]
  public async Task OtherFlags_CallNothing()
  {
    await Run(0, "--install");

    foreach (var flag in (string[])["--stop", "--start", "--restart", "--status", "--help"])
    {
      await Run(0, flag);
      Assert.DoesNotContain(_services.Calls, c => c.StartsWith("before", StringComparison.Ordinal) || c.StartsWith("after", StringComparison.Ordinal));
    }
  }
}
