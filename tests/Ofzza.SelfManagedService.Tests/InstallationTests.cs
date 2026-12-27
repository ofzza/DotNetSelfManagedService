namespace Ofzza.SelfManagedService.Tests;

/// <summary>Installing, updating and removing, with real files in a temporary folder and a stand-in for Windows.</summary>
public sealed class InstallationTests : IDisposable
{
  private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("self managed service ");
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly string _source;
  private readonly string _root;
  private readonly string _installed;

  public InstallationTests()
  {
    _source = _temp.CreateSubdirectory("Downloads").FullName;
    _root = _temp.CreateSubdirectory("Programs").FullName;
    _installed = Path.Combine(_root, "example");
    WriteVersion("1");
  }

  public void Dispose() => _temp.Delete(recursive: true);

  private void WriteVersion(string version)
  {
    File.WriteAllText(Path.Combine(_source, "example.exe"), version);
    Directory.CreateDirectory(Path.Combine(_source, "parts"));
    File.WriteAllText(Path.Combine(_source, "parts", "part.txt"), version);
  }

  private FakeServiceManager Services(Func<IReadOnlyList<string>, bool>? works = null) => new() { InstallRoot = _root, Works = works ?? (_ => true) };

  private int Execute(ManagementCommand command, FakeServiceManager services, string[]? arguments = null, bool singleFile = false, string? from = null, string? instance = null) =>
    new ServiceCommands(ManagedProgram.From(new ServiceDefinition { Name = "example", AllowInstances = true, Account = ServiceAccount.FullRights }, (_, _) => { }), instance, null, new()
    {
      Services = services,
      ProgramPath = Path.Combine(from ?? _source, "example.exe"),
      ProgramFolder = singleFile ? null : from ?? _source,
      Output = _output,
      Error = _error,
    }).Execute(command, arguments ?? [], []);

  private string Version(string folder) => File.ReadAllText(Path.Combine(folder, "example.exe")) + File.ReadAllText(Path.Combine(folder, "parts", "part.txt"));

  private string[] Folders => [.. Directory.GetFileSystemEntries(_root).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

  [Fact]
  public void Install_CopiesTheWholeFolder_AndRunsTheCopy()
  {
    // Read-only files would be in the way of the next update.
    File.SetAttributes(Path.Combine(_source, "parts", "part.txt"), FileAttributes.ReadOnly);
    var services = Services();

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services));
    File.SetAttributes(Path.Combine(_source, "parts", "part.txt"), FileAttributes.Normal);

