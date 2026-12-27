namespace Ofzza.SelfManagedService;

/// <summary>
/// The account a service runs as, which decides what it can do on the PC. It has no effect when the program runs
/// by hand, as it then runs as whoever starts it.
/// </summary>
public sealed class ServiceAccount
{
  private ServiceAccount(AccountKind kind) => Kind = kind;

  /// <summary>
  /// Can do everything on the PC. Only for services that need it, as a security hole in such a service hands over
  /// the whole PC.
  /// </summary>
  public static ServiceAccount FullRights { get; } = new(AccountKind.FullRights);

  /// <summary>
  /// An account with few rights that the system manages for this one service. It has no password, and nobody can
  /// sign in to it. The service can read most programs and files, but needs to be given access before it can
  /// change protected ones.
  /// </summary>
  public static ServiceAccount Limited { get; } = new(AccountKind.Limited);

  /// <summary>An account that the program provides, for services that need a real user.</summary>
  /// <param name="getAccount">
  /// Returns the account when the service is installed for the first time, or <see langword="null"/> to cancel. It
  /// has administrator rights, and can create the account. It cannot read from the terminal.
  /// </param>
  /// <param name="afterUninstall">
  /// Called once the service is removed, or when installing it failed after <paramref name="getAccount"/>. Delete
  /// an account here only when the program has created it.
  /// </param>
  public static ServiceAccount Custom(Func<AccountContext, Task<AccountCredentials?>> getAccount, Func<AccountRemovedContext, Task>? afterUninstall = null)
  {
    ArgumentNullException.ThrowIfNull(getAccount);
    return new(AccountKind.Custom) { GetAccount = getAccount, AfterUninstall = afterUninstall };
  }

  internal AccountKind Kind { get; }
  internal Func<AccountContext, Task<AccountCredentials?>>? GetAccount { get; private init; }
  internal Func<AccountRemovedContext, Task>? AfterUninstall { get; private init; }
}

internal enum AccountKind
{
  FullRights,
  Limited,
  Custom,
}

/// <summary>What a program knows when it chooses the account of its service.</summary>
public sealed record AccountContext
{
  /// <summary>The program arguments given with <c>--install</c>.</summary>
  public required IReadOnlyList<string> Arguments { get; init; }

  /// <summary>The instance in lower case, or <see langword="null"/> for the main service.</summary>
  public string? Instance { get; init; }

  /// <inheritdoc cref="SetupContext.WorkingDirectory"/>
  public string? WorkingDirectory { get; init; }

  /// <inheritdoc cref="SetupContext.SharedDirectory"/>
  public string? SharedDirectory { get; init; }

  /// <summary>Writes to the terminal that the program was started from. <see cref="Console"/> may not reach it.</summary>
  public required TextWriter Output { get; init; }
}

/// <summary>What a program knows once the service that used its account was removed.</summary>
public sealed record AccountRemovedContext
{
  /// <summary>The program arguments the service was started with.</summary>
  public required IReadOnlyList<string> InstalledArguments { get; init; }

  /// <summary>The program arguments given with <c>--uninstall</c>.</summary>
  public required IReadOnlyList<string> Arguments { get; init; }

  /// <summary>The instance in lower case, or <see langword="null"/> for the main service.</summary>
  public string? Instance { get; init; }

  /// <summary>The account the service ran as, in the way the system writes it.</summary>
  public required string AccountName { get; init; }

  /// <inheritdoc cref="SetupContext.WorkingDirectory"/>
  public string? WorkingDirectory { get; init; }

  /// <inheritdoc cref="SetupContext.SharedDirectory"/>
  public string? SharedDirectory { get; init; }

  /// <summary>Writes to the terminal that the program was started from. <see cref="Console"/> may not reach it.</summary>
  public required TextWriter Output { get; init; }
}

/// <summary>An existing account. Not a record, as its text would then include the password.</summary>
/// <param name="name">The name, such as <c>someone</c>, <c>DOMAIN\someone</c> or <c>someone@example.com</c>.</param>
/// <param name="password">Only passed on to the system, and never stored or shown by this library.</param>
public sealed class AccountCredentials(string name, string password)
{
  /// <summary>The name of the account.</summary>
  public string Name { get; } = name;

  /// <summary>The password of the account.</summary>
  public string Password { get; } = password;
}
