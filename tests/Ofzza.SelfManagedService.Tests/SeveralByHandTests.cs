using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>Running several services by hand, in one window.</summary>
public sealed class SeveralByHandTests
{
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly List<string> _events = [];

  private void Note(string text)
  {
    lock (_events)
    {
      _events.Add(text);
    }
  }

  private bool HasHappened(string text)
  {
    lock (_events)
    {
      return _events.Contains(text);
    }
  }

  private ProgramService Service(string name, Func<IServiceProvider, CancellationToken, Task> work, bool nextToService = false) => new()
  {
    Name = name,
    Account = ServiceAccount.Limited,
    AllowRunningNextToService = nextToService,
    Configure = (builder, instance) =>
    {
      builder.Logging.ClearProviders();
      builder.Services.AddHostedService(services => new Work(services, () => Note($"start {name} {builder.Configuration["port"]} {instance}"), () => Note($"stop {name}"), work));
    },
  };

  private Task<int> Run(string[] args, CancellationToken cancellationToken, IServiceManager? services, params ProgramService[] works) =>
    ServiceProgram.RunAsync(args, ManagedProgram.From(new ProgramDefinition { Name = "example", AllowInstances = true, Services = works }),
      new() { Services = services, WatchInterval = TimeSpan.FromMilliseconds(20), Output = _output, Error = _error }, cancellationToken);

  private static Task Forever(IServiceProvider services, CancellationToken stopping) => Task.Delay(Timeout.Infinite, stopping);

  private static Task End(IServiceProvider services, CancellationToken stopping)
  {
    services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
    return Task.CompletedTask;
  }

  [Fact]
  public async Task AllRunWithTheSameArguments_AndStopInReverse()
  {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

    var run = Run(["--port", "80", "--instance", "test"], stop.Token, null, Service("web", Forever), Service("jobs", Forever));
    while (!_output.ToString().Contains("are running", StringComparison.Ordinal))
    {
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }
    await stop.CancelAsync();

    Assert.Equal(ExitCodes.Done, await run);
    Assert.Equal(["start web 80 test", "start jobs 80 test", "stop jobs", "stop web"], _events);
  }

  [Fact]
  public async Task OnlyTheChosenOne_Runs()
  {
    Assert.Equal(ExitCodes.Done, await Run(["--service", "jobs"], TestContext.Current.CancellationToken, null, Service("web", Forever), Service("jobs", End)));
    Assert.Equal(["start jobs  ", "stop jobs"], _events);
  }

  [Fact]
  public async Task WhenOneFails_AllStop_AndTheExitCodeShowsIt()
  {
    Assert.Equal(ExitCodes.Failed, await Run([], TestContext.Current.CancellationToken, null,
      Service("web", Forever), Service("jobs", async (_, stopping) =>
      {
        await Task.Delay(20, stopping);
        throw new InvalidOperationException("broken");
      })));

    Assert.Contains("stop web", _events);
    Assert.Contains("example.jobs stopped because of an error.", _error.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("example.web stopped", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task WhenOneIsDone_TheOthersGoOn()
  {
    var exitCode = await Run([], TestContext.Current.CancellationToken, null, Service("web", End), Service("jobs", async (services, stopping) =>
    {
      while (!HasHappened("stop web"))
      {
        await Task.Delay(10, stopping);
      }
      Note("jobs goes on");
      await End(services, stopping);
    }));

    Assert.Equal(ExitCodes.Done, exitCode);
    Assert.Contains("jobs goes on", _events);
  }

  [Fact]
  public async Task WhileOneRunsAsAService_ItCannotRunByHand_ButTheOtherCan()
  {
    var services = new FakeServices { InstallRoot = "/programs" };
    services.Add("example.web", "/programs/example/example.exe");
    var token = TestContext.Current.CancellationToken;

    Assert.Equal(ExitCodes.Failed, await Run([], token, services, Service("web", End), Service("jobs", End)));
    Assert.Contains("--stop --service web", _error.ToString(), StringComparison.Ordinal);
    Assert.Empty(_events);

    Assert.Equal(ExitCodes.Done, await Run(["--service", "jobs"], token, services, Service("web", End), Service("jobs", End)));
    Assert.Equal(ExitCodes.Done, await Run([], token, services, Service("web", End, nextToService: true), Service("jobs", End)));
  }

  private sealed class Work(IServiceProvider services, Action started, Action stopped, Func<IServiceProvider, CancellationToken, Task> work) : BackgroundService
  {
    public override Task StartAsync(CancellationToken cancellationToken)
    {
      started();
      return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
      await base.StopAsync(cancellationToken);
      stopped();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
      await Task.Yield();
      await work(services, stoppingToken);
    }
  }
}
