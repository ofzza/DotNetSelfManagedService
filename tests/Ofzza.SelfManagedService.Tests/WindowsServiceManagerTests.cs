namespace Ofzza.SelfManagedService.Tests;

/// <summary>Only reads, so it can run on any Windows PC and without administrator rights.</summary>
public sealed class WindowsServiceManagerTests
{
  public static bool IsWindows => OperatingSystem.IsWindows();

  // The event log is a part of Windows that always runs.
  [Fact(Skip = "Reads the services of Windows", SkipUnless = nameof(IsWindows))]
  public void InstalledServices_AreFoundByTheStartOfTheirName_WhateverTheCapitals()
  {
    if (!OperatingSystem.IsWindows())
    {
      return;
    }
    var services = new WindowsServiceManager();

    Assert.Contains(services.Find("eventl"), s => s is { Name: "EventLog", State: ServiceState.Running });
    Assert.Equal(AccountKind.FullRights, services.GetInstalled("SamSs").Account);
    Assert.Equal(ServiceState.Running, services.GetState("EventLog"));
    Assert.EndsWith("svchost.exe", services.GetInstalled("EventLog").ProgramPath, StringComparison.OrdinalIgnoreCase);
    Assert.Empty(services.Find("no such service "));
    Assert.True(services.Find("").Count > 50);
  }
}
