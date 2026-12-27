using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ofzza.SelfManagedService;
using SeveralServices;

return await ServiceProgram.RunAsync(args, new ProgramDefinition
{
  Name = "SelfManagedServicePair",
  DisplayName = "Self-managed service pair",
  Description = "Two services in one program: one writes a file, and the other keeps it short.",
  AllowInstances = true,
  AllowSeparateInstall = true,
  ArgumentsHelp = """
      --folder <path>         Where to write, instead of where it works
      --keep <lines>          How many lines the cleaner keeps, instead of what is in keep.txt, or 100
      --fail-after <seconds>  Fail after this time, to see what happens then
    """,
  AfterInstall = setup => setup.Output.WriteLineAsync($"Installed now: {string.Join(", ", setup.InstalledNow)}. Unless you gave another folder, look in {setup.WorkingDirectory}."),
  BeforeUninstall = AskAboutFiles,
  Services =
  [
    new()
    {
      Name = "clock",
      Description = "Writes the time every second.",
      Account = ServiceAccount.Limited,
      Configure = Add<Clock>,
    },
    // It only has full rights to show that each service has an account of its own.
    new()
    {
      Name = "cleaner",
      Description = "Removes the oldest lines.",
      Account = ServiceAccount.FullRights,
      Configure = Add<Cleaner>,
    },
  ],
});

// Runs in the terminal of whoever uninstalls it, before Windows asks for approval.
static async Task<IReadOnlyList<string>?> AskAboutFiles(SetupContext setup)
{
  var othersStay = setup.Service is not null && setup.InstalledNow.Any(s => s != setup.Service);
  if (setup.Purge || othersStay || setup.WorkingDirectory is null || Console.IsInputRedirected)
  {
    return setup.Arguments;
  }
  await setup.Output.WriteAsync($"Delete the files in {setup.WorkingDirectory} too? [y/n, or anything else to cancel] ");
  return Console.ReadLine()?.Trim().ToLowerInvariant() switch
  {
    "y" => [.. setup.Arguments, "--purge"],
    // Without services, there is nothing left to do, so nobody has to approve anything.
    "n" => setup.InstalledNow.Count == 0 ? null : setup.Arguments,
    _ => null,
  };
}

static void Add<T>(HostApplicationBuilder builder, ServiceContext service) where T : class, IHostedService
{
  builder.Configuration["folder"] ??= service.WorkingDirectory;
  builder.Services.AddSingleton(service);
  builder.Services.AddHostedService<T>();
}
