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
      --folder <path>         Where to write, instead of a folder in ProgramData
      --keep <lines>          How many lines the cleaner keeps, instead of 100
      --fail-after <seconds>  Fail after this time, to see what happens then
      --keep-files            With --uninstall: keep what is in ProgramData, without asking
      --remove-files          With --uninstall: delete what is in ProgramData, without asking
    """,
  AfterInstall = setup => setup.Output.WriteLineAsync($"Installed now: {string.Join(", ", setup.InstalledNow)}. Unless you gave another folder, look in {Folder(setup.Instance)}."),
  BeforeUninstall = AskAboutFiles,
  AfterUninstall = async setup =>
  {
    if (setup.Arguments.Contains("--remove-files") && Directory.Exists(Folder(setup.Instance)))
    {
      Directory.Delete(Folder(setup.Instance), recursive: true);
      await setup.Output.WriteLineAsync($"Deleted {Folder(setup.Instance)}.");
    }
  },
  Services =
  [
    new()
    {
      Name = "clock",
      Description = "Writes the time every second.",
      Account = ServiceAccount.Limited,
      Configure = (builder, instance) => Add<Clock>(builder, instance),
    },
    // It only has full rights to show that each service has an account of its own.
    new()
    {
      Name = "cleaner",
      Description = "Removes the oldest lines.",
      Account = ServiceAccount.FullRights,
      Configure = (builder, instance) => Add<Cleaner>(builder, instance),
    },
  ],
});

// Runs in the terminal of whoever uninstalls it, before Windows asks for approval.
static async Task<IReadOnlyList<string>?> AskAboutFiles(SetupContext setup)
{
  var folder = Folder(setup.Instance);
  // Without services and files there is nothing left to do, so nobody has to approve anything.
  var keep = setup.InstalledNow.Count == 0 ? null : setup.Arguments;
  if (!Directory.Exists(folder) || setup.Arguments.Contains("--keep-files"))
  {
    return keep;
  }
  var othersStay = setup.Service is not null && setup.InstalledNow.Any(s => s != setup.Service);
  if (othersStay || setup.Arguments.Contains("--remove-files"))
  {
    return setup.Arguments;
  }
  if (Console.IsInputRedirected)
  {
    await setup.Output.WriteLineAsync("Nobody can answer here. Add --keep-files or --remove-files.");
    return null;
  }
  await setup.Output.WriteAsync($"Delete the files in {folder} too? [y/n, or anything else to cancel] ");
  return Console.ReadLine()?.Trim().ToLowerInvariant() switch
  {
    "y" => [.. setup.Arguments, "--remove-files"],
    "n" => keep,
    _ => null,
  };
}

static string Folder(string? instance) => Path.Combine(
  Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SelfManagedServicePair", instance ?? "main");

static void Add<T>(HostApplicationBuilder builder, string? instance) where T : class, IHostedService
{
  builder.Configuration["folder"] ??= Folder(instance);
  builder.Services.AddHostedService<T>();
}
