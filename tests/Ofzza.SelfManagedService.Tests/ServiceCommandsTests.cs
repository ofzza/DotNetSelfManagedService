namespace Ofzza.SelfManagedService.Tests;

public sealed class ServiceCommandsTests
{
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();

  private int Execute(ManagementCommand command, IServiceManager? services, string? programPath = "example.exe", bool canAsk = true) =>
    new ServiceCommands(ManagedProgram.From(new ServiceDefinition { Name = "example", Account = ServiceAccount.FullRights }, (_, _) => { }), null, null, new() { Services = services, ProgramPath = programPath, CanAskForApproval = canAsk, Output = _output, Error = _error })
      .Execute(command, [], [ManagementCommandLine.FlagOf(command), "--all"]);

  private int ExecuteWithInstances(ManagementCommand command, string? instance, IServiceManager services, params string[] arguments) =>
    new ServiceCommands(ManagedProgram.From(new ServiceDefinition { Name = "example", DisplayName = "Example service", AllowInstances = true, Account = ServiceAccount.FullRights }, (_, _) => { }), instance, null, new() { Services = services, ProgramPath = InstalledProgram(services, instance), Output = _output, Error = _error })
      .Execute(command, arguments, []);

  /// <summary>Started from where it is installed, so that these tests need no files. InstallationTests has the rest.</summary>
  private static string InstalledProgram(IServiceManager services, string? instance) =>
    Path.Combine(services.InstallRoot, instance is null ? "example" : $"example${instance}", "example.exe");

  [Fact]
  public void Install_CreatesTheServiceWithItsArguments_AndStartsIt()
  {
    var services = new FakeServiceManager();

    Assert.Equal(ExitCodes.Done, ExecuteWithInstances(ManagementCommand.Install, null, services, "--data", "D:\\Data"));
    Assert.Equal(["create example (Example service) [--data|D:\\Data]", "start"], services.Calls);
  }