    Assert.Equal("11", Version(_installed));
    Assert.Equal(Path.Combine(_installed, "example.exe"), services.Installed.ProgramPath);
    Assert.Equal(["example"], Folders);
    Assert.False(File.GetAttributes(Path.Combine(_installed, "parts", "part.txt")).HasFlag(FileAttributes.ReadOnly));
  }

  // Otherwise a program started from Downloads would take all downloads with it.
  [Fact]
  public void Install_CopiesOnlyTheProgram_WhenItIsASingleFile()
  {
    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, Services(), singleFile: true));
    Assert.Equal([".self-managed-service", "example.exe"], Directory.GetFileSystemEntries(_installed).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
  }

  [Fact]
  public void Install_RefusesAFolderThatHoldsOtherFiles()
  {
    Directory.CreateDirectory(_installed);
    File.WriteAllText(Path.Combine(_installed, "precious.txt"), "");
    var services = Services();

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services));
    Assert.Empty(services.Calls);
    Assert.Equal(["precious.txt"], Directory.GetFileSystemEntries(_installed).Select(f => Path.GetFileName(f)));
    Assert.Contains(_installed, _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void Install_LeavesNoFiles_WhenTheServiceCannotBeCreated()
  {
    var services = new FakeServiceManager { InstallRoot = _root, Refusal = new("refused"), RefusedAction = "create" };

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services));
    Assert.Empty(Folders);
  }

  // The copy would otherwise contain itself.
  [Fact]
  public void Install_RefusesAProgramWhoseFolderHoldsTheInstalledPrograms()
  {
    File.WriteAllText(Path.Combine(_temp.FullName, "example.exe"), "1");

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, Services(), from: _temp.FullName));
    Assert.Empty(Folders);
    Assert.Contains("a folder of its own", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void EachInstance_HasItsOwnFiles()
  {
    Execute(ManagementCommand.Install, Services());
    var test = Services();
    Execute(ManagementCommand.Install, test, instance: "test");
    Assert.Equal(["example", "example$test"], Folders);

    Execute(ManagementCommand.Uninstall, test, instance: "test");
    Assert.Equal(["example"], Folders);
  }

  [Fact]
  public void AnUpdate_ReplacesAllFiles_AndKeepsTheArguments()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services, ["--port", "80"]);
    File.WriteAllText(Path.Combine(_installed, "gone in version 2.txt"), "");
    WriteVersion("2");

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services));
    Assert.Equal("22", Version(_installed));
    Assert.False(File.Exists(Path.Combine(_installed, "gone in version 2.txt")));
    Assert.Equal(["--port", "80"], services.Installed.Arguments);
    Assert.Equal(["example"], Folders);
    Assert.Equal(ServiceState.Running, services.State);
    Assert.True(services.RestartsAfterCrash);
  }

  [Fact]
  public void NewArguments_ReplaceAllOldOnes_ButNotTheInstance()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services, ["--port", "80", "--verbose"], instance: "test");

    Execute(ManagementCommand.Install, services, ["--port", "81"], instance: "test");

    Assert.Equal(["--instance", "test", "--port", "81"], services.Installed.Arguments);
  }

  [Theory]
  [InlineData(ServiceState.Running)]
  [InlineData(ServiceState.Stopped)]
  internal void AnUpdateThatDoesNotStayRunning_PutsTheOldVersionBack(ServiceState before)
  {
    var services = Services(arguments => !arguments.Contains("--broken", StringComparer.Ordinal));
    Execute(ManagementCommand.Install, services, ["--port", "80"]);
    services.State = before;
    WriteVersion("2");

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, ["--broken"]));
    Assert.Equal("11", Version(_installed));
    Assert.Equal(["--port", "80"], services.Installed.Arguments);
    Assert.Equal(before, services.State);
    Assert.True(services.RestartsAfterCrash);
    Assert.Equal(["example"], Folders);
    Assert.Contains("The old version of example is back", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void AnUpdateAfterACutOffOne_CleansUp()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services);
    // The power failed between moving the old version away and putting the new one in place.
    Directory.Move(_installed, _installed + "~old");
    Directory.CreateDirectory(_installed + "~new");
    WriteVersion("2");

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services));
    Assert.Equal("22", Version(_installed));
    Assert.Equal(["example"], Folders);
  }

  // The files in place never ran long enough to be accepted, so the ones that were set aside are the good ones.
  [Fact]
  public void AnUpdateAfterACutOffOne_GoesBackToTheVersionThatWorked()
  {
    var services = Services(arguments => !arguments.Contains("--broken", StringComparer.Ordinal));
    Execute(ManagementCommand.Install, services);
    CutOffUpdate("broken");
    WriteVersion("3");

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, ["--broken"]));
    Assert.Equal("11", Version(_installed));

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services));
    Assert.Equal("33", Version(_installed));
    Assert.Equal(["example"], Folders);
  }

  [Fact]
  public void TheInstalledCopy_CanFinishAnUpdateThatWasCutOff()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services);
    CutOffUpdate("2");
    services.Calls.Clear();

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services, from: _installed));
    Assert.Equal(["stop", "change", "start", "change"], services.Calls);
    Assert.Equal("22", Version(_installed));
    Assert.Equal(["example"], Folders);
  }

  private void CutOffUpdate(string version)
  {
    Directory.Move(_installed, _installed + "~old");
    WriteVersion(version);
    Directory.CreateDirectory(Path.Combine(_installed, "parts"));
    foreach (var file in (string[])["example.exe", Path.Combine("parts", "part.txt")])
    {
      File.Copy(Path.Combine(_source, file), Path.Combine(_installed, file));
    }
    File.Copy(Path.Combine(_installed + "~old", ".self-managed-service"), Path.Combine(_installed, ".self-managed-service"));
  }

  [Theory]
  [InlineData(ManagementCommand.Install, "11")]
  [InlineData(ManagementCommand.Uninstall, null)]
  internal void FilesWithoutAService_AreCleanedUp_WhenTheLibraryPutThemThere(ManagementCommand command, string? version)
  {
    var services = Services();
    Execute(ManagementCommand.Install, services);
    File.WriteAllText(Path.Combine(_installed, "left.txt"), "");
    // The power failed right after the service was removed.
    services.State = ServiceState.NotInstalled;

    Assert.Equal(ExitCodes.Done, Execute(command, services));
    Assert.Equal(version is null ? [] : ["example"], Folders);
    Assert.Equal(version, version is null ? null : Version(_installed));
    Assert.False(File.Exists(Path.Combine(_installed, "left.txt")));
  }

  // Such as a link in a folder on the PATH. The service would point to a place that other users may control.
  [Fact]
  public void Install_RefusesAProgramThatIsNotInItsOwnFolder()
  {
    var services = Services();
    var link = Path.Combine(_temp.CreateSubdirectory("Links").FullName, "example.exe");

    var exitCode = new ServiceCommands(ManagedProgram.From(new ServiceDefinition { Name = "example", Account = ServiceAccount.FullRights }, (_, _) => { }), null, null, new()
    {
      Services = services,
      ProgramPath = link,
      ProgramFolder = _source,
      Output = _output,
      Error = _error,
    }).Execute(ManagementCommand.Install, [], []);

    Assert.Equal(ExitCodes.Failed, exitCode);
    Assert.Empty(services.Calls);
    Assert.Empty(Folders);
    Assert.Contains(_source, _error.ToString(), StringComparison.Ordinal);
  }

  // Installed by a version of the library that did not copy the program yet.
  [Fact]
  public void AnUpdateOfAServiceThatRunsFromElsewhere_MovesItToItsFolder()
  {
    var services = Services();
    services.State = ServiceState.Running;
    services.Installed = services.Installed with { ProgramPath = Path.Combine(_source, "example.exe"), Arguments = ["--port", "80"] };

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services));
    Assert.Equal(Path.Combine(_installed, "example.exe"), services.Installed.ProgramPath);
    Assert.Equal(["--port", "80"], services.Installed.Arguments);
  }

  [Fact]
  public void TheInstalledCopy_CanChangeItsArguments_WithoutReplacingItself()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services);

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services, ["--port", "81"], from: _installed));
    Assert.Equal(["--port", "81"], services.Installed.Arguments);
    Assert.Equal("11", Version(_installed));

    services.Calls.Clear();
    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services, from: _installed));
    Assert.Empty(services.Calls);
  }

  [Fact]
  public void Uninstall_RemovesTheInstalledFiles_ButNotTheOriginal()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services);

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Uninstall, services));
    Assert.Empty(Folders);
    Assert.Equal("11", Version(_source));
    Assert.Empty(services.DeletedAtRestart);
  }

  [Fact]
  public void Uninstall_LeavesAFolderAlone_ThatTheServiceDoesNotRunFrom()
  {
    Directory.CreateDirectory(_installed);
    File.WriteAllText(Path.Combine(_installed, "precious.txt"), "");
    var services = Services();
    services.State = ServiceState.Running;

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Uninstall, services));
    Assert.True(File.Exists(Path.Combine(_installed, "precious.txt")));
  }

  // Only on Windows is a file in use protected, so elsewhere everything is deleted at once.
  [Fact]
  public void UninstallFromTheInstalledFolder_LeavesRoomToInstallAgain()
  {
    var services = Services();
    Execute(ManagementCommand.Install, services);

    using (File.Open(Path.Combine(_installed, "example.exe"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
    using (OperatingSystem.IsWindows() ? File.Open(Path.Combine(_installed, "parts", "part.txt"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null)
    {
      Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Uninstall, services, from: _installed));
      Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services));
    }
    Assert.Equal("11", Version(_installed));
  }
}
