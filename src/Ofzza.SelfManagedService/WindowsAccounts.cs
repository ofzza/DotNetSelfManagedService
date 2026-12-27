using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace Ofzza.SelfManagedService;

/// <summary>How Windows names the accounts of services, and the right they need.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsAccounts
{
  private const string FullRights = "LocalSystem";
  private const string LimitedPrefix = @"NT SERVICE\";

  /// <summary>The account for one of the kinds that Windows provides itself.</summary>
  public static string NameOf(AccountKind kind, string serviceName) => kind switch
  {
    AccountKind.FullRights => FullRights,
    AccountKind.Limited => LimitedPrefix + serviceName,
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
  };

  public static AccountKind KindOf(string accountName) =>
    accountName.Equals(FullRights, StringComparison.OrdinalIgnoreCase) ? AccountKind.FullRights
    : accountName.StartsWith(LimitedPrefix, StringComparison.OrdinalIgnoreCase) ? AccountKind.Limited
    : AccountKind.Custom;

  /// <summary>Windows only accepts the name of a local account with something in front of it.</summary>
  public static string Complete(string name)
  {
    var complete = name.Contains('\\', StringComparison.Ordinal) || name.Contains('@', StringComparison.Ordinal) ? name : $@".\{name}";
    return KindOf(name) == AccountKind.Custom
      ? complete
      : throw new ServiceManagerException($"{name} is not a custom account. The program has to use ServiceAccount.{KindOf(name)} for it.");
  }

  /// <summary>
  /// Without this right, Windows refuses to start a service with the account. Windows' own Services window grants
  /// it as well. Granting it again does no harm.
  /// </summary>
  public static void AllowToRunServices(string name)
  {
    var identifier = Find(name) ?? throw new ServiceManagerException($"There is no account {name}.");
    var sid = new byte[identifier.BinaryLength];
    identifier.GetBinaryForm(sid, 0);

    var attributes = new ObjectAttributes();
    Check(LsaOpenPolicy(0, ref attributes, CreateAccounts | LookupNames, out var policy), name);
    try
    {
      var text = Marshal.StringToHGlobalUni(ServiceRight);
      try
      {
        var length = (ushort)(ServiceRight.Length * sizeof(char));
        var right = new LsaString { Length = length, MaximumLength = (ushort)(length + sizeof(char)), Text = text };
        Check(LsaAddAccountRights(policy, sid, ref right, 1), name);
      }
      finally
      {
        Marshal.FreeHGlobal(text);
      }
    }
    finally
    {
      _ = LsaClose(policy);
    }
  }

  public static string? FindProfileFolder(string name)
  {
    if (Find(name) is not { } identifier)
    {
      return null;
    }
    using var profile = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{identifier.Value}");
    return profile?.GetValue("ProfileImagePath") is string folder && Directory.Exists(folder) ? folder : null;
  }

  private static SecurityIdentifier? Find(string name)
  {
    try
    {
      // This part of Windows does not know that a dot means this PC.
      var known = name.StartsWith(@".\", StringComparison.Ordinal) ? Environment.MachineName + name[1..] : name;
      return (SecurityIdentifier)new NTAccount(known).Translate(typeof(SecurityIdentifier));
    }
    catch (IdentityNotMappedException)
    {
      return null;
    }
    // For example when the domain cannot be reached, or the name is too long.
    catch (Exception e) when (e is Win32Exception or ArgumentException)
    {
      throw new ServiceManagerException($"Windows could not look up the account {name}: {e.Message}");
    }
  }

  private static void Check(uint status, string name)
  {
    if (status != 0)
    {
      var code = LsaNtStatusToWinError(status);
      throw new ServiceManagerException($"Windows did not allow {name} to run services: {new Win32Exception(code).Message} (code {code})");
    }
  }

  private const string ServiceRight = "SeServiceLogonRight";
  private const uint CreateAccounts = 0x10;
  private const uint LookupNames = 0x800;

  /// <summary>Windows wants it, but ignores what is in it.</summary>
  [StructLayout(LayoutKind.Sequential)]
  private struct ObjectAttributes
  {
    public uint Length;
    public nint RootDirectory, ObjectName;
    public uint Attributes;
    public nint SecurityDescriptor, SecurityQualityOfService;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct LsaString
  {
    public ushort Length, MaximumLength;
    public nint Text;
  }

  [DllImport("advapi32.dll", ExactSpelling = true)]
  private static extern uint LsaOpenPolicy(nint system, ref ObjectAttributes attributes, uint access, out nint policy);

  [DllImport("advapi32.dll", ExactSpelling = true)]
  private static extern uint LsaAddAccountRights(nint policy, byte[] sid, ref LsaString rights, uint count);

  [DllImport("advapi32.dll", ExactSpelling = true)]
  private static extern uint LsaClose(nint policy);

  [DllImport("advapi32.dll", ExactSpelling = true)]
  private static extern int LsaNtStatusToWinError(uint status);
}
