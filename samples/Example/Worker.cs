using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Example;

/// <summary>
/// Writes a line to its file every few seconds. The same class does the work as a
/// service and from the command line.
/// </summary>
internal sealed class Worker(IConfiguration configuration, ILogger<Worker> logger) : BackgroundService
{
  private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    var file = configuration["file"]!;
    logger.LogInformation("Writing to {File}", file);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
    // Shows what happens when the work of a service fails.
    var failAt = configuration.GetValue<int?>("fail-after") is { } seconds ? DateTime.UtcNow.AddSeconds(seconds) : DateTime.MaxValue;
    while (!stoppingToken.IsCancellationRequested)
    {
      var line = $"{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  running as {Environment.UserName}";
      await File.AppendAllTextAsync(file, line + Environment.NewLine, stoppingToken);
      await Task.Delay(Interval, stoppingToken);
      if (DateTime.UtcNow > failAt)
      {
        throw new InvalidOperationException("Failed on purpose, because of --fail-after.");
      }
    }
  }
}
