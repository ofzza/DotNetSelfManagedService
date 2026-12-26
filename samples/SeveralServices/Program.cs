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
    """,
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

static void Add<T>(HostApplicationBuilder builder, string? instance) where T : class, IHostedService
{
  builder.Configuration["folder"] ??= Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SelfManagedServicePair", instance ?? "main");
  builder.Services.AddHostedService<T>();
}
