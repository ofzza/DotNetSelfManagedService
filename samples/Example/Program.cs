using Example;
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new()
{
  Name = "SelfManagedServiceExample",
  DisplayName = "Self-managed service example",
  Description = "Writes the time to a file every few seconds.",
  Account = ServiceAccount.Limited,
  AllowInstances = true,
  ArgumentsHelp = """
      --file <path>           Where to write, instead of example.log where it works
      --fail-after <seconds>  Fail after this time, to see the service start again
    """,
}, builder =>
{
  // Without a path, it ends up where the program works: as a service in a protected directory of its own, and by
  // hand in the directory of the terminal.
  builder.Configuration["file"] ??= "example.log";
  builder.Services.AddHostedService<Worker>();
});
