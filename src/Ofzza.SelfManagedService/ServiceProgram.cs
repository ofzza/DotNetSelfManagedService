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
  public static async Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(args);
    var (arguments, environment) = ApprovedCopy.Connect(args, ProgramEnvironment.Current());
    try
    {
      return await RunAsync(arguments, definition, configure, environment, cancellationToken);
    }
    finally
    {
      // A program may have written an unfinished line from one of its callbacks.
      environment.Output.Flush();
      environment.Error.Flush();
    }
  }

  internal static async Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentNullException.ThrowIfNull(definition);
    ArgumentNullException.ThrowIfNull(configure);
    definition.Validate();

    var line = ManagementCommandLine.Parse(args, definition.AllowInstances, environment.AllowSlash, definition.Account.AfterUninstall is not null);
    if (line.Error is { } error)
    {
      environment.Error.WriteLine($"{error} See {ManagementCommandLine.FlagOf(ManagementCommand.Help)}.");
      return ExitCodes.WrongUse;
    }
    if (line.Command == ManagementCommand.Help)
    {
      HelpText.Write(definition, environment);
      return ExitCodes.Done;
    }
    return line.Command is { } command
      ? new ServiceCommands(definition, line.Instance, environment).Execute(command, line.ProgramArguments, args)
      : await RunWorkAsync(line, definition.ForInstance(line.Instance), configure, environment, cancellationToken);
  }

  private static async Task<int> RunWorkAsync(ManagementCommandLine line, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    var byHandOnly = !environment.IsService && !definition.AllowRunningNextToService;
    if (byHandOnly && ServiceRuns(definition.Name, environment))
    {
      environment.Error.WriteLine($"{definition.Name} already runs as a service. Stop it first with --stop{(line.Instance is null ? "" : $" {ManagementCommandLine.InstanceFlag} {line.Instance}")}, to run it by hand.");
      return ExitCodes.Failed;
    }

    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
      Args = [.. line.ProgramArguments],
      // A service starts in the system's own folder. Using the program's folder both ways means that
      // appsettings.json is found, and that running by hand behaves the same as the service.
      ContentRootPath = AppContext.BaseDirectory,
    });
    // Does nothing unless the system started the program as a service.
    builder.Services.AddWindowsService(options => options.ServiceName = definition.Name);
    configure(builder, line.Instance);

    using var host = builder.Build();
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
    if (byHandOnly)
    {
      _ = EndWhenServiceStartsAsync(definition.Name, environment, lifetime);
    }
    await host.WaitForShutdownAsync(cancellationToken);

    var failed = HasFailed(host);
    if (failed)
    {
      environment.Error.WriteLine($"{definition.Name} stopped because of an error.");
    }
    return failed ? ExitCodes.Failed : ExitCodes.Done;
  }

  /// <summary>The host logs a failed worker and stops as if nothing was wrong, so it has to be found here.</summary>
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
