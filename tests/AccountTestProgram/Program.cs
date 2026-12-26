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
      return new(Environment.GetEnvironmentVariable("TEST_ACCOUNT_NAME")!, Environment.GetEnvironmentVariable("TEST_ACCOUNT_PASSWORD")!);
    },
    uninstall => uninstall.Output.WriteLine($"afterUninstall: {string.Join(' ', uninstall.InstallArguments)} / {string.Join(' ', uninstall.Arguments)} / {uninstall.AccountName}")),
  "limited" => ServiceAccount.Limited,
  _ => ServiceAccount.FullRights,
};

return await ServiceProgram.RunAsync(args, new()
{
  Name = "SelfManagedServiceAccountTest",
  Description = "Only exists for a moment, while the tests of Ofzza.SelfManagedService run.",
  Account = account,
}, builder => builder.Services.AddHostedService(_ => new WhoAmI(builder.Configuration["file"]!)));

/// <summary>Writes down which account it runs as.</summary>
internal sealed class WhoAmI(string file) : BackgroundService
{
  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    if (OperatingSystem.IsWindows())
    {
      using var identity = WindowsIdentity.GetCurrent();
      var isAdministrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
      var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      await File.WriteAllLinesAsync(file, [identity.Name, isAdministrator ? "administrator" : "limited", $"{profile} exists: {Directory.Exists(profile)}"], stoppingToken);
    }
    await Task.Delay(Timeout.Infinite, stoppingToken);
  }
}
