using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ofzza.SelfManagedService;

// A service whose account is chosen by the test that starts this program, through environment variables. It is
// separate from the example, as no real program would choose its account like this.
var account = Environment.GetEnvironmentVariable("TEST_ACCOUNT_KIND") switch
{
  "custom" => ServiceAccount.Custom(
    install =>
    {
      install.Output.WriteLine($"getAccount: {string.Join(' ', install.Arguments)}");
      return Task.FromResult<AccountCredentials?>(new(Environment.GetEnvironmentVariable("TEST_ACCOUNT_NAME")!, Environment.GetEnvironmentVariable("TEST_ACCOUNT_PASSWORD")!));
    },
    uninstall =>
    {
      uninstall.Output.WriteLine($"afterUninstall: {string.Join(' ', uninstall.InstalledArguments)} / {string.Join(' ', uninstall.Arguments)} / {uninstall.AccountName}");
      return Task.CompletedTask;
    }),
  // Opens a window, says whether it can be seen, and cancels.
  "window" => ServiceAccount.Custom(async install =>
  {
    await install.Output.WriteLineAsync($"The window is {(TestWindow.CanBeSeen() ? "visible" : "hidden")}.");
    return null;
  }),
  "limited" => ServiceAccount.Limited,
  _ => ServiceAccount.FullRights,
};

return await ServiceProgram.RunAsync(args, new()
{
  Name = "SelfManagedServiceAccountTest",
  Description = "Only exists for a moment, while the tests of Ofzza.SelfManagedService run.",
  Account = account,
  AllowInstances = true,
}, (builder, service) => builder.Services.AddHostedService(services => new WhoAmI(service, builder.Configuration["file"]!, builder.Configuration["end"], services.GetRequiredService<IHostApplicationLifetime>())));

/// <summary>Writes down which account it runs as, and where it can keep files.</summary>
/// <param name="service">Where it should work.</param>
/// <param name="file">Where to write it.</param>
/// <param name="end">How the work ends: like a request that timed out, when the program is asked to stop, or only when it has to.</param>
/// <param name="lifetime">Says when the program is asked to stop.</param>
internal sealed class WhoAmI(ServiceContext service, string file, string? end, IHostApplicationLifetime lifetime) : BackgroundService
{
  private static bool CanWrite(string directory)
  {
    var file = Path.Combine(directory, $"{Guid.NewGuid():N}.txt");
    try
    {
      File.WriteAllText(file, "");
      File.Delete(file);
      return true;
    }
    // The directory of the other instance only exists in some tests.
    catch (Exception e) when (e is UnauthorizedAccessException or DirectoryNotFoundException)
    {
      return false;
    }
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (OperatingSystem.IsWindows())
    {
      using var identity = WindowsIdentity.GetCurrent();
      var isAdministrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
      var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      await File.WriteAllLinesAsync(file, [identity.Name, isAdministrator ? "administrator" : "limited", $"{profile} exists: {Directory.Exists(profile)}",
        Directory.GetCurrentDirectory(),
        $"own: {CanWrite(service.WorkingDirectory)}, shared: {CanWrite(service.SharedDirectory)}",
        $"other: {CanWrite(Path.Combine(service.WorkingDirectory, "..", "$other"))}, above: {CanWrite(Path.Combine(service.WorkingDirectory, ".."))}"], stoppingToken);
    }
    if (end == "timeout")
    {
      await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
      throw new TaskCanceledException("Failed on purpose, in the way of a request that timed out.");
    }
    if (end == "early")
    {
      // Ends at once, while the others are still being told.
      var stopping = new TaskCompletionSource();
      using var registration = lifetime.ApplicationStopping.Register(() => stopping.SetCanceled(CancellationToken.None));
      await stopping.Task;
    }
    await Task.Delay(Timeout.Infinite, stoppingToken);
  }
}

internal static class TestWindow
{
  /// <summary>Opens an ordinary window for a moment, outside the screen.</summary>
  public static bool CanBeSeen()
  {
    var window = CreateWindowExW(0, "STATIC", "test", 0x00CF0000, -32000, -32000, 100, 100, 0, 0, 0, 0);
    _ = ShowWindow(window, 1);
    var isVisible = IsWindowVisible(window);
    _ = DestroyWindow(window);
    return isVisible;
  }

  [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern nint CreateWindowExW(uint extendedStyle, string kind, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool ShowWindow(nint window, int command);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool IsWindowVisible(nint window);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool DestroyWindow(nint window);
}
