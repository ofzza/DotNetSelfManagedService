namespace Ofzza.SelfManagedService;

/// <summary>How a program is known to the system once it is installed as a service.</summary>
public sealed record ServiceDefinition
{
  internal const int MaxInstanceLength = 32;
  private const int MaxNameLength = 256;
  private const char InstanceSeparator = '$';

  /// <summary>
  /// The unique name of the service, used by the system's own tools. It must not change between versions, and
  /// cannot contain <c>$</c>, which separates it from the name of an instance.
  /// </summary>
  public required string Name { get; init; }

  /// <summary>The name shown to people, or <see langword="null"/> to show <see cref="Name"/>.</summary>
  public string? DisplayName { get; init; }

  /// <summary>One or two sentences on what the service does.</summary>
  public string? Description { get; init; }

  /// <summary>
  /// The account the service runs as. There is no default, so that nobody gives a service full rights without
  /// noticing.
  /// </summary>
  public required ServiceAccount Account { get; init; }

  /// <summary>
  /// Whether the program can be installed several times, with <c>--instance &lt;name&gt;</c>. Each instance
  /// has a working directory of its own, see <see cref="ServiceContext"/>. While this is off, <c>--instance</c>
  /// belongs to the program, like any other argument.
  /// </summary>
  public bool AllowInstances { get; init; }

  /// <summary>
  /// Whether the program can run by hand while its service runs, for example to watch a second
  /// folder. While this is off, running by hand is refused, and ends when the service starts.
  /// </summary>
  public bool AllowRunningNextToService { get; init; }

  /// <summary>
  /// Describes the program's own arguments for <c>--help</c>, which shows this text as it is, or
  /// <see langword="null"/> to leave them out.
  /// </summary>
  public string? ArgumentsHelp { get; init; }

  /// <summary>
  /// Called before <c>--install</c> changes anything or asks for approval, in the terminal that it was given in,
  /// so it can ask questions there. Returns the program arguments to go on with, or <see langword="null"/> to
  /// cancel. Never add a password to them, as every user of the PC can read them.
  /// </summary>
  public Func<SetupContext, Task<IReadOnlyList<string>?>>? BeforeInstall { get; init; }

  /// <summary>
  /// Called with administrator rights when the program was installed or updated, and its services run. When it
  /// fails, they stay installed.
  /// </summary>
  public Func<SetupContext, Task>? AfterInstall { get; init; }

  /// <summary>
  /// Called before <c>--uninstall</c> changes anything or asks for approval, like <see cref="BeforeInstall"/>.
  /// Also called when nothing is installed. Return <see langword="null"/> then, unless
  /// <see cref="AfterUninstall"/> still has something to clean up, or <see cref="SetupContext.Purge"/> is on. Add
  /// <c>--purge</c> to the arguments to delete the directories of the services too.
  /// </summary>
  public Func<SetupContext, Task<IReadOnlyList<string>?>>? BeforeUninstall { get; init; }

  /// <summary>
  /// Called with administrator rights when the last service is gone, to clean up what the program has created
  /// itself. May be called again later, see <see cref="BeforeUninstall"/>.
  /// </summary>
  public Func<SetupContext, Task>? AfterUninstall { get; init; }

  /// <summary>What the names of all instances start with.</summary>
  internal string InstancePrefix => Name + InstanceSeparator;

  /// <summary>Checked up front, as the system only reports a bad name with a general error.</summary>
  internal void Validate()
  {
    ArgumentNullException.ThrowIfNull(Account);
    var maxLength = AllowInstances ? MaxNameLength - MaxInstanceLength - 1 : MaxNameLength;
    if (Name.Length > maxLength || !IsFolderName(Name))
    {
      throw new ArgumentException($"A service name needs 1 to {maxLength} characters, and has to work as the name of a folder, without '{InstanceSeparator}': '{Name}'.");
    }
  }

  /// <summary>
  /// The files are installed in a folder with this name. What Windows does not allow is refused on every system,
  /// so that a program does not only fail once it gets there.
  /// </summary>
  internal static bool IsFolderName(string name) =>
    !string.IsNullOrWhiteSpace(name)
    && !name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) || c == InstanceSeparator)
    && name[0] != ' ' && name[^1] is not (' ' or '.')
    && !IsDevice(name.Split('.')[0]);

  /// <summary>Windows takes these for devices, whatever follows after a dot.</summary>
  private static bool IsDevice(string name) =>
    name.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or ['C', 'O', 'M', >= '0' and <= '9'] or ['L', 'P', 'T', >= '0' and <= '9'];

  /// <summary>The definition of one instance, or of the main service when it is <see langword="null"/>.</summary>
  internal ServiceDefinition ForInstance(string? instance) => instance is null
    ? this
    : this with { Name = InstancePrefix + instance, DisplayName = $"{DisplayName ?? Name} ({instance})" };

  /// <summary>Only allows what is safe in a service name, a folder name and on a command line.</summary>
  internal static bool IsInstanceName(string name) =>
    name.Length is > 0 and <= MaxInstanceLength
    && char.IsAsciiLetterOrDigit(name[0])
    && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
