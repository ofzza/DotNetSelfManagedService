namespace Ofzza.SelfManagedService;

/// <summary>
/// The copy of the program that its service runs. A new version is first copied next to the old one, so that a
/// copy that fails halfway changes nothing, and the old version can be put back.
/// </summary>
/// <param name="root">Where programs are installed. Only administrators may be able to change it.</param>
/// <param name="serviceName">The name of the service, which is also the name of its folder.</param>
/// <param name="services">Removes what is still in use at the next restart.</param>
internal sealed class InstalledFiles(string root, string serviceName, IServiceManager services)
{
  private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

  private readonly string _new = Path.Combine(root, serviceName + "~new");
  private readonly string _old = Path.Combine(root, serviceName + "~old");
  private bool _oldIsAside;
  private bool _newIsInPlace;

  public string Folder { get; } = Path.Combine(root, serviceName);

  public bool HasFiles => Directory.Exists(Folder) && Directory.EnumerateFileSystemEntries(Folder).Any();

  public bool Contains(string path) => IsInside(path, Folder);

  /// <summary>Copies the program next to the installed version, and returns where it will be once it is in place.</summary>
  /// <param name="program">The file to start.</param>
  /// <param name="programFolder">The folder to copy, or <see langword="null"/> for a program that is a single file.</param>
  public string Stage(string program, string? programFolder)
  {
    var source = programFolder ?? Path.GetDirectoryName(program)!;
    if (programFolder is not null && IsInside(Folder, programFolder))
    {
      throw new IOException($"The program is in {programFolder}, which also holds {Folder}. Move the program to a folder of its own first.");
    }
    Recover();
    Delete(_new);
    // The list is made before anything is copied.
    string[] files = programFolder is null ? [program] : Directory.GetFiles(programFolder, "*", SearchOption.AllDirectories);
    Directory.CreateDirectory(_new);
    foreach (var file in files)
    {
      var target = Path.Combine(_new, Path.GetRelativePath(source, file));
      Directory.CreateDirectory(Path.GetDirectoryName(target)!);
      File.Copy(file, target);
      // Windows refuses to delete read-only files, so they would be in the way of the next update.
      File.SetAttributes(target, FileAttributes.Normal);
    }
    return Path.Combine(Folder, Path.GetRelativePath(source, program));
  }

  /// <summary>Puts the new version in place, and keeps the old one until <see cref="Keep"/> or <see cref="PutBack"/>.</summary>
  public void Swap()
  {
    if (HasFiles)
    {
      Move(Folder, _old);
      _oldIsAside = true;
    }
    else
    {
      Delete(Folder);
    }
    Move(_new, Folder);
    _newIsInPlace = true;
  }

  public void PutBack()
  {
    if (_newIsInPlace)
    {
      Delete(Folder);
      _newIsInPlace = false;
    }
    if (_oldIsAside)
    {
      Move(_old, Folder);
      _oldIsAside = false;
    }
    Delete(_new);
  }

  /// <summary>Forgets the old version. What cannot be deleted now is deleted by the next update.</summary>
  public void Keep()
  {
    try
    {
      Delete(_old);
    }
    catch (Exception e) when (IsFileProblem(e))
    {
    }
  }

  /// <summary>Removes the installed files, and returns whether some are only removed at the next restart.</summary>
  /// <param name="inUse">Whether the running program is one of them, so that waiting would not help.</param>
  public bool Remove(bool inUse)
  {
    Delete(_new);
    Delete(_old);
    if (!Directory.Exists(Folder))
    {
      return false;
    }
    if (!inUse)
    {
      try
      {
        Delete(Folder);
        return false;
      }
      catch (Exception e) when (IsFileProblem(e))
      {
      }
    }
    SetAside();
    return true;
  }

  /// <summary>
  /// A file in use cannot be deleted, but it can be moved. That leaves the folder free to install the program
  /// again before the next restart.
  /// </summary>
  private void SetAside()
  {
    var aside = $"{Folder}~removed-{Guid.NewGuid():N}";
    foreach (var file in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories))
    {
      try
      {
        File.Delete(file);
      }
      catch (Exception e) when (IsFileProblem(e))
      {
        var target = Path.Combine(aside, Path.GetRelativePath(Folder, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(file, target);
        services.DeleteAtRestart(target);
      }
    }
    DeleteFoldersAtRestart(aside);
    try
    {
      Directory.Delete(Folder, recursive: true);
    }
    catch (Exception e) when (IsFileProblem(e))
    {
      // A terminal may be open in it. Only empty folders are deleted at a restart, so a program that is
      // installed again before that is safe.
      DeleteFoldersAtRestart(Folder);
    }
  }

  private void DeleteFoldersAtRestart(string folder)
  {
    if (!Directory.Exists(folder))
    {
      return;
    }
    foreach (var inner in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
    {
      services.DeleteAtRestart(inner);
    }
    services.DeleteAtRestart(folder);
  }

  /// <summary>Cleans up after an update that was cut off, for example by a power failure.</summary>
  private void Recover()
  {
    if (!Directory.Exists(_old))
    {
      return;
    }
    if (HasFiles)
    {
      Delete(_old);
      return;
    }
    Delete(Folder);
    Move(_old, Folder);
  }

  private static void Delete(string folder)
  {
    if (Directory.Exists(folder))
    {
      Retry(() => Directory.Delete(folder, recursive: true), folder);
    }
  }

  private static void Move(string from, string to) => Retry(() => Directory.Move(from, to), from);

  /// <summary>Windows keeps the files of a service in use for a moment after it has stopped.</summary>
  private static void Retry(Action action, string folder)
  {
    var deadline = DateTime.UtcNow + Patience;
    while (true)
    {
      try
      {
        action();
        return;
      }
      catch (Exception e) when (IsFileProblem(e))
      {
        if (DateTime.UtcNow > deadline)
        {
          throw new IOException($"{e.Message} Close other programs and terminals that use {folder}, and try again.", e);
        }
        Thread.Sleep(200);
      }
    }
  }

  public static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException;

  private static bool IsInside(string path, string folder) =>
    (Path.GetFullPath(path) + Path.DirectorySeparatorChar).StartsWith(
      Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
