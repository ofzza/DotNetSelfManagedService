using Microsoft.Extensions.Hosting;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>Managing a program with several services, with real files and a stand-in for Windows.</summary>
public sealed class SeveralServicesTests : IDisposable
{
  private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("self managed service ");
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly List<string> _callbacks = [];
  private readonly string _source;
  private readonly string _root;
  private readonly FakeServices _services;

  public SeveralServicesTests()
  {
    _source = _temp.CreateSubdirectory("Downloads").FullName;
    _root = _temp.CreateSubdirectory("Programs").FullName;
    _services = new() { InstallRoot = _root };
    WriteVersion("1");
  }

  public void Dispose() => _temp.Delete(recursive: true);

  private void WriteVersion(string version) => File.WriteAllText(Path.Combine(_source, "example.exe"), version);

  private string? InstalledVersion(string folder = "example")
  {
    var file = Path.Combine(_root, folder, "example.exe");
    return File.Exists(file) ? File.ReadAllText(file) : null;
  }

  private static ProgramService Service(string name, ServiceAccount? account = null) =>
    new() { Name = name, Account = account ?? ServiceAccount.Limited, Configure = (_, _) => Assert.Fail("The work was set up.") };

  private static ProgramDefinition Program(params ProgramService[] services) =>
    new() { Name = "example", AllowInstances = true, AllowSeparateInstall = true, Services = services };

  private static readonly ProgramDefinition WebAndJobs = Program(Service("web"), Service("jobs", ServiceAccount.FullRights));

  private ServiceAccount Custom(string user, Func<bool>? accept = null) => ServiceAccount.Custom(
    install =>
    {
      _callbacks.Add($"get {user} [{string.Join(" ", install.Arguments)}] {install.Instance}");
      return accept?.Invoke() == false ? null : new(user, "secret");
    },
    uninstall => _callbacks.Add($"after {uninstall.AccountName} [{string.Join(" ", uninstall.InstallArguments)}] [{string.Join(" ", uninstall.Arguments)}] {uninstall.Instance}"));

  private async Task Run(int exitCode, ProgramDefinition program, string commandLine, string? from = null)
  {
    _services.Calls.Clear();
    _output.GetStringBuilder().Clear();
    _error.GetStringBuilder().Clear();
    var actual = await ServiceProgram.RunAsync(commandLine.Split(' '), ManagedProgram.From(program), new()
    {
      Services = _services,
      ProgramPath = Path.Combine(from ?? _source, "example.exe"),
      ProgramFolder = from ?? _source,
      Output = _output,
      Error = _error,
    }, TestContext.Current.CancellationToken);
    Assert.True(exitCode == actual, $"{commandLine} gave {actual}, not {exitCode}: {_output}{_error}");
  }

  [Fact]
  public async Task Install_AddsAllServices_WhichShareTheirFiles()
  {
    await Run(0, WebAndJobs, "--install --port 80");

    Assert.Equal(["example.jobs Running FullRights [--service jobs --port 80]", "example.web Running Limited [--service web --port 80]"], _services.Installed);
    Assert.Equal(["create example.web", "create example.jobs", "start example.web", "start example.jobs"], _services.Calls);
    Assert.Equal(["example"], Directory.GetDirectories(_root).Select(Path.GetFileName));
  }

  [Fact]
  public async Task EachInstance_HasItsOwnServicesAndFiles()
  {
    await Run(0, WebAndJobs, "--install");
    await Run(0, WebAndJobs, "--install --instance test --port 81");

    Assert.Contains("example.web$test Running Limited [--service web --instance test --port 81]", _services.Installed);
    Assert.Equal("1", InstalledVersion("example$test"));

    await Run(0, WebAndJobs, "--uninstall");
    Assert.Contains("Still installed: example.jobs$test, example.web$test.", _output.ToString(), StringComparison.Ordinal);
    Assert.Null(InstalledVersion());

    await Run(0, WebAndJobs, "--uninstall --instance test");
    Assert.Empty(_services.Installed);
    Assert.Empty(Directory.GetDirectories(_root));
  }

  [Fact]
  public async Task Services_StopInReverse()
  {
    await Run(0, WebAndJobs, "--install");

    await Run(0, WebAndJobs, "--restart");
    Assert.Equal(["stop example.jobs", "stop example.web", "start example.web", "start example.jobs"], _services.Calls);

    await Run(0, WebAndJobs, "--uninstall");
    Assert.Equal(["stop example.jobs", "stop example.web", "delete example.jobs", "delete example.web"], _services.Calls);
  }

