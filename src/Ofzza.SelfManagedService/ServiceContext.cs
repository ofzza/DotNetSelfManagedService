namespace Ofzza.SelfManagedService;

/// <summary>What a service knows about itself when its work is set up.</summary>
public sealed record ServiceContext
{
  /// <summary>The instance in lower case, or <see langword="null"/> for the main one.</summary>
  public string? Instance { get; init; }

  /// <summary>
  /// Where the services of this instance keep their files. Also the current directory, so a file without a path
  /// ends up here. By hand, it is the directory of the terminal.
  /// </summary>
  public required string WorkingDirectory { get; init; }

  /// <summary>
  /// For files that all instances need, such as common settings. By hand, it is the directory of the terminal.
  /// </summary>
  public required string SharedDirectory { get; init; }

  /// <summary>
  /// The directories of the installed service, also when the program runs by hand, or <see langword="null"/> when
  /// it is not installed. By hand, only a program with administrator rights can use them.
  /// </summary>
  public InstalledDirectories? Installed { get; init; }
}

/// <summary>Where an installed service works.</summary>
/// <param name="WorkingDirectory">Belongs to the services of one instance.</param>
/// <param name="SharedDirectory">Belongs to all instances.</param>
public sealed record InstalledDirectories(string WorkingDirectory, string SharedDirectory);
