using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>
/// Installs a real service with each kind of account. Skipped like <see cref="RealServiceTests"/>, and never runs
/// at the same time. The tests of a custom account create a local user, which Windows only lets go of when it is
/// restarted, see the README.
/// </summary>
[Collection(RealServiceTests.Collection)]
[SupportedOSPlatform("windows")]
public sealed class RealAccountTests : IDisposable
{
  private const string User = "sms-account-test";
  private const string Service = "SelfManagedServiceAccountTest";
  private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "AccountTestProgram.exe");

  // Every account can create files in a new folder here, but not in the temporary folder of a user.
  private readonly DirectoryInfo _folder = Directory.CreateDirectory(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), $"{Service} {Guid.NewGuid():N}"));

  // Only exists in the memory of this run. The end satisfies any rule about which characters it needs.
  private readonly string _password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "a!";
  private string _kind = "full";
  private string _name = User;
  private string? _wrongPassword;

  public static bool Enabled => RealServiceTests.Enabled;

  private string File1 => Path.Combine(_folder.FullName, "who.txt");

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void AnUpdate_AppliesTheRightsOfTheNewVersion()
  {
    _kind = "full";
    Run(0, "is running", "--install", "--file", File1);
    var who = Who();
    Assert.Equal("administrator", who[1]);

    // A version that was made safer must not quietly keep its full rights.
    _kind = "limited";
    Run(0, "Updated", "--install");
    who = Who();
    Assert.Equal([$@"NT SERVICE\{Service}", "limited"], who[..2]);

    _kind = "custom";
    Run(1, "an update cannot change that", "--install");
    _kind = "limited";
    Run(0, $@"\ServiceProfiles\{Service}", "--uninstall");
  }

  [Theory(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  [InlineData("limited", false)]
  [InlineData("custom", false)]
  [InlineData("full", true)]
  public void EachAccount_CanOnlyUseItsOwnDirectories(string kind, bool canDoEverything)
  {
    PrepareUser(User, _password);
    _kind = "limited";
    Run(0, "is running", "--install", "--instance", "other", "--file", File1);
    Who();
    Run(0, "has stopped", "--stop", "--instance", "other");

    _kind = kind;
    Run(0, "is running", "--install", "--file", File1);

    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Service);
    Assert.Equal([Path.Combine(root, "main"), "own: True, shared: True", $"other: {canDoEverything}, above: {canDoEverything}"], Who()[3..]);
  }

  // Tried as such a user, as reading the rights back would only repeat a mistake in them.
  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void AUserWithoutRights_CannotReadOrChangeAnything()
  {
    PrepareUser(User, _password);
    _kind = "limited";
    Run(0, "is running", "--install", "--file", File1);
    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Service);
    var secret = Path.Combine(root, "main", "secret.txt");
    File.WriteAllText(secret, "secret");

    // Loaded now, as the user may not be able to read the folder of the tests.
    var directories = new WindowsDirectories();
    Assert.True(directories.IsTrusted(root));
    Assert.True(LogonUserW(User, ".", _password, NetworkLogon, 0, out var token), "The test user could not be used.");
    using (token)
    {
      WindowsIdentity.RunImpersonated(token, () =>
      {
        Assert.True(directories.IsTrusted(root));
        Assert.Equal(["main", "shared"], Directory.GetDirectories(root).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal));
        Assert.StartsWith(Service, File.ReadAllText(Path.Combine(root, ".self-managed-service")), StringComparison.Ordinal);
        Refused(() => File.ReadAllText(secret));
        Refused(() => File.WriteAllText(secret, ""));
        Refused(() => File.Delete(secret));
        Refused(() => Directory.GetFiles(Path.Combine(root, "main")));
        Refused(() => Directory.GetFiles(Path.Combine(root, "shared")));
        Refused(() => File.WriteAllText(Path.Combine(root, "shared", "new.txt"), ""));
        Refused(() => File.WriteAllText(Path.Combine(root, "new.txt"), ""));
        Refused(() => Directory.CreateDirectory(Path.Combine(root, "$new")));
        Refused(() => File.WriteAllText(Path.Combine(root, ".self-managed-service"), ""));
        Refused(() => Directory.Move(Path.Combine(root, "main"), Path.Combine(root, "gone")));
        Refused(() => Directory.Move(root, root + "-gone"));
      });
    }

    // Only this counts, as anything else would mean that the test itself is wrong.
    static void Refused(Action action)
    {
      var problem = Assert.ThrowsAny<SystemException>(action);
      Assert.True(problem is UnauthorizedAccessException || problem.HResult == AccessDenied, $"Failed for another reason: {problem}");
    }
  }

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void ADirectoryThatAUserHasPrepared_IsNotUsed()
  {
    PrepareUser(User, _password);
    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Service);
    // Both are loaded now, as the user may not be able to read the folder of the tests.
    var deny = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.CreateFiles, AccessControlType.Deny);
    _ = new DirectoryInfo(AppContext.BaseDirectory).GetAccessControl();
    Assert.True(LogonUserW(User, ".", _password, NetworkLogon, 0, out var token), "The test user could not be used.");
    try
    {
      using (token)
      {
        WindowsIdentity.RunImpersonated(token, () =>
        {
          Directory.CreateDirectory(root);
          File.WriteAllText(Path.Combine(root, ".self-managed-service"), Service);
          // It could even keep administrators from looking inside.
          var directory = new DirectoryInfo(root);
          var security = directory.GetAccessControl();
          security.AddAccessRule(deny);
          directory.SetAccessControl(security);
        });
      }
      _kind = "limited";

      Run(0, "is running", "--install", "--file", File1);

      var used = Path.GetDirectoryName(Who()[3])!;
      Assert.Matches($"^{Service}-[0-9a-f]{{8}}$", Path.GetFileName(used));
      Run(0, "Removed", "--uninstall", "--purge");
      Assert.False(Directory.Exists(used));
      Assert.True(Directory.Exists(root));
    }
    finally
    {
      if (Directory.Exists(root))
      {
        Directory.Delete(root, recursive: true);
      }
    }
  }

  // Windows hides the first ordinary window of a program that was started hidden, as the approved copy is.
  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public async Task AWindowOfTheApprovedCopy_CanBeSeen()
  {
    using var output = new StringWriter();
    Environment.SetEnvironmentVariable("TEST_ACCOUNT_KIND", "window");
    try
    {
      await ApprovedCopy.RunAsync(["--install"], async all =>
      {
        // As with the approval prompt, but without the prompt, as these tests have the rights already.
        using var process = Process.Start(new ProcessStartInfo(Program, all) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })!;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return process.ExitCode;
      }, output, output);
    }
    finally
    {
      Environment.SetEnvironmentVariable("TEST_ACCOUNT_KIND", null);
    }

    Assert.Contains("The window is visible.", output.ToString(), StringComparison.Ordinal);
  }

  // To .NET, a request that timed out looks the same as work that was stopped.
  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void WorkThatTimesOut_IsStartedAgain()
  {
    Run(0, "is running", "--install", "--file", File1, "--end", "timeout");
    Who();
    Who();
  }

  // Such work looks as if it had ended before, but only because it is quicker than everything else.
  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void AStoppedService_StaysStopped_HoweverItsWorkEnds()
  {
    Run(0, "is running", "--install", "--file", File1, "--end", "early");
    Who();

    Run(0, "has stopped", "--stop");
    // Windows waits 5 seconds before it starts a failed service again.
    Thread.Sleep(TimeSpan.FromSeconds(8));

    Run(0, "stopped", "--status");
    Assert.False(File.Exists(File1));
  }

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void ACustomAccount_IsUsed_AndSurvivesUpdates()
  {
    PrepareUser(User, _password);
    _kind = "custom";

    var installed = Run(0, "is running", "--install", "--file", File1);
    Assert.Contains($"getAccount: --file {File1}", installed, StringComparison.Ordinal);
    Assert.Equal([$@"{Environment.MachineName}\{User}", "limited"], Who()[..2]);

    var updated = Run(0, "Updated", "--install");
    Assert.DoesNotContain("getAccount", updated, StringComparison.Ordinal);
    Assert.EndsWith($@"\{User}", Who()[0], StringComparison.Ordinal);

    var removed = Run(0, "Removed", "--uninstall", "--keep-data");
    Assert.Contains($@"afterUninstall: --file {File1} / --keep-data / .\{User}", removed, StringComparison.Ordinal);
  }

  [Fact(Skip = RealServiceTests.NotEnabled, SkipUnless = nameof(Enabled))]
  public void AWrongAccount_LeavesNothingBehind()
  {
    _kind = "custom";
    _name = "sms-no-such-account";
    Run(1, "There is no account", "--install", "--file", File1);
    _name = User;

    PrepareUser(User, _password);
    _wrongPassword = "not the password";
    var refused = Run(1, "could not be installed", "--install", "--file", File1);

    Assert.Contains($"afterUninstall: --file {File1} /  / {User}", refused, StringComparison.Ordinal);
    Assert.DoesNotContain(_wrongPassword, refused, StringComparison.Ordinal);
    Run(0, "is not installed", "--status");
    Assert.False(Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Service)));
  }

  public void Dispose()
  {
    if (Enabled)
    {
      Start("--uninstall", "--purge", "--instance", "other");
      Start("--uninstall", "--purge");
    }
    _folder.Delete(recursive: true);
    if (Enabled)
    {
      DeleteUserIfPossible(User);
    }
  }

  /// <summary>What the service has written since it was last started.</summary>
  private string[] Who()
  {
    var clock = Stopwatch.StartNew();
    while (true)
    {
      try
      {
        if (File.ReadAllLines(File1) is { Length: 6 } lines)
        {
          File.Delete(File1);
          return lines;
        }
      }
      catch (IOException)
      {
      }
      Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "The service did not write which account it has.");
      Thread.Sleep(200);
    }
  }

  private string Run(int exitCode, string message, params string[] arguments)
  {
    var (actual, text) = Start(arguments);
    Assert.True(actual == exitCode && text.Contains(message, StringComparison.Ordinal), $"{string.Join(" ", arguments)} gave {actual}, not {exitCode} with '{message}': {text}");
    return text;
  }

  private (int ExitCode, string Text) Start(params string[] arguments) =>
    RealServiceTests.StartProgram(Program, arguments, new()
    {
      ["TEST_ACCOUNT_KIND"] = _kind,
      ["TEST_ACCOUNT_NAME"] = _name,
      ["TEST_ACCOUNT_PASSWORD"] = _wrongPassword ?? _password,
    });

  /// <summary>Creates the test user, or gives the one that an earlier test had to leave a new password.</summary>
  private static void PrepareUser(string name, string password)
  {
    var user = new UserInfo { Name = name, Password = password, Privilege = 1, Comment = "Created by the tests of Ofzza.SelfManagedService", Flags = 0x201 };
    var error = NetUserAdd(null, 1, ref user, out _);
    if (error == UserExists)
    {
      var newPassword = new UserPassword { Password = password };
      error = NetUserSetInfo(null, name, PasswordLevel, ref newPassword, out _);
    }
    Assert.True(error == 0, $"The test user could not be created: {new Win32Exception(error).Message}");
  }

  /// <summary>
  /// Windows keeps the profile of a service's account in use until it is restarted, even when the service is
  /// gone. Deleting the user before that would leave a folder that nothing cleans up any more, so it then stays.
  /// </summary>
  private static void DeleteUserIfPossible(string name)
  {
    try
    {
      var sid = new NTAccount(Environment.MachineName, name).Translate(typeof(SecurityIdentifier)).Value;
      if (!IsLoaded(sid) && (DeleteProfileW(sid, null, null) || Marshal.GetLastPInvokeError() == NotFound))
      {
        _ = NetUserDel(null, name);
      }
    }
    catch (IdentityNotMappedException)
    {
      // This test did not need a user.
    }
  }

  private static bool IsLoaded(string sid)
  {
    using var key = Registry.Users.OpenSubKey(sid);
    return key is not null;
  }

  private const int NetworkLogon = 3;
  private const int AccessDenied = unchecked((int)0x80070005);

  [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool LogonUserW(string name, string domain, string password, int kind, int provider, out SafeAccessTokenHandle token);

  private const int NotFound = 2;
  private const int UserExists = 2224;
  private const uint PasswordLevel = 1003;

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  private struct UserInfo
  {
    public string Name, Password;
    public uint PasswordAge, Privilege;
    public string? HomeFolder, Comment;
    public uint Flags;
    public string? Script;
  }

  [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern int NetUserAdd(string? server, uint level, ref UserInfo user, out uint wrongParameter);

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  private struct UserPassword
  {
    public string Password;
  }

  [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern int NetUserSetInfo(string? server, string name, uint level, ref UserPassword password, out uint wrongParameter);

  [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern int NetUserDel(string? server, string name);

  [DllImport("userenv.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern bool DeleteProfileW(string sid, string? path, string? computer);
}
