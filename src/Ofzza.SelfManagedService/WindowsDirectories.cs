using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Ofzza.SelfManagedService;

/// <summary>Protected directories in <c>C:\ProgramData</c>.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsDirectories : IProtectedDirectories
{
  private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
  private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
  private static readonly SecurityIdentifier Everybody = new(WellKnownSidType.AuthenticatedUserSid, null);

  public string Root { get; } = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

  /// <summary>
  /// Works on one handle, which also opens a link itself instead of what it leads to. By path, somebody could
  /// exchange the directory between the checks.
  /// </summary>
  public bool IsTrusted(string path)
  {
    using var handle = CreateFileW(path, ReadControl | ReadAttributes, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, OpenDirectory | OpenLinkItself, 0);
    if (handle.IsInvalid)
    {
      return Marshal.GetLastPInvokeError() is FileNotFound or PathNotFound or AccessDenied ? false : throw Failure(path);
    }
    if (File.GetAttributes(handle).HasFlag(FileAttributes.ReparsePoint))
    {
      return false;
    }
    _ = GetKernelObjectSecurity(handle, OwnerOnly, null, 0, out var length);
    var descriptor = new byte[length];
    if (length == 0 || !GetKernelObjectSecurity(handle, OwnerOnly, descriptor, length, out _))
    {
      throw Failure(path);
    }
    var owner = new RawSecurityDescriptor(descriptor, 0).Owner;
    return owner == Administrators || owner == System;
  }

  public void Protect(string path, bool isListed, IReadOnlyCollection<string> accountNames)
  {
    var wanted = Describe(isListed, accountNames);
    var directory = new DirectoryInfo(path);
    if (!directory.Exists)
    {
      // With its rights from the first moment on.
      directory.Create(wanted);
    }
    // Setting them also goes through everything inside, so not without need.
    else if (!IsSame(directory.GetAccessControl(AccessControlSections.Access), wanted))
    {
      directory.SetAccessControl(wanted);
    }
  }

  private static DirectorySecurity Describe(bool isListed, IReadOnlyCollection<string> accountNames)
  {
    const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
    var security = new DirectorySecurity();
    security.SetOwner(Administrators);
    // Without what C:\ProgramData allows everybody.
    security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
    security.AddAccessRule(new(Administrators, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
    security.AddAccessRule(new(System, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
    if (isListed)
    {
      security.AddAccessRule(new(Everybody, FileSystemRights.ReadAndExecute, InheritanceFlags.ObjectInherit, PropagationFlags.NoPropagateInherit, AccessControlType.Allow));
    }
    foreach (var name in accountNames.Where(n => WindowsAccounts.KindOf(n) != AccountKind.FullRights))
    {
      // An account that was deleted cannot run its service either, and must not get in the way of the others.
      if (WindowsAccounts.Find(name) is { } account)
      {
        security.AddAccessRule(new(account, FileSystemRights.Modify, All, PropagationFlags.None, AccessControlType.Allow));
      }
    }
    return security;
  }

  private static bool IsSame(DirectorySecurity actual, DirectorySecurity wanted) =>
    actual.AreAccessRulesProtected && Rules(actual).SetEquals(Rules(wanted));

  private static HashSet<(string, FileSystemRights, InheritanceFlags, PropagationFlags, AccessControlType)> Rules(DirectorySecurity security) =>
    [.. security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
      .Select(r => (r.IdentityReference.Value, r.FileSystemRights, r.InheritanceFlags, r.PropagationFlags, r.AccessControlType))];

  /// <summary>
  /// Works in a directory from now on. Windows would otherwise also look there for libraries that a program
  /// loads, and other services can put files into it.
  /// </summary>
  public static void Enter(string directory)
  {
    if (!SetDllDirectoryW(""))
    {
      throw Failure(directory);
    }
    Directory.SetCurrentDirectory(directory);
  }

  private static ServiceManagerException Failure(string path)
  {
    var code = Marshal.GetLastPInvokeError();
    return new($"Windows could not check {path}: {new Win32Exception(code).Message} (code {code})");
  }

  private const int FileNotFound = 2;
  private const int PathNotFound = 3;
  private const int AccessDenied = 5;
  private const uint ReadControl = 0x20000;
  private const uint ReadAttributes = 0x80;
  private const uint OpenDirectory = 0x02000000;
  private const uint OpenLinkItself = 0x00200000;
  private const uint OwnerOnly = 1;

  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

  [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
  private static extern bool GetKernelObjectSecurity(SafeFileHandle handle, uint parts, byte[]? descriptor, uint length, out uint needed);

  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool SetDllDirectoryW(string path);
}
