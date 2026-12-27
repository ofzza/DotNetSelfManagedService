using System.Diagnostics;
using System.Runtime.Versioning;

namespace Ofzza.SelfManagedService.Tests;

/// <summary>Whom Windows says a directory belongs to. Runs on any Windows PC, and without administrator rights.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDirectoryTests
{
  private const string OnlyWindows = "Reads the rights of Windows";
  private readonly WindowsDirectories _directories = new();

  public static bool IsWindows => OperatingSystem.IsWindows();

  [Fact(Skip = OnlyWindows, SkipUnless = nameof(IsWindows))]
  public void OnlyWhatBelongsToTheSystem_IsTrusted()
  {
    Assert.True(_directories.IsTrusted(_directories.Root));
    Assert.False(_directories.IsTrusted(Path.Combine(_directories.Root, "no such directory")));
    Assert.False(_directories.IsTrusted(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + @"\no\such"));
  }

  // The link would otherwise pass for the directory it leads to, and its owner can change it at any time.
  [Fact(Skip = OnlyWindows, SkipUnless = nameof(IsWindows))]
  public void ALinkToATrustedDirectory_IsNotTrusted()
  {
    var temp = Directory.CreateTempSubdirectory("self managed service ");
    var link = Path.Combine(temp.FullName, "link");
    try
    {
      // Every user can create this kind of link.
      using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{_directories.Root}\"") { RedirectStandardOutput = true })!;
      process.WaitForExit();
      Assert.True(Directory.Exists(Path.Combine(link, "Microsoft")), "The link was not created.");

      Assert.False(_directories.IsTrusted(link));
    }
    finally
    {
      if (Directory.Exists(link))
      {
        Directory.Delete(link);
      }
      temp.Delete(recursive: true);
    }
  }
}
