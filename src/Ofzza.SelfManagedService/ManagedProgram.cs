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
  public Func<SetupContext, IReadOnlyList<string>?>? BeforeInstall { get; private init; }
  public Action<SetupContext>? AfterInstall { get; private init; }
  public Func<SetupContext, IReadOnlyList<string>?>? BeforeUninstall { get; private init; }
  public Action<SetupContext>? AfterUninstall { get; private init; }

  /// <summary>Whether the program has names for its services, so that <c>--service</c> can choose one.</summary>
  public bool HasSeveral { get; private init; }

  public required IReadOnlyList<ManagedService> Services { get; init; }

  /// <summary>What the names of its services start with, when it has several.</summary>
  public string ServicePrefix => Name + ServiceSeparator;

  public static ManagedProgram From(ServiceDefinition definition, Action<HostApplicationBuilder, string?> configure)
  {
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

  private static ManagedService FromService(ProgramDefinition program, ProgramService service)
  {
    ArgumentNullException.ThrowIfNull(service.Configure);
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
internal sealed record ManagedService(string? Key, ServiceDefinition Definition, Action<HostApplicationBuilder, string?> Configure);
