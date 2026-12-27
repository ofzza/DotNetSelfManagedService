namespace Ofzza.SelfManagedService;

/// <summary>What a program knows before and after it is installed, updated or uninstalled.</summary>
public sealed record SetupContext
{
  /// <summary>The program arguments given with <c>--install</c> or <c>--uninstall</c>.</summary>
  public required IReadOnlyList<string> Arguments { get; init; }

  /// <summary>The instance in lower case, or <see langword="null"/> for the main one.</summary>
  public string? Instance { get; init; }

  /// <summary>The service chosen with <c>--service</c>, or <see langword="null"/> for all of them.</summary>
  public string? Service { get; init; }

  /// <summary>
  /// The services that were installed before anything changed, by the names that <c>--service</c> uses. A
  /// program with only one service finds the name of that service here. Empty means a first installation, or
  /// that there is nothing left to uninstall.
  /// </summary>
  public required IReadOnlyList<string> InstalledBefore { get; init; }

  /// <summary>The services that are installed now. The same as before, until something has changed.</summary>
  public required IReadOnlyList<string> InstalledNow { get; init; }

  /// <summary>
  /// The program arguments that each service in <see cref="InstalledBefore"/> was installed with, by the same
  /// names. With <c>--install</c>, new arguments replace all of these.
  /// </summary>
  public required IReadOnlyDictionary<string, IReadOnlyList<string>> InstalledArguments { get; init; }

  /// <summary>Where the services of this instance keep their files, or <see langword="null"/> when it does not exist.</summary>
  public string? WorkingDirectory { get; init; }

  /// <summary>Where all instances keep common files, or <see langword="null"/> when it does not exist.</summary>
  public string? SharedDirectory { get; init; }

  /// <summary>Whether <c>--uninstall</c> also deletes the directories, because of <c>--purge</c>.</summary>
  public bool Purge { get; init; }

  /// <summary>
  /// Writes to the terminal that the program was started from. After installing or uninstalling,
  /// <see cref="Console"/> may not reach it.
  /// </summary>
  public required TextWriter Output { get; init; }
}
