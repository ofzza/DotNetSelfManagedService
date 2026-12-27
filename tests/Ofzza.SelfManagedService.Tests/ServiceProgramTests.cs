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

  private int _ownExitCode;

  private Task<int> Run(string[] args, Action<HostApplicationBuilder, ServiceContext> configure, CancellationToken cancellationToken) =>
    Run(args, Definition, configure, null, cancellationToken);

  private Task<int> Run(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, ServiceContext> configure, IServiceManager? services = null, CancellationToken? cancellationToken = null) =>
    ServiceProgram.RunAsync(args, ManagedProgram.From(definition, (builder, instance) =>
    {
      builder.Logging.ClearProviders();
      configure(builder, instance);
    }), new() { Services = services, ProgramPath = "example.exe", AllowSlash = true, WatchInterval = TimeSpan.FromMilliseconds(20), ExitCode = () => _ownExitCode, Output = _output, Error = _error }, cancellationToken ?? TestContext.Current.CancellationToken);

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

  // A request that timed out ends the work in the same way as stopping it, but nobody had asked for that.
  [Fact]
  public async Task WorkThatIsCancelledByItself_HasFailed()
  {
    var exitCode = await Run([], builder => builder.Services.AddHostedService(_ => new AnyWork(async _ =>
    {
      await Task.Yield();
      throw new TaskCanceledException("The request timed out.");
    })));

    Assert.Equal(ExitCodes.Failed, exitCode);
  }

  // It is stopped anyway, and must not be started again because of how it ends.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task WorkThatFails_AfterItWasAskedToStop_HasNotFailed(bool isCancelled)
  {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    var run = Run([], (builder, _) => builder.Services.AddHostedService(_ => new AnyWork(async stopping =>
    {
      stop.CancelAfter(20);
      try
      {
        await Task.Delay(Timeout.Infinite, stopping);
      }
      catch (OperationCanceledException) when (!isCancelled)
      {
        throw new InvalidOperationException("broken while stopping");
      }
    })), stop.Token);

    Assert.Equal(ExitCodes.Done, await run);
    Assert.Empty(_error.ToString());
  }

  // Such work is told at the same moment as the library, which has to look before the work has ended.
  [Fact]
  public async Task WorkThatWatchesTheEndOfTheProgramItself_HasNotFailed()
  {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    var run = Run([], (builder, _) => builder.Services.AddHostedService(services => new AnyWork(async _ =>
    {
      stop.CancelAfter(50);
      await Task.Delay(Timeout.Infinite, services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
    })), stop.Token);

    Assert.Equal(ExitCodes.Done, await run);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task WhatFailsBeforeTheWorkBegins_IsReportedInOneLine(bool whileSettingUp)
  {
    var exitCode = await Run([], builder =>
    {
      if (whileSettingUp)
      {
        throw new InvalidOperationException("no folder");
      }
      builder.Services.AddHostedService(_ => new CannotStart());
    });

    Assert.Equal(ExitCodes.Failed, exitCode);
    Assert.Equal($"example could not start: {(whileSettingUp ? "no folder" : "already in use")}\n", _error.ToString().ReplaceLineEndings("\n"));
  }

  [Fact]
  public async Task AnExitCodeThatTheProgramHasSet_CountsAsFailure()
  {
    _ownExitCode = 7;

    Assert.Equal(ExitCodes.Failed, await Run([], builder => builder.Services.AddHostedService(services => new Work(services, _ => { }))));
  }

  // The author has said that such an error does not matter.
  [Fact]
  public async Task WorkWhoseErrorsAreIgnored_HasNotFailed()
  {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

    var exitCode = await Run([], (builder, _) =>
    {
      builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
      builder.Services.AddHostedService(_ => new AnyWork(_ =>
      {
        stop.CancelAfter(50);
        throw new InvalidOperationException("broken");
      }));
    }, stop.Token);

    Assert.Equal(ExitCodes.Done, exitCode);
  }

  [Fact]
  public async Task SettingUpTheWork_CannotBeAsync()
  {
    // The program would otherwise run on, as it has work to do.
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    stop.CancelAfter(TimeSpan.FromSeconds(5));
    var token = stop.Token;
    await Assert.ThrowsAsync<ArgumentException>(() => ServiceProgram.RunAsync([], Definition, async (HostApplicationBuilder _) => await Task.Yield(), token));
    await Assert.ThrowsAsync<ArgumentException>(() => ServiceProgram.RunAsync([], Definition, async (_, _) => await Task.Yield(), token));
    await Assert.ThrowsAsync<ArgumentException>(() => ServiceProgram.RunAsync([], new()
    {
      Name = "example",
      Services = [new() { Name = "watcher", Account = ServiceAccount.Limited, Configure = async (_, _) => await Task.Yield() }],
    }, token));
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

    var exitCode = await Run(args, Definition with { AllowInstances = true }, (builder, service) =>
    {
      instance = service.Instance;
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
  [InlineData("..")]
  [InlineData("a:b")]
  [InlineData("a.")]
  [InlineData(" a")]
  [InlineData("nul.a")]
  [InlineData("COM1")]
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

  private sealed class AnyWork(Func<CancellationToken, Task> work) : BackgroundService
  {
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => work(stoppingToken);
  }

  private sealed class CannotStart : IHostedService
  {
    public Task StartAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("already in use");
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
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
