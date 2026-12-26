using Example;
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new()
{
  Name = "SelfManagedServiceExample",
  DisplayName = "Self-managed service example",
  Description = "Writes the time to a file every few seconds.",
  AllowInstances = true,
}, (builder, instance) =>
{
  // Every instance gets a file of its own, unless one was chosen with --file.
  builder.Configuration["file"] ??= Path.Combine(AppContext.BaseDirectory, instance is null ? "example.log" : $"example-{instance}.log");
  builder.Services.AddHostedService<Worker>();
});
