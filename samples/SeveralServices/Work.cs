using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Ofzza.SelfManagedService;

namespace SeveralServices;

/// <summary>Does something every second, until the service stops.</summary>
internal abstract class Work(IConfiguration configuration) : BackgroundService
{
  protected string Folder { get; } = configuration["folder"]!;
  protected string ClockFile => Path.Combine(Folder, "clock.log");

  protected abstract void Do();

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    var failAt = configuration.GetValue<int?>("fail-after") is { } seconds ? DateTime.UtcNow.AddSeconds(seconds) : DateTime.MaxValue;
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    do
    {
      if (DateTime.UtcNow >= failAt)
      {
        throw new InvalidOperationException("Failed on purpose, because of --fail-after.");
      }
      try
      {
        Directory.CreateDirectory(Folder);
        Do();
      }
      catch (IOException)
      {
        // The other service uses the file at this moment. There is another chance in a second.
      }
    }
    while (await timer.WaitForNextTickAsync(stoppingToken));
  }
}

internal sealed class Clock(IConfiguration configuration) : Work(configuration)
{
  protected override void Do() =>
    File.AppendAllLines(ClockFile, [$"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  running as {Environment.UserName}"]);
}

internal sealed class Cleaner(IConfiguration configuration, ServiceContext service) : Work(configuration)
{
  private readonly string _setting = Path.Combine(service.SharedDirectory, "keep.txt");
  private readonly int? _keep = configuration.GetValue<int?>("keep");

  /// <summary>From the command line, or else from a setting that all instances share.</summary>
  private int Keep => _keep ?? (File.Exists(_setting) && int.TryParse(File.ReadAllText(_setting), out var lines) ? Math.Max(lines, 0) : 100);

  protected override void Do()
  {
    var keep = Keep;
    // The services do not wait for each other, so the clock may not have written anything yet.
    var lines = File.Exists(ClockFile) ? File.ReadAllLines(ClockFile) : [];
    if (lines.Length > keep)
    {
      File.WriteAllLines(ClockFile, lines[^keep..]);
    }
    File.WriteAllText(Path.Combine(Folder, "cleaner.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  keeps {keep} lines, running as {Environment.UserName}{Environment.NewLine}");
  }
}
