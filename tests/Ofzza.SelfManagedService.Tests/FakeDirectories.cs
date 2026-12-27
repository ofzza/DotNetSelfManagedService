namespace Ofzza.SelfManagedService.Tests;

/// <summary>Stands in for the rights of Windows, with real directories. Everything belongs to the administrators, unless a test says otherwise.</summary>
internal sealed class FakeDirectories(string root) : IProtectedDirectories
{
  private static readonly Lazy<DirectoryInfo> Unused = new(() =>
  {
    var directory = Directory.CreateTempSubdirectory("self managed service ");
    AppDomain.CurrentDomain.ProcessExit += (_, _) => directory.Delete(recursive: true);
    return directory;
  });

  /// <summary>For tests that are about something else.</summary>
  public static FakeDirectories Somewhere() => new(Path.Combine(Unused.Value.FullName, Guid.NewGuid().ToString("N")));

  public string Root { get; } = root;

  /// <summary>What belongs to somebody without rights.</summary>
  public HashSet<string> Foreign { get; } = [];

  /// <summary>Makes somebody else quicker than the installation, which finds their directory in place of its own.</summary>
  public string? TakenAtTheLastMoment { get; set; }

  /// <summary>Who can use each directory, besides administrators.</summary>
  public Dictionary<string, string[]> Access { get; } = [];

  public bool IsTrusted(string path) => Path.Exists(path) && new FileInfo(path).LinkTarget is null && !Foreign.Contains(path);

  public void Protect(string path, bool isListed, IReadOnlyCollection<string> accountNames)
  {
    if (path == TakenAtTheLastMoment)
    {
      Foreign.Add(path);
    }
    Directory.CreateDirectory(path);
    Access[path] = [.. isListed ? (string[])["(names)"] : [], .. accountNames.Order(StringComparer.Ordinal)];
  }
}
