using System.Runtime.Versioning;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ofzza.SelfManagedService;

/// <summary>
/// Remembers that Windows has asked the service to stop. Whatever its work does after that is not a failure, or
/// Windows would start the service again right after somebody has stopped it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsLifetime(
  IHostEnvironment environment,
  IHostApplicationLifetime application,
  ILoggerFactory loggers,
  IOptions<HostOptions> hostOptions,
  IOptions<WindowsServiceLifetimeOptions> serviceOptions)
  : WindowsServiceLifetime(environment, application, loggers, hostOptions, serviceOptions)
{
  private volatile bool _wasAskedToStop;

  public bool WasAskedToStop => _wasAskedToStop;

  protected override void OnStop()
  {
    _wasAskedToStop = true;
    base.OnStop();
  }

  protected override void OnShutdown()
  {
    _wasAskedToStop = true;
    base.OnShutdown();
  }
}
