using Microsoft.Extensions.Hosting;

namespace Ofzza.SelfManagedService;

/// <summary>A program with several services, which are installed from the same files.</summary>
public sealed record ProgramDefinition
{
  /// <summary>
  /// The unique name of the program. The system knows the service <c>watcher</c> of the program <c>example</c> as
  /// <c>example.watcher</c>. It must not change between versions, and cannot contain <c>$</c>.
  /// </summary>
  public required string Name { get; init; }

  /// <summary>The name shown to people, or <see langword="null"/> to show <see cref="Name"/>.</summary>
  public string? DisplayName { get; init; }

  /// <summary>One or two sentences on what the program does.</summary>
  public string? Description { get; init; }

  /// <inheritdoc cref="ServiceDefinition.ArgumentsHelp"/>
  public string? ArgumentsHelp { get; init; }

  /// <inheritdoc cref="ServiceDefinition.AllowInstances"/>
  public bool AllowInstances { get; init; }

  /// <summary>
  /// Whether <c>--install</c> and <c>--uninstall</c> can be limited to one service with
  /// <c>--service &lt;name&gt;</c>. Keep it off when the services are useless without each other.
  /// </summary>
  public bool AllowSeparateInstall { get; init; }

  /// <inheritdoc cref="ServiceDefinition.BeforeInstall"/>
  public Func<SetupContext, Task<IReadOnlyList<string>?>>? BeforeInstall { get; init; }

  /// <inheritdoc cref="ServiceDefinition.AfterInstall"/>
  public Func<SetupContext, Task>? AfterInstall { get; init; }

  /// <inheritdoc cref="ServiceDefinition.BeforeUninstall"/>
  public Func<SetupContext, Task<IReadOnlyList<string>?>>? BeforeUninstall { get; init; }

  /// <inheritdoc cref="ServiceDefinition.AfterUninstall"/>
  public Func<SetupContext, Task>? AfterUninstall { get; init; }

  /// <summary>The services, in the order in which they start. They stop in reverse.</summary>
  public required IReadOnlyList<ProgramService> Services { get; init; }
}

/// <summary>One of the services of a program.</summary>
public sealed record ProgramService
{
  /// <summary>
  /// What <c>--service</c> calls it: 1 to 32 letters, digits, <c>-</c> or <c>_</c>, starting with a letter or
  /// digit. It must not change between versions.
  /// </summary>
  public required string Name { get; init; }

  /// <summary>The name shown to people, or <see langword="null"/> to make one from the names of the program and the service.</summary>
  public string? DisplayName { get; init; }

  /// <summary>One or two sentences on what the service does.</summary>
  public string? Description { get; init; }

  /// <inheritdoc cref="ServiceDefinition.Account"/>
  public required ServiceAccount Account { get; init; }

  /// <inheritdoc cref="ServiceDefinition.AllowRunningNextToService"/>
  public bool AllowRunningNextToService { get; init; }

  /// <summary>
  /// Adds the work of the service, usually with <c>AddHostedService</c>. Also gets the name of the instance in
  /// lower case, or <see langword="null"/> for the main one. Not called for a management flag.
  /// </summary>
  public required Action<HostApplicationBuilder, string?> Configure { get; init; }
}
