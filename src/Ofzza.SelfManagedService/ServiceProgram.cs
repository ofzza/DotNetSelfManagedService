using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ofzza.SelfManagedService;

/// <summary>
/// Runs a program as a service or from the command line, and lets it manage itself as a service through
/// <c>--install</c>, <c>--uninstall</c>, <c>--start</c>, <c>--stop</c>, <c>--restart</c> and <c>--status</c>. <c>--help</c>
/// shows what it offers.
/// </summary>
public static class ServiceProgram
{
  /// <summary>
  /// Carries out the management flag in <paramref name="args"/>, or runs the program's work when there is none.
  /// Call it from <c>Main</c>, and return its result as the exit code.
  /// </summary>
  /// <param name="args">The arguments of <c>Main</c>.</param>
  /// <param name="definition">How the program is known to the system as a service.</param>
  /// <param name="configure">Adds the program's work, usually with <c>AddHostedService</c>. Not called for a management flag.</param>
  /// <param name="cancellationToken">Ends the work, in the same way as stopping the service or pressing Ctrl+C.</param>
  /// <returns>0 when it worked, 1 when it failed, and 2 when the flags make no sense together.</returns>
  public static Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder> configure, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(configure);
    return RunAsync(args, definition, (builder, _) => configure(builder), cancellationToken);
  }

  /// <summary>
  /// The same, for a program that allows instances. <paramref name="configure"/> also gets the name of the
  /// instance in lower case, or <see langword="null"/> for the main service, to keep their ports and data apart.
  /// </summary>
  /// <inheritdoc cref="RunAsync(string[], ServiceDefinition, Action{HostApplicationBuilder}, CancellationToken)"/>
  public static Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentNullException.ThrowIfNull(definition);
    ArgumentNullException.ThrowIfNull(configure);
    return RunAsync(args, ManagedProgram.From(definition, configure), cancellationToken);
  }

  /// <summary>
  /// The same, for a program with several services. Without a management flag, all of them run, or only the one
  /// that is chosen with <c>--service &lt;name&gt;</c>.
  /// </summary>
  /// <param name="args">The arguments of <c>Main</c>.</param>
  /// <param name="program">The program and its services.</param>
  /// <param name="cancellationToken">Ends the work, in the same way as stopping the service or pressing Ctrl+C.</param>
  /// <returns>0 when it worked, 1 when it failed, and 2 when the flags make no sense together.</returns>
  public static Task<int> RunAsync(string[] args, ProgramDefinition program, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentNullException.ThrowIfNull(program);
    return RunAsync(args, ManagedProgram.From(program), cancellationToken);
  }

  private static async Task<int> RunAsync(string[] args, ManagedProgram program, CancellationToken cancellationToken)
  {
    var (arguments, environment) = ApprovedCopy.Connect(args, ProgramEnvironment.Current());
    try
    {
      return await RunAsync(arguments, program, environment, cancellationToken);
    }
    finally
    {
      // A program may have written an unfinished line from one of its callbacks.
      environment.Output.Flush();
      environment.Error.Flush();
    }
  }

  internal static async Task<int> RunAsync(string[] args, ManagedProgram program, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    var line = ManagementCommandLine.Parse(args, program, environment.AllowSlash);
    if (line.Error is { } error)
    {
      environment.Error.WriteLine($"{error} See {ManagementCommandLine.FlagOf(ManagementCommand.Help)}.");
      return ExitCodes.WrongUse;
    }
    if (line.Command == ManagementCommand.Help)
    {
      HelpText.Write(program, environment);
      return ExitCodes.Done;
    }
    return line.Command is { } command
      ? new ServiceCommands(program, line.Instance, line.Service, environment).Execute(command, line.ProgramArguments, args)
      : await RunWorkAsync(line, program, environment, cancellationToken);
  }

  private static async Task<int> RunWorkAsync(ManagementCommandLine line, ManagedProgram program, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    List<Work> works = [.. program.Services
      .Where(s => line.Service is null || s.Key == line.Service)
      .Select(s => new Work(s, s.Definition.ForInstance(line.Instance), line, environment))];
    if (works.Find(w => w.IsByHandOnly && ServiceRuns(w.Name, environment)) is { } running)
    {
      var flags = (program.HasSeveral ? $" {ManagementCommandLine.ServiceFlag} {running.Service.Key}" : "")
        + (line.Instance is null ? "" : $" {ManagementCommandLine.InstanceFlag} {line.Instance}");
      environment.Error.WriteLine($"{running.Name} already runs as a service. Stop it first with --stop{flags}, to run it by hand.");
      return ExitCodes.Failed;
    }
    return works is [var only]
      ? await RunOneAsync(only, environment, cancellationToken)
      : await RunSeveralAsync(works, environment, cancellationToken);
  }

  /// <summary>One service that runs in this program.</summary>
  private sealed record Work(ManagedService Service, ServiceDefinition Definition, ManagementCommandLine Line, ProgramEnvironment Environment)
  {
    public string Name => Definition.Name;
    public bool IsByHandOnly => !Environment.IsService && !Definition.AllowRunningNextToService;

    public HostApplicationBuilder CreateBuilder()
    {
      var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
      {
        Args = [.. Line.ProgramArguments],
        // A service starts in the system's own folder. Using the program's folder both ways means that
        // appsettings.json is found, and that running by hand behaves the same as the service.
        ContentRootPath = AppContext.BaseDirectory,
      });
      // Does nothing unless the system started the program as a service.
      builder.Services.AddWindowsService(options => options.ServiceName = Name);
      Service.Configure(builder, Line.Instance);
      return builder;
    }
  }

  private static async Task<int> RunOneAsync(Work work, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    using var host = work.CreateBuilder().Build();
    var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
    lifetime.ApplicationStopping.Register(() =>
    {
      // Without an exit code, Windows takes failed work for a normal end, and does not start the service again.
      if (OperatingSystem.IsWindows() && HasFailed(host) && host.Services.GetService<IHostLifetime>() is ServiceBase service)
      {
        service.ExitCode = ExitCodes.Failed;
      }
    });
    await host.StartAsync(cancellationToken);
    if (work.IsByHandOnly)
    {
      _ = EndWhenServiceStartsAsync(work.Name, environment, lifetime);
    }
    await IgnoreFailedWorkAsync(host, host.WaitForShutdownAsync(cancellationToken));
    return HasFailed(host) ? ReportFailure(work, environment) : ExitCodes.Done;
  }

  /// <summary>
  /// Runs several services by hand. Each has a host of its own, as when Windows runs them, so that their settings
  /// and parts do not mix. When one fails, all stop. One that has nothing left to do ends alone.
  /// </summary>
  private static async Task<int> RunSeveralAsync(IReadOnlyList<Work> works, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    // Normally every host waits for Ctrl+C itself, and they would all stop at once, in no particular order.
    using var interrupted = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
    using var terminated = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
    void Stop(PosixSignalContext context)
    {
      context.Cancel = true;
      stop.Cancel();
    }

    var result = ExitCodes.Done;
    var hosts = new Stack<IHost>();
    var ends = new List<Task>();
    try
    {
      foreach (var work in works)
      {
        var builder = work.CreateBuilder();
        builder.Services.AddSingleton<IHostLifetime, NoLifetime>();
        var host = builder.Build();
        hosts.Push(host);
        await host.StartAsync(stop.Token);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        if (work.IsByHandOnly)
        {
          _ = EndWhenServiceStartsAsync(work.Name, environment, lifetime);
        }
        ends.Add(WaitForEndAsync(work, host, lifetime));
      }
      environment.Output.WriteLine($"{string.Join(", ", works.Select(w => w.Name))} are running. Press Ctrl+C to stop them.");
      await Task.WhenAll(ends).WaitAsync(stop.Token);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
    finally
    {
      while (hosts.TryPop(out var host))
      {
        using (host)
        {
          await IgnoreFailedWorkAsync(host, host.StopAsync(CancellationToken.None));
        }
      }
    }
    return result;

    async Task WaitForEndAsync(Work work, IHost host, IHostApplicationLifetime lifetime)
    {
      var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
      using var registration = lifetime.ApplicationStopping.Register(ended.SetResult);
      await ended.Task;
      if (HasFailed(host))
      {
        result = ReportFailure(work, environment);
        stop.Cancel();
      }
      else if (!stop.IsCancellationRequested)
      {
        // It has only said that it wants to stop. Stopping it again at the end does no harm.
        await host.StopAsync(CancellationToken.None);
      }
    }
  }

  /// <summary>Leaves it to <see cref="RunSeveralAsync"/> when a host stops.</summary>
  private sealed class NoLifetime : IHostLifetime
  {
    public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
  }

  private static int ReportFailure(Work work, ProgramEnvironment environment)
  {
    environment.Error.WriteLine($"{work.Name} stopped because of an error.");
    return ExitCodes.Failed;
  }

  /// <summary>
  /// Up to version 10 of Microsoft.Extensions.Hosting, stopping a host whose work has failed looks like success.
  /// From version 11 on, it throws the error of the work. Both are reported in the same way, by <see cref="HasFailed"/>.
  /// </summary>
  private static async Task IgnoreFailedWorkAsync(IHost host, Task stopping)
  {
    try
    {
      await stopping;
    }
    catch (Exception e) when (e is not OperationCanceledException && HasFailed(host))
    {
    }
  }

  /// <summary>The host has already logged the error of its work, so only the fact is needed here.</summary>
  private static bool HasFailed(IHost host) =>
    host.Services.GetServices<IHostedService>().OfType<BackgroundService>().Any(s => s.ExecuteTask is { IsFaulted: true });

  private static bool ServiceRuns(string name, ProgramEnvironment environment)
  {
    try
    {
      return environment.Services?.GetState(name) is not (null or ServiceState.NotInstalled or ServiceState.Stopped);
    }
    catch (ServiceManagerException)
    {
      // Not knowing is no reason to refuse to run.
      return false;
    }
  }

  /// <summary>
  /// The service never waits for a program that runs by hand, as any user could then keep it from starting. So
  /// it is the program that has to notice the service.
  /// </summary>
  private static async Task EndWhenServiceStartsAsync(string name, ProgramEnvironment environment, IHostApplicationLifetime lifetime)
  {
    using var timer = new PeriodicTimer(environment.WatchInterval);
    try
    {
      while (await timer.WaitForNextTickAsync(lifetime.ApplicationStopping))
      {
        if (ServiceRuns(name, environment))
        {
          environment.Output.WriteLine($"{name} was started as a service, so this copy ends.");
          lifetime.StopApplication();
          return;
        }
      }
    }
    catch (OperationCanceledException)
    {
    }
  }
}
