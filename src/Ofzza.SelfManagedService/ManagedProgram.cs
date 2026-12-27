using System.Runtime.CompilerServices;
using Microsoft.Extensions.Hosting;

namespace Ofzza.SelfManagedService;

/// <summary>What the rest of the library works with, for programs with one service and with several.</summary>
internal sealed record ManagedProgram
{
  /// <summary>Between the names of the program and its service. Service names cannot contain it.</summary>
  private const char ServiceSeparator = '.';

  private ManagedProgram()
  {
  }

  public required string Name { get; init; }
  public string? DisplayName { get; private init; }
  public string? Description { get; private init; }
  public string? ArgumentsHelp { get; private init; }
  public bool AllowInstances { get; private init; }
  public bool AllowSeparateInstall { get; private init; }
  public Func<SetupContext, Task<IReadOnlyList<string>?>>? BeforeInstall { get; private init; }
  public Func<SetupContext, Task>? AfterInstall { get; private init; }
  public Func<SetupContext, Task<IReadOnlyList<string>?>>? BeforeUninstall { get; private init; }
  public Func<SetupContext, Task>? AfterUninstall { get; private init; }

  /// <summary>Whether the program has names for its services, so that <c>--service</c> can choose one.</summary>
  public bool HasSeveral { get; private init; }

  public required IReadOnlyList<ManagedService> Services { get; init; }

  /// <summary>What the names of its services start with, when it has several.</summary>
  public string ServicePrefix => Name + ServiceSeparator;

  public static ManagedProgram From(ServiceDefinition definition, Action<HostApplicationBuilder, ServiceContext> configure)
  {
    RefuseAsync(configure);
    definition.Validate();
    return new()
    {
      Name = definition.Name,
      DisplayName = definition.DisplayName,
      Description = definition.Description,
      ArgumentsHelp = definition.ArgumentsHelp,
      AllowInstances = definition.AllowInstances,
      BeforeInstall = definition.BeforeInstall,
      AfterInstall = definition.AfterInstall,
      BeforeUninstall = definition.BeforeUninstall,
      AfterUninstall = definition.AfterUninstall,
      Services = [new(null, definition, configure)],
    };
  }

  public static ManagedProgram From(ProgramDefinition definition)
  {
    ArgumentNullException.ThrowIfNull(definition.Services);
    if (!ServiceDefinition.IsFolderName(definition.Name))
    {
      throw new ArgumentException($"The name of a program has to work as the name of a folder, without '$': '{definition.Name}'.");
    }
    var services = definition.Services.Select(s => FromService(definition, s)).ToList();
    if (services.Count == 0 || services.DistinctBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Count() != services.Count)
    {
      throw new ArgumentException("A program needs at least one service, and every service a name of its own.");
    }
    return new()
    {
      Name = definition.Name,
      DisplayName = definition.DisplayName,
      Description = definition.Description,
      ArgumentsHelp = definition.ArgumentsHelp,
      AllowInstances = definition.AllowInstances,
      BeforeInstall = definition.BeforeInstall,
      AfterInstall = definition.AfterInstall,
      BeforeUninstall = definition.BeforeUninstall,
      AfterUninstall = definition.AfterUninstall,
      AllowSeparateInstall = definition.AllowSeparateInstall,
      HasSeveral = true,
      Services = services,
    };
  }

  /// <summary>
  /// An <c>async</c> lambda also fits where nothing waits for it. The work would then start before it is set up,
  /// and errors would get lost.
  /// </summary>
  public static void RefuseAsync(Delegate configure)
  {
    if (configure.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
    {
      throw new ArgumentException("Setting up the work of a service cannot be async, as nothing waits for it. Do it in the service itself, such as in ExecuteAsync.");
    }
  }

  private static ManagedService FromService(ProgramDefinition program, ProgramService service)
  {
    ArgumentNullException.ThrowIfNull(service.Configure);
    RefuseAsync(service.Configure);
    if (!ServiceDefinition.IsInstanceName(service.Name))
    {
      throw new ArgumentException($"The name of a service needs 1 to {ServiceDefinition.MaxInstanceLength} letters, digits, '-' or '_', and starts with a letter or digit: '{service.Name}'.");
    }
    var definition = new ServiceDefinition
    {
      Name = program.Name + ServiceSeparator + service.Name,
      DisplayName = service.DisplayName ?? $"{program.DisplayName ?? program.Name}: {service.Name}",
      Description = service.Description ?? program.Description,
      Account = service.Account,
      AllowInstances = program.AllowInstances,
      AllowRunningNextToService = service.AllowRunningNextToService,
    };
    definition.Validate();
    return new(service.Name, definition, service.Configure);
  }
}

/// <param name="Key">What <c>--service</c> calls it, or <see langword="null"/> for the only service of a program.</param>
/// <param name="Definition">How the system knows it, without an instance.</param>
/// <param name="Configure">Adds its work.</param>
internal sealed record ManagedService(string? Key, ServiceDefinition Definition, Action<HostApplicationBuilder, ServiceContext> Configure);
