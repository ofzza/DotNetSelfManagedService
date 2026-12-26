namespace Ofzza.SelfManagedService;

/// <summary>How a program is known to the system once it is installed as a service.</summary>
public sealed record ServiceDefinition
{
  private const int MaxNameLength = 256;

  /// <summary>The unique name of the service, used by the system's own tools. It must not change between versions.</summary>
  public required string Name { get; init; }

  /// <summary>The name shown to people, or <see langword="null"/> to show <see cref="Name"/>.</summary>
  public string? DisplayName { get; init; }

  /// <summary>One or two sentences on what the service does.</summary>
  public string? Description { get; init; }

  /// <summary>Checked up front, as the system only reports a bad name with a general error.</summary>
  internal void Validate()
  {
    if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength || Name.AsSpan().ContainsAny('/', '\\'))
    {
      throw new ArgumentException($"A service name needs 1 to {MaxNameLength} characters, and no slashes: '{Name}'.");
    }
  }
}