  // Started as "dotnet example.dll", the running program is dotnet, which must not become the service.
  [Theory]
  [InlineData("/usr/bin/dotnet")]
  [InlineData("dotnet.exe")]
  [InlineData(null)]
  public void Install_RefusesAProgramWithoutItsOwnExecutable(string? path)
  {
    var services = new FakeServiceManager();

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, path));
    Assert.Empty(services.Calls);
  }

  [Fact]
  public void AnInstalledServiceThatDoesNotStart_IsReportedAsAFailure()
  {
    var services = new FakeServiceManager { Refusal = new("it stopped again"), RefusedAction = "start" };

    Assert.Equal(ExitCodes.Failed, ExecuteWithInstances(ManagementCommand.Install, null, services));
    Assert.Contains("Installed example", _output.ToString(), StringComparison.Ordinal);
    Assert.Contains("it stopped again", _error.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(ManagementCommand.Uninstall, ServiceState.Running, "stop,delete")]
  [InlineData(ManagementCommand.Uninstall, ServiceState.Stopped, "delete")]
  [InlineData(ManagementCommand.Uninstall, ServiceState.NotInstalled, "")]
  [InlineData(ManagementCommand.Start, ServiceState.Stopped, "start")]
  [InlineData(ManagementCommand.Start, ServiceState.Running, "")]
  [InlineData(ManagementCommand.Stop, ServiceState.Running, "stop")]
  [InlineData(ManagementCommand.Stop, ServiceState.Stopped, "")]
  [InlineData(ManagementCommand.Restart, ServiceState.Running, "stop,start")]
  [InlineData(ManagementCommand.Restart, ServiceState.Stopped, "start")]
  [InlineData(ManagementCommand.Status, ServiceState.Running, "")]
  [InlineData(ManagementCommand.Status, ServiceState.NotInstalled, "")]
  internal void ACommand_DoesOnlyWhatIsLeftToDo(ManagementCommand command, ServiceState state, string calls)
  {
    var services = new FakeServiceManager(state);

    Assert.Equal(ExitCodes.Done, Execute(command, services));
    Assert.Equal(calls, string.Join(",", services.Calls));
    Assert.NotEmpty(_output.ToString());
  }

  [Theory]
  [InlineData(ManagementCommand.Start)]
  [InlineData(ManagementCommand.Stop)]
  [InlineData(ManagementCommand.Restart)]
  internal void AServiceThatIsNotInstalled_CannotBeControlled(ManagementCommand command)
  {
    Assert.Equal(ExitCodes.Failed, Execute(command, new FakeServiceManager()));
    Assert.Contains("--install", _error.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(ManagementCommand.Install, ServiceState.NotInstalled)]
  [InlineData(ManagementCommand.Install, ServiceState.Running)]
  [InlineData(ManagementCommand.Uninstall, ServiceState.Running)]
  [InlineData(ManagementCommand.Start, ServiceState.Stopped)]
  [InlineData(ManagementCommand.Stop, ServiceState.Running)]
  [InlineData(ManagementCommand.Restart, ServiceState.Running)]
  internal void WithoutAdministratorRights_TheWholeCommandLineIsRepeatedWithThem(ManagementCommand command, ServiceState state)
  {
    var services = new FakeServiceManager(state) { HasAdministratorRights = false };

    Assert.Equal(7, Execute(command, services));
    Assert.Equal([$"ask {ManagementCommandLine.FlagOf(command)}|--all"], services.Calls);
    Assert.Contains("said by the approved copy", _output.ToString(), StringComparison.Ordinal);
  }

  // A prompt that leads to nothing teaches people to approve without reading.
  [Theory]
  [InlineData(ManagementCommand.Status, ServiceState.Running)]
  [InlineData(ManagementCommand.Uninstall, ServiceState.NotInstalled)]
  [InlineData(ManagementCommand.Start, ServiceState.Running)]
  [InlineData(ManagementCommand.Start, ServiceState.NotInstalled)]
  [InlineData(ManagementCommand.Stop, ServiceState.Stopped)]
  internal void WhenNothingWouldChange_NobodyIsAsked(ManagementCommand command, ServiceState state)
  {
    var services = new FakeServiceManager(state) { HasAdministratorRights = false };

    Execute(command, services);

    Assert.Empty(services.Calls);
  }

  [Fact]
  public void ADeclinedPrompt_IsExplained()
  {
    var services = new FakeServiceManager(ServiceState.Running) { HasAdministratorRights = false, Refusal = new("They were not approved.") };

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Stop, services));
    Assert.Contains("--stop needs administrator rights. They were not approved.", _error.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("example.exe", false)]
  [InlineData("dotnet.exe", true)]
  public void WhenAskingMakesNoSense_TheTerminalIsSuggested(string programPath, bool canAsk)
  {
    var services = new FakeServiceManager(ServiceState.Running) { HasAdministratorRights = false };

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Stop, services, programPath, canAsk));
    Assert.Empty(services.Calls);
    Assert.Contains("Open a terminal as administrator", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void AnUnsupportedSystem_IsExplained()
  {
    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Status, services: null));
    Assert.Contains("not supported on this system yet", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void InstallingAnInstance_GivesItItsOwnName_AndTellsTheServiceWhichOneItIs()
  {
    var services = new FakeServiceManager();

    Assert.Equal(ExitCodes.Done, ExecuteWithInstances(ManagementCommand.Install, "test", services, "--port", "5080"));
    Assert.Equal(["create example$test (Example service (test)) [--instance|test|--port|5080]", "start"], services.Calls);
  }

  [Fact]
  public void Status_AlsoListsTheInstances_InOrder()
  {
    var services = new FakeServiceManager { Others = { ("example$test", ServiceState.Running), ("example$debug", ServiceState.Stopped), ("example2", ServiceState.Running) } };

    Assert.Equal(ExitCodes.Done, ExecuteWithInstances(ManagementCommand.Status, null, services));
    Assert.Equal(["example is not installed.", "example$debug is installed: stopped.", "example$test is installed: running."], Lines(_output));
  }

  [Fact]
  public void StatusOfOneInstance_ListsNoOthers()
  {
    var services = new FakeServiceManager(ServiceState.Running) { Others = { ("example$debug", ServiceState.Running) } };

    Assert.Equal(ExitCodes.Done, ExecuteWithInstances(ManagementCommand.Status, "test", services));
    Assert.Equal(["example$test is installed: running."], Lines(_output));
  }

  [Theory]
  [InlineData(ServiceState.Running)]
  [InlineData(ServiceState.NotInstalled)]
  internal void UninstallingTheMainService_NamesTheInstancesThatAreLeft(ServiceState state)
  {
    var services = new FakeServiceManager(state) { Others = { ("example$test", ServiceState.Running) } };

    Assert.Equal(ExitCodes.Done, ExecuteWithInstances(ManagementCommand.Uninstall, null, services));
    Assert.Contains("Still installed: example$test.", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void AnInstanceThatIsNotInstalled_IsExplainedWithTheRightFlags()
  {
    Assert.Equal(ExitCodes.Failed, ExecuteWithInstances(ManagementCommand.Start, "test", new FakeServiceManager()));
    Assert.Contains("Use --install --instance test first.", _error.ToString(), StringComparison.Ordinal);
  }

  private static string[] Lines(StringWriter writer) =>
    writer.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
}
