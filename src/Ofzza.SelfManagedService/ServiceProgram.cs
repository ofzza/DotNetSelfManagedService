using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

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
    ManagedProgram.RefuseAsync(configure);
    return RunAsync(args, definition, (builder, _) => configure(builder), cancellationToken);
  }

  /// <summary>
  /// The same, for a program that needs to know which instance it is, or where to keep files.
  /// <paramref name="configure"/> also gets those.
  /// </summary>
  /// <inheritdoc cref="RunAsync(string[], ServiceDefinition, Action{HostApplicationBuilder}, CancellationToken)"/>
  public static Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, ServiceContext> configure, CancellationToken cancellationToken = default)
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
      ? new ServiceCommands(program, line.Instance, line.Service, environment).Execute(command, line.ProgramArguments, args, line.Purge)
      : await RunWorkAsync(line, program, environment, cancellationToken);
  }

  private static async Task<int> RunWorkAsync(ManagementCommandLine line, ManagedProgram program, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    var context = FindContext(program, line, environment);
    List<Work> works = [.. program.Services
      .Where(s => line.Service is null || s.Key == line.Service)
      .Select(s => new Work(s, s.Definition.ForInstance(line.Instance), line, context, environment))];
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

  /// <summary>
  /// A service works in its own directory from here on. Without it, the program must not start, as it would keep
  /// its files somewhere else and not find its settings.
  /// </summary>
  private static ServiceContext FindContext(ManagedProgram program, ManagementCommandLine line, ProgramEnvironment environment)
  {
    var directories = environment.Services is { } services ? new ServiceDirectories(program.Name, line.Instance, services.Directories) : null;
    if (environment.IsService)
    {
      var own = directories?.FindBoth()
        ?? throw new InvalidOperationException($"The directories that {program.Name} works in are missing. Use --install{(line.Instance is null ? "" : $" {ManagementCommandLine.InstanceFlag} {line.Instance}")} to create them again.");
      environment.EnterDirectory(own.WorkingDirectory);
      return new() { Instance = line.Instance, WorkingDirectory = own.WorkingDirectory, SharedDirectory = own.SharedDirectory, Installed = own };
    }
    var current = Directory.GetCurrentDirectory();
    return new() { Instance = line.Instance, WorkingDirectory = current, SharedDirectory = current, Installed = FindInstalled() };

    InstalledDirectories? FindInstalled()
    {
      try
      {
        return program.Services.Any(s => environment.Services?.GetState(s.Definition.ForInstance(line.Instance).Name) is not (null or ServiceState.NotInstalled))
          ? directories?.FindBoth()
          : null;
      }
      // Not knowing is no reason to refuse to run.
      catch (Exception e) when (e is ServiceManagerException || InstalledFiles.IsFileProblem(e))
      {
        return null;
      }
    }
  }

  /// <summary>One service that runs in this program.</summary>
  private sealed record Work(ManagedService Service, ServiceDefinition Definition, ManagementCommandLine Line, ServiceContext Context, ProgramEnvironment Environment)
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
      if (OperatingSystem.IsWindows() && Environment.IsService)
      {
        builder.Services.AddSingleton<IHostLifetime, WindowsLifetime>();
      }
      Service.Configure(builder, Context);
      return builder;
    }
  }

  private static async Task<int> RunOneAsync(Work work, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    try
    {
      using var host = work.CreateBuilder().Build();
      var outcome = new Outcome(host, environment);
      await outcome.StartAsync(cancellationToken);
      if (work.IsByHandOnly)
      {
        _ = EndWhenServiceStartsAsync(work.Name, environment, outcome.Lifetime);
      }
      await outcome.EndAsync(host.WaitForShutdownAsync(cancellationToken));
      return outcome.HasFailed ? ReportFailure(work, environment) : ExitCodes.Done;
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
      return ExitCodes.Done;
    }
    // As a service, the program has to crash, as Windows only then notices the failure, and logs its details.
    catch (Exception e) when (!environment.IsService)
    {
      return ReportFailedStart(work, e, environment);
    }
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
    var starting = works[0];
    var hosts = new Stack<(IHost Host, Outcome Outcome)>();
    var ends = new List<Task>();
    try
    {
      foreach (var work in works)
      {
        starting = work;
        var builder = work.CreateBuilder();
        builder.Services.AddSingleton<IHostLifetime, NoLifetime>();
        var host = builder.Build();
        var outcome = new Outcome(host, environment);
        hosts.Push((host, outcome));
        await outcome.StartAsync(stop.Token);
        if (work.IsByHandOnly)
        {
          _ = EndWhenServiceStartsAsync(work.Name, environment, outcome.Lifetime);
        }
        ends.Add(WaitForEndAsync(work, host, outcome));
      }
      environment.Output.WriteLine($"{string.Join(", ", works.Select(w => w.Name))} are running. Press Ctrl+C to stop them.");
      await Task.WhenAll(ends).WaitAsync(stop.Token);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
    // The rest only waits, so this one was starting.
    catch (Exception e)
    {
      result = ReportFailedStart(starting, e, environment);
      stop.Cancel();
    }
    finally
    {
      while (hosts.TryPop(out var running))
      {
        using (running.Host)
        {
          await running.Outcome.EndAsync(running.Host.StopAsync(CancellationToken.None));
        }
      }
    }
    return result;

    async Task WaitForEndAsync(Work work, IHost host, Outcome outcome)
    {
      await outcome.IsDecided;
      if (stop.IsCancellationRequested)
      {
        return;
      }
      if (outcome.HasFailed)
      {
        result = ReportFailure(work, environment);
        stop.Cancel();
        return;
      }
      // It has only said that it wants to stop. Stopping it again at the end does no harm.
      await outcome.EndAsync(host.StopAsync(CancellationToken.None));
      environment.Output.WriteLine($"{work.Name} has ended.");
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

  private static int ReportFailedStart(Work work, Exception problem, ProgramEnvironment environment)
  {
    environment.Error.WriteLine($"{work.Name} could not start: {problem.Message}");
    return ExitCodes.Failed;
  }

  /// <summary>
  /// Finds out whether the work of a host has failed, which the host itself only logs. What counts is whether
  /// anybody had asked it to stop by the time its work ended. After that, nothing is a failure any more.
  /// </summary>
  private sealed class Outcome(IHost host, ProgramEnvironment environment)
  {
    public IHostApplicationLifetime Lifetime { get; } = host.Services.GetRequiredService<IHostApplicationLifetime>();
    public bool HasFailed { get; private set; }

    /// <summary>
    /// Done once the program begins to stop and <see cref="HasFailed"/> is known. Waiting for
    /// <see cref="Lifetime"/> itself could be too early, as it tells the last one to register first.
    /// </summary>
    public Task IsDecided => _decided.Task;

    private readonly TaskCompletionSource _decided = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What stops the program from outside.</summary>
    private CancellationToken _stop;

    private bool IsStopping => Lifetime.ApplicationStopping.IsCancellationRequested;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
      _stop = cancellationToken;
      try
      {
        await host.StartAsync(cancellationToken);
      }
      catch (Exception) when (IsStopping)
      {
        // Its work has ended before everything was started.
      }
      // The last one to register is told first, so before work that ends itself when it hears of it.
      Lifetime.ApplicationStopping.Register(Decide);
    }

    /// <summary>
    /// From version 11 of Microsoft.Extensions.Hosting on, stopping a host whose work has failed throws the error
    /// of the work. Before, it looks like success. The host has logged it either way.
    /// </summary>
    public async Task EndAsync(Task stopping)
    {
      try
      {
        await stopping;
      }
      catch (Exception) when (IsStopping)
      {
      }
    }

    private void Decide()
    {
      var lifetime = host.Services.GetService<IHostLifetime>();
      var wasAsked = _stop.IsCancellationRequested || (OperatingSystem.IsWindows() && lifetime is WindowsLifetime { WasAskedToStop: true });
      HasFailed = !wasAsked && (WorkHasFailed() || environment.ExitCode() != 0);
      // Without an exit code, Windows takes failed work for a normal end, and does not start the service again.
      if (HasFailed && OperatingSystem.IsWindows() && lifetime is ServiceBase service)
      {
        service.ExitCode = ExitCodes.Failed;
      }
      _decided.TrySetResult();
    }

    /// <summary>
    /// The host only cancels its work after this, so work that is cancelled already has failed, for example
    /// because a request timed out.
    /// </summary>
    private bool WorkHasFailed() =>
      host.Services.GetRequiredService<IOptions<HostOptions>>().Value.BackgroundServiceExceptionBehavior != BackgroundServiceExceptionBehavior.Ignore
      && host.Services.GetServices<IHostedService>().OfType<BackgroundService>().Any(s => s.ExecuteTask is { IsFaulted: true } or { IsCanceled: true });
  }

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