  [Fact]
  public async Task OneService_CanBeStoppedAlone()
  {
    await Run(0, WebAndJobs, "--install");

    await Run(0, WebAndJobs, "--stop --service WEB");
    Assert.Equal(["stop example.web"], _services.Calls);

    await Run(0, WebAndJobs, "--start");
    Assert.Equal(["start example.web"], _services.Calls);
  }

  [Fact]
  public async Task OneService_CanBeInstalledAlone_AndTheOtherAddedLater()
  {
    await Run(0, WebAndJobs, "--install --service web --port 80");
    Assert.Equal(["example.web Running Limited [--service web --port 80]"], _services.Installed);

    // Flags for all services leave out what somebody chose not to install.
    await Run(0, WebAndJobs, "--restart");
    await Run(1, WebAndJobs, "--start --service jobs");
    Assert.Contains("Use --install --service jobs first.", _error.ToString(), StringComparison.Ordinal);
    await Run(0, WebAndJobs, "--status");
    Assert.Contains("example.jobs is not installed.", _output.ToString(), StringComparison.Ordinal);

    // The new version replaces the files of both, so both are updated. Only the chosen one gets the arguments.
    WriteVersion("2");
    await Run(0, WebAndJobs, "--install --service jobs --hours 2");
    Assert.Equal(["example.jobs Running FullRights [--service jobs --hours 2]", "example.web Running Limited [--service web --port 80]"], _services.Installed);
    Assert.Contains("Updated example.web", _output.ToString(), StringComparison.Ordinal);
    Assert.Equal("2", InstalledVersion());
    Assert.True(_services.AllRestartAfterCrash);
  }

  [Fact]
  public async Task InstallWithoutAService_AddsTheMissingOnes()
  {
    await Run(0, WebAndJobs, "--install --service web --port 80");
    await Run(0, WebAndJobs, "--install");

    Assert.Equal(["example.jobs Running FullRights [--service jobs]", "example.web Running Limited [--service web --port 80]"], _services.Installed);
  }

