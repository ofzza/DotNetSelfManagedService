using Example;
using Microsoft.Extensions.DependencyInjection;
using Ofzza.SelfManagedService;

return await ServiceProgram.RunAsync(args, new()
{
  Name = "SelfManagedServiceExample",
  DisplayName = "Self-managed service example",
  Description = "Writes the time to a file every few seconds.",
}, builder => builder.Services.AddHostedService<Worker>());
