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
}, (builder, instance) =>
{
  // Not next to the program, as an update replaces that whole folder. Every instance and account gets a file of
  // its own, unless one was chosen with --file.
  builder.Configuration["file"] ??= Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    "SelfManagedServiceExample",
    $"{instance ?? "main"} {Environment.UserName}.log");
  builder.Services.AddHostedService<Worker>();
});
