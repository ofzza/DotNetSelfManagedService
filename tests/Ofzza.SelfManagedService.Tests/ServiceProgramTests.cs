using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ofzza.SelfManagedService.Tests;

public sealed class ServiceProgramTests
{
  private static readonly ServiceDefinition Definition = new() { Name = "example", Account = ServiceAccount.Limited };

  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();

  private Task<int> Run(string[] args, Action<HostApplicationBuilder> configure, IServiceManager? services = null) =>
    Run(args, Definition, (builder, _) => configure(builder), services);

  private Task<int> Run(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, IServiceManager? services = null) =>
    ServiceProgram.RunAsync(args, ManagedProgram.From(definition, (builder, instance) =>
    {
      builder.Logging.ClearProviders();
      configure(builder, instance);
    }), new() { Services = services, ProgramPath = "example.exe", AllowSlash = true, WatchInterval = TimeSpan.FromMilliseconds(20), Output = _output, Error = _error }, TestContext.Current.CancellationToken);

  [Fact]
  public async Task WithoutAManagementFlag_TheWorkRunsWithTheProgramsArguments()
  {
    string? seen = null;

    var exitCode = await Run(["--data", "D:\\Data"], builder => builder.Services.AddHostedService(services => new Work(services, configuration => seen = configuration["data"])));

    Assert.Equal(ExitCodes.Done, exitCode);
    Assert.Equal("D:\\Data", seen);
  }

  // The host itself only logs the error and stops, which would look like success to a script.
  [Fact]
  public async Task WorkThatFails_GivesAFailingExitCode()
  {
    var exitCode = await Run([], builder => builder.Services.AddHostedService(services => new Work(services, _ => throw new InvalidOperationException("broken"))));

    Assert.Equal(ExitCodes.Failed, exitCode);
    Assert.Contains("stopped because of an error", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task AManagementFlag_NeverStartsTheWork()
  {
    var services = new FakeServiceManager(ServiceState.Running);

    var exitCode = await Run(["--stop"], _ => Assert.Fail("The work was set up."), services);

    Assert.Equal(ExitCodes.Done, exitCode);
    Assert.Equal(["stop"], services.Calls);
  }

  [Theory]
  [InlineData("test", "--instance", "test", "--data", "D:\\Data")]
  [InlineData(null, "--data", "D:\\Data")]
  public async Task TheWork_KnowsItsInstance(string? expected, params string[] args)
  {
    string? instance = "not set up";
    string? data = null;

    var exitCode = await Run(args, Definition with { AllowInstances = true }, (builder, name) =>
    {
      instance = name;
      builder.Services.AddHostedService(services => new Work(services, configuration => data = configuration["data"]));
    });

    Assert.Equal(ExitCodes.Done, exitCode);
    Assert.Equal(expected, instance);
    Assert.Equal("D:\\Data", data);
  }

  [Fact]
  public async Task FlagsThatMakeNoSenseTogether_DoNothing()
  {
    var services = new FakeServiceManager(ServiceState.Running);

    var exitCode = await Run(["--stop", "--start"], _ => Assert.Fail("The work was set up."), services);

    Assert.Equal(ExitCodes.WrongUse, exitCode);
    Assert.Empty(services.Calls);
  }

  [Theory]
  [InlineData("")]
  [InlineData("a/b")]
  [InlineData("a\\b")]
  [InlineData("a$b")]
  public async Task AServiceNameTheSystemWouldRefuse_IsRefusedUpFront(string name) =>
    await Assert.ThrowsAsync<ArgumentException>(() => ServiceProgram.RunAsync([], new() { Name = name, Account = ServiceAccount.Limited }, (HostApplicationBuilder _) => { }, TestContext.Current.CancellationToken));

  [Theory]
  [InlineData(ServiceState.Running)]
  [InlineData(ServiceState.Starting)]
  internal async Task ByHand_TheProgramIsRefused_WhileItsServiceRuns(ServiceState state)
  {
    var exitCode = await Run([], _ => Assert.Fail("The work was set up."), new FakeServiceManager(state));

    Assert.Equal(ExitCodes.Failed, exitCode);
    Assert.Contains("already runs as a service", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task ByHand_TheProgramRunsNextToItsService_WhenTheAuthorAllowsIt()
  {
    var ran = false;

    var exitCode = await Run([], Definition with { AllowRunningNextToService = true },
      (builder, _) => builder.Services.AddHostedService(services => new Work(services, _ => ran = true)), new FakeServiceManager(ServiceState.Running));

    Assert.Equal(ExitCodes.Done, exitCode);
    Assert.True(ran);
  }

  [Fact]
  public async Task ByHand_TheProgramEnds_WhenItsServiceStarts()
  {
    var services = new FakeServiceManager(ServiceState.Stopped);

    var exitCode = await Run([], builder => builder.Services.AddHostedService(_ => new EndlessWork(() => services.State = ServiceState.Running)), services)
      .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

    Assert.Equal(ExitCodes.Done, exitCode);
    Assert.Contains("this copy ends", _output.ToString(), StringComparison.Ordinal);
  }

  private sealed class EndlessWork(Action begin) : BackgroundService
  {
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
      begin();
      return Task.Delay(Timeout.Infinite, stoppingToken);
    }
  }

  /// <summary>Does one thing, then ends the program.</summary>
  private sealed class Work(IServiceProvider services, Action<IConfiguration> action) : BackgroundService
  {
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
      action(services.GetRequiredService<IConfiguration>());
      services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
      return Task.CompletedTask;
    }
  }
}