  [Fact]
  public async Task AServiceThatWasNotChosen_StaysStopped()
  {
    await Run(0, WebAndJobs, "--install");
    await Run(0, WebAndJobs, "--stop --service jobs");

    await Run(0, WebAndJobs, "--install --service web");

    Assert.Contains("example.jobs Stopped FullRights [--service jobs]", _services.Installed);
    Assert.Contains("It is stopped, as before.", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task UninstallingOneService_KeepsTheFilesForTheOthers()
  {
    await Run(0, WebAndJobs, "--install");

    await Run(0, WebAndJobs, "--uninstall --service web");
    Assert.Equal(["example.jobs Running FullRights [--service jobs]"], _services.Installed);
    Assert.Equal("1", InstalledVersion());

    await Run(0, WebAndJobs, "--uninstall --service jobs");
    Assert.Null(InstalledVersion());
  }

  [Theory]
  [InlineData("example.web", null)]
  [InlineData("example.jobs", null)]
  [InlineData(null, "stop example.web")]
  [InlineData(null, "change example.jobs")]
  [InlineData(null, "start example.jobs")]
  public async Task WhenOneUpdateFails_AllGoBack(string? breaks, string? refused)
  {
    await Run(0, WebAndJobs, "--install --port 80");
    var before = _services.Installed;
    WriteVersion("2");
    _services.Breaks = breaks;
    _services.Refused = refused;
    _services.RefusesOnce = true;

    await Run(1, WebAndJobs, "--install --broken");

    Assert.Equal(before, _services.Installed);
    Assert.Equal("1", InstalledVersion());
    Assert.True(_services.AllRestartAfterCrash);
    Assert.Contains("The old version of example.web is back, and running", _error.ToString(), StringComparison.Ordinal);
    Assert.Contains("The old version of example.jobs is back, and running", _error.ToString(), StringComparison.Ordinal);
  }

  // Otherwise one bad service would take down the ones that still work.
  [Fact]
  public async Task WhenAnOldServiceDoesNotStartAgain_TheOthersStillDo()
  {
    await Run(0, WebAndJobs, "--install");
    WriteVersion("2");
    _services.Refused = "start example.web";

    await Run(1, WebAndJobs, "--install");

    Assert.Equal("1", InstalledVersion());
    Assert.Equal(["example.jobs Running FullRights [--service jobs]", "example.web Stopped Limited [--service web]"], _services.Installed);
    Assert.Contains("example.web is back, but does not start", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task WhenAnAddedServiceFails_ItIsRemoved_AndTheOthersGoBack()
  {
    await Run(0, WebAndJobs, "--install --service web");
    WriteVersion("2");
    _services.Breaks = "example.jobs";

    await Run(1, WebAndJobs, "--install --service jobs --broken");

    Assert.Equal(["example.web Running Limited [--service web]"], _services.Installed);
    Assert.Equal("1", InstalledVersion());
  }

  [Fact]
  public async Task WhenAServiceDoesNotStartInTheFirstInstallation_AllStay_AndTheOthersStart()
  {
    _services.Refused = "start example.web";

    await Run(1, WebAndJobs, "--install");

    Assert.Equal(["example.jobs Running FullRights [--service jobs]", "example.web Stopped Limited [--service web]"], _services.Installed);
    Assert.Equal("1", InstalledVersion());
  }

  [Fact]
  public async Task WhenAServiceCannotBeCreated_NothingStays()
  {
    _services.Refused = "create example.jobs";

    await Run(1, WebAndJobs, "--install");

    Assert.Empty(_services.Installed);
    Assert.Null(InstalledVersion());
  }

  [Fact]
  public async Task WithACustomAccount_AFailedInstallationIsUndoneCompletely()
  {
    _services.Refused = "start example.jobs";

    await Run(1, Program(Service("web", Custom("one")), Service("jobs", Custom("two"))), "--install --port 80");

    Assert.Empty(_services.Installed);
    Assert.Null(InstalledVersion());
    Assert.Equal(["get one [--port 80] ", "get two [--port 80] ", "after two [--port 80] [] ", "after one [--port 80] [] "], _callbacks);
  }

  // The program may already have created the first user.
  [Fact]
  public async Task WhenTheSecondAccountIsCancelled_TheFirstIsCleanedUp()
  {
    await Run(1, Program(Service("web", Custom("one")), Service("jobs", Custom("two", () => false))), "--install");

    Assert.Empty(_services.Calls);
    Assert.Equal(["get one [] ", "get two [] ", "after one [] [] "], _callbacks);
  }

  [Fact]
  public async Task AnUpdate_OnlyAsksForTheAccountOfAServiceItAdds()
  {
    await Run(0, Program(Service("web", Custom("one"))), "--install");
    _callbacks.Clear();

    await Run(0, Program(Service("web", Custom("one")), Service("jobs", Custom("two"))), "--install");

    Assert.Equal(["get two [] "], _callbacks);
    Assert.Equal(2, _services.Installed.Length);
  }

  // The service that runs is not touched, as nothing has changed yet when the account is chosen.
  [Fact]
  public async Task WhenTheAccountOfAnAddedServiceIsCancelled_NothingStops()
  {
    await Run(0, Program(Service("web")), "--install");
    WriteVersion("2");

    await Run(1, Program(Service("web"), Service("jobs", Custom("two", () => false))), "--install");

    Assert.Empty(_services.Calls);
    Assert.Equal("1", InstalledVersion());
  }

  [Fact]
  public async Task AfterUninstall_GetsTheProgramsOwnArguments()
  {
    var program = Program(Service("web", Custom("one")), Service("jobs"));
    await Run(0, program, "--install --instance test --port 80");
    _callbacks.Clear();

    await Run(0, program, "--uninstall --instance test --service web --keep-data");
    Assert.Equal(["after one [--port 80] [--keep-data] test"], _callbacks);

    // Nothing would do anything with them.
    await Run(2, program, "--uninstall --instance test --service jobs --keep-data");
  }

  [Theory]
  [InlineData("--install")]
  [InlineData("--uninstall")]
  public async Task AServiceThatTheNewVersionDoesNotHave_HasToBeRemovedFirst(string flag)
  {
    await Run(0, WebAndJobs, "--install");

    await Run(1, Program(Service("web")), flag);

    Assert.Empty(_services.Calls);
    Assert.Contains($"\"{Path.Combine(_root, "example", "example.exe")}\" --uninstall --service jobs", _error.ToString(), StringComparison.Ordinal);
    await Run(0, Program(Service("web")), "--status");
    Assert.Contains("example.jobs is installed, but not part of this version: running.", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task AProgramThatUsedToHaveOneService_IsRemovedFirst()
  {
    var installed = Directory.CreateDirectory(Path.Combine(_root, "example")).FullName;
    File.WriteAllText(Path.Combine(installed, "example.exe"), "0");
    _services.Add("example", Path.Combine(installed, "example.exe"));

    await Run(1, WebAndJobs, "--install");

    Assert.Contains("example is installed, but not part of this version.", _error.ToString(), StringComparison.Ordinal);
    Assert.EndsWith("example.exe\" --uninstall", _error.ToString().TrimEnd(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task AnotherProgramWithASimilarName_IsLeftAlone()
  {
    _services.Add("example.other", "/elsewhere/other.exe");

    await Run(0, WebAndJobs, "--install");
    await Run(0, WebAndJobs, "--uninstall");

    Assert.Single(_services.Installed);
    Assert.Null(InstalledVersion());
  }

  [Fact]
  public async Task TheInstalledCopy_OnlyChangesTheChosenService()
  {
    await Run(0, WebAndJobs, "--install");
    var installed = Path.Combine(_root, "example");

    await Run(0, WebAndJobs, "--install --service web --port 81", from: installed);
    Assert.DoesNotContain(_services.Calls, c => c.EndsWith("jobs", StringComparison.Ordinal));
    Assert.Contains("example.web Running Limited [--service web --port 81]", _services.Installed);

    await Run(0, WebAndJobs, "--uninstall --service jobs", from: installed);
    await Run(0, WebAndJobs, "--install", from: installed);
    Assert.Equal(["create example.jobs", "start example.jobs"], _services.Calls);
  }

  [Fact]
  public async Task WithoutAdministratorRights_TheWholeCommandLineIsRepeatedOnce()
  {
    _services.HasAdministratorRights = false;

    await Run(7, WebAndJobs, "--install --service web --port 80");

    Assert.Equal(["ask --install --service web --port 80"], _services.Calls);
  }

  [Theory]
  [InlineData("--install --service web", "belong together")]
  [InlineData("--uninstall --service web", "belong together")]
  [InlineData("--stop --service wep", "There is no service 'wep'. Choose from: web, jobs.")]
  [InlineData("--stop --service", "Choose from: web, jobs.")]
  [InlineData("--stop --service web --service=jobs", "only once")]
  [InlineData("--stop ---service web", "Did you mean --service?")]
  public async Task WhatMakesNoSense_IsRefused(string commandLine, string message)
  {
    await Run(2, WebAndJobs with { AllowSeparateInstall = false }, commandLine);

    Assert.Empty(_services.Calls);
    Assert.Contains(message, _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void InAProgramWithOneService_TheServiceFlagBelongsToTheProgram()
  {
    var program = ManagedProgram.From(new ServiceDefinition { Name = "example", Account = ServiceAccount.Limited }, (_, _) => { });

    Assert.Equal(["--service", "web"], ManagementCommandLine.Parse(["--install", "--service", "web"], program, allowSlash: true).ProgramArguments);
  }

  [Fact]
  public async Task Help_ListsTheServices()
  {
    var program = Program(Service("web") with { Description = "Serves the page." }, Service("jobs", ServiceAccount.FullRights));

    await Run(0, program, "--help");
    Assert.Contains("  web   Serves the page. Runs with a limited account.", _output.ToString(), StringComparison.Ordinal);
    Assert.Contains("  jobs  Runs with full rights.", _output.ToString(), StringComparison.Ordinal);
    Assert.Contains("--service <name>", _output.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("not with --install", _output.ToString(), StringComparison.Ordinal);

    await Run(0, program with { AllowSeparateInstall = false }, "--help");
    Assert.Contains("not with --install or --uninstall", _output.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData()]
  [InlineData("web", "WEB")]
  [InlineData("a.b")]
  [InlineData("a$b")]
  [InlineData("")]
  public void NamesThatWouldNotWork_AreRefusedUpFront(params string[] names) =>
    Assert.Throws<ArgumentException>(() => ManagedProgram.From(Program([.. names.Select(n => Service(n))])));
}
