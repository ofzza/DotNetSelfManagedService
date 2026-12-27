namespace Ofzza.SelfManagedService;

/// <summary>Directories that only the right accounts can use, on one operating system.</summary>
/// <remarks>Its methods throw <see cref="ServiceManagerException"/> or a file error when the system refuses.</remarks>
internal interface IProtectedDirectories
{
  /// <summary>Where programs keep their data. Every user may be able to create something in it.</summary>
  string Root { get; }

  /// <summary>
  /// Whether a file or directory exists, is no link, and belongs to the administrators or the system. Other users
  /// can copy everything else about it, but cannot give their files to somebody else. Must work without
  /// administrator rights.
  /// </summary>
  bool IsTrusted(string path);

  /// <summary>
  /// Creates a directory if it is missing, and lets only administrators, the system and the given accounts use
  /// it, and what is in it.
  /// </summary>
  /// <param name="path">The directory.</param>
  /// <param name="isListed">Whether everybody can see the names in it, and read the files directly in it.</param>
  /// <param name="accountNames">Who can read and change what is in it.</param>
  void Protect(string path, bool isListed, IReadOnlyCollection<string> accountNames);
}
