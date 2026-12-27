using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ofzza.SelfManagedService;

/// <summary>
/// Where the installed services of a program work: one directory for each instance, and one that all of them
/// share. Everybody may create directories next to them, so only one that passes <see cref="IsOurs"/> is used.
/// </summary>
/// <param name="programName">The name of the program, without the instance.</param>
/// <param name="instance">The instance, or <see langword="null"/> for the main one.</param>
/// <param name="directories">What the system offers.</param>
internal sealed class ServiceDirectories(string programName, string? instance, IProtectedDirectories directories)
{
  private const string SharedName = "shared";

  /// <summary>No instance can have such a name, as theirs start with <c>$</c>.</summary>
  private readonly string _workingName = instance is null ? "main" : "$" + instance;

  /// <summary>Usually only one. An administrator may have made a copy.</summary>
  private List<string> FindAll() => !Directory.Exists(directories.Root)
    ? []
    : [.. Directory.EnumerateDirectories(directories.Root, programName + "*").Where(d => HasOurName(Path.GetFileName(d)) && IsOurs(d)).Order(StringComparer.Ordinal)];

  /// <summary>The directory that holds the others, or <see langword="null"/> when there is none.</summary>
  /// <exception cref="ServiceManagerException">There are several, and no way to know which one is right.</exception>
  public string? Find() => FindAll() switch
  {
    [] => null,
    [var only] => only,
    var several => throw new ServiceManagerException($"All of these belong to {programName}, but only one can be used: {string.Join(", ", several)}. Find out which one is right, and move the others somewhere else."),
  };

  /// <summary>Each of the two that exists. Neither, when it is not clear which ones are right.</summary>
  public (string? Working, string? Shared) FindExisting() => FindAll() is [var root]
    ? (Existing(Path.Combine(root, _workingName)), Existing(Path.Combine(root, SharedName)))
    : (null, null);

  /// <summary>Both, or <see langword="null"/> when one is missing.</summary>
  public InstalledDirectories? FindBoth() =>
    Find() is not null && FindExisting() is ({ } working, { } shared) ? new(working, shared) : null;

  /// <summary>Creates what is missing, and sets who can use it.</summary>
  /// <param name="accounts">The accounts of the services of this instance.</param>
  /// <param name="allAccounts">The accounts of the services of all instances.</param>
  public InstalledDirectories Prepare(IReadOnlyCollection<string> accounts, IReadOnlyCollection<string> allAccounts)
  {
    var root = Find() ?? Create();
    directories.Protect(root, isListed: true, []);
    var both = new InstalledDirectories(Path.Combine(root, _workingName), Path.Combine(root, SharedName));
    Protect(both.WorkingDirectory, accounts);
    Protect(both.SharedDirectory, allAccounts);
    return both;
  }

  /// <summary>Sets who can use what is there, after services were removed.</summary>
  public void SetAccess(IReadOnlyCollection<string> accounts, IReadOnlyCollection<string> allAccounts)
  {
    var (working, shared) = FindExisting();
    if (working is not null)
    {
      Protect(working, accounts);
    }
    if (shared is not null)
    {
      Protect(shared, allAccounts);
    }
  }

  /// <summary>Removes what the services never used, and returns what stays.</summary>
  /// <param name="isLast">Whether no instance is installed any more.</param>
  public IReadOnlyList<string> RemoveEmpty(bool isLast)
  {
    if (FindAll() is not [var root])
    {
      return FindAll();
    }
    List<string> kept = [];
    foreach (var path in isLast ? (string[])[_workingName, SharedName] : [_workingName])
    {
      if (Existing(Path.Combine(root, path)) is { } directory && !TryRemoveEmpty(directory))
      {
        kept.Add(directory);
      }
    }
    RemoveUnusedRoot(root);
    return kept;
  }

  /// <summary>Whether <see cref="Purge"/> would find something.</summary>
  /// <param name="isLast">Whether no instance is installed any more.</param>
  public bool HasSomethingToPurge(bool isLast) => Find() is not null && FindExisting() is var (working, shared) && (working is not null || (isLast && shared is not null));

  /// <summary>Deletes what this instance has stored, and with the last one also what all of them share.</summary>
  /// <param name="isLast">Whether no instance is installed any more.</param>
  /// <returns>What was deleted, and what uninstalled instances have left, which keeps the shared directory.</returns>
  public (IReadOnlyList<string> Deleted, IReadOnlyList<string> Left) Purge(bool isLast)
  {
    if (Find() is not { } root)
    {
      return ([], []);
    }
    List<string> deleted = [];
    Delete(_workingName);
    List<string> left = isLast ? [.. Directory.EnumerateDirectories(root).Where(d => Path.GetFileName(d) != SharedName)] : [];
    if (isLast && left.Count == 0)
    {
      Delete(SharedName);
      RemoveUnusedRoot(root);
    }
    return (deleted, left);

    void Delete(string name)
    {
      if (Existing(Path.Combine(root, name)) is { } directory)
      {
        InstalledFiles.Delete(directory);
        deleted.Add(directory);
      }
    }
  }

  private bool HasOurName(string name) =>
    name.StartsWith(programName, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(name[programName.Length..], "^(-[0-9a-f]{8})?$", RegexOptions.CultureInvariant);

  /// <summary>
  /// The marker is checked too, as an administrator may have created a directory with the same name for something
  /// else, in which every user can put files.
  /// </summary>
  private bool IsOurs(string directory)
  {
    var marker = Path.Combine(directory, InstalledFiles.Marker);
    return directories.IsTrusted(directory) && directories.IsTrusted(marker)
      && File.ReadLines(marker).FirstOrDefault()?.Equals(programName, StringComparison.OrdinalIgnoreCase) == true;
  }

  private string Create()
  {
    var plain = Path.Combine(directories.Root, programName);
    // An empty one may be left from an installation that was cut off.
    if ((!Path.Exists(plain) || (directories.IsTrusted(plain) && Directory.Exists(plain) && !Directory.EnumerateFileSystemEntries(plain).Any())) && TryCreate(plain))
    {
      return plain;
    }
    for (var attempt = 0; attempt < 10; attempt++)
    {
      var other = $"{plain}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}";
      if (!Path.Exists(other) && TryCreate(other))
      {
        return other;
      }
    }
    throw new ServiceManagerException($"No directory for {programName} could be created in {directories.Root}, as somebody else was always quicker.");
  }

  private bool TryCreate(string path)
  {
    directories.Protect(path, isListed: true, []);
    // Somebody else may have created it a moment earlier.
    if (!directories.IsTrusted(path))
    {
      return false;
    }
    File.WriteAllLines(Path.Combine(path, InstalledFiles.Marker), [programName, "The services of this program keep their files here. Its --uninstall --purge deletes them."]);
    return true;
  }

  private void Protect(string path, IReadOnlyCollection<string> accounts)
  {
    if (Path.Exists(path) && !directories.IsTrusted(path))
    {
      throw new ServiceManagerException($"{path} is a link, or does not belong to the administrators. Move or delete it first.");
    }
    directories.Protect(path, isListed: false, accounts);
  }

  private static string? Existing(string path) => Directory.Exists(path) ? path : null;

  private static bool TryRemoveEmpty(string directory)
  {
    if (Directory.EnumerateFileSystemEntries(directory).Any())
    {
      return false;
    }
    Directory.Delete(directory);
    return true;
  }

  private static void RemoveUnusedRoot(string root)
  {
    if (Directory.EnumerateFileSystemEntries(root).All(e => Path.GetFileName(e) == InstalledFiles.Marker))
    {
      InstalledFiles.Delete(root);
    }
  }
}
