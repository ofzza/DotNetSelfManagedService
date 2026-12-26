using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ofzza.SelfManagedService;

/// <summary>
/// Runs a program as a service or from the command line, and lets it manage itself as a service through
/// <c>--install</c>, <c>--uninstall</c>, <c>--start</c>, <c>--stop</c>, <c>--restart</c> and <c>--status</c>.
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
  public static Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, CancellationToken cancellationToken = default) =>
    RunAsync(args, definition, configure, ProgramEnvironment.Current(), cancellationToken);

  internal static async Task<int> RunAsync(string[] args, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentNullException.ThrowIfNull(definition);
    ArgumentNullException.ThrowIfNull(configure);
    definition.Validate();

    var line = ManagementCommandLine.Parse(args, definition.AllowInstances, environment.AllowSlash);
    if (line.Error is { } error)
    {
      environment.Error.WriteLine(error);
      return ExitCodes.WrongUse;
    }
    return line.Command is { } command
      ? new ServiceCommands(definition, line.Instance, environment).Execute(command, line.ProgramArguments)
      : await RunWorkAsync(line, definition.ForInstance(line.Instance), configure, environment, cancellationToken);
  }

  private static async Task<int> RunWorkAsync(ManagementCommandLine line, ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure, ProgramEnvironment environment, CancellationToken cancellationToken)
  {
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
    await host.StartAsync(cancellationToken);
    await host.WaitForShutdownAsync(cancellationToken);

    // The host logs a failed worker and stops as if nothing was wrong, so the exit code has to be found here.
    var failed = host.Services.GetServices<IHostedService>().OfType<BackgroundService>().Any(s => s.ExecuteTask is { IsFaulted: true });
    if (failed)
    {
      environment.Error.WriteLine($"{definition.Name} stopped because of an error.");
    }
    return failed ? ExitCodes.Failed : ExitCodes.Done;
  }
}
