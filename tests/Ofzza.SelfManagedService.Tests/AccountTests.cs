namespace Ofzza.SelfManagedService.Tests;

/// <summary>Choosing, changing and cleaning up accounts, with a stand-in for Windows.</summary>
public sealed class AccountTests : IDisposable
{
  private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("self managed service ");
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly string _source;
  private readonly string _root;

  public AccountTests()
  {
    _source = _temp.CreateSubdirectory("Downloads").FullName;
    _root = _temp.CreateSubdirectory("Programs").FullName;
    File.WriteAllText(Path.Combine(_source, "example.exe"), "1");
  }

  public void Dispose() => _temp.Delete(recursive: true);

  private int Execute(ManagementCommand command, FakeServiceManager services, ServiceAccount account, string[]? arguments = null, string? instance = null) =>
    new ServiceCommands(ManagedProgram.From(new ServiceDefinition { Name = "example", AllowInstances = true, Account = account }, (_, _) => { }), instance, null, new()
    {
      Services = services,
      ProgramPath = Path.Combine(_source, "example.exe"),
      ProgramFolder = _source,
      Output = _output,
      Error = _error,
    }).Execute(command, arguments ?? [], []);

  /// <summary>Notes its calls between those to the system, so that the order can be checked.</summary>
  private static ServiceAccount Custom(FakeServiceManager services, bool cancel = false) => ServiceAccount.Custom(
    install =>
    {
      services.Calls.Add($"getAccount [{string.Join("|", install.Arguments)}] {install.Instance}");
      return Task.FromResult<AccountCredentials?>(cancel ? null : new("someone", "secret"));
    },
    async uninstall =>
    {
      // Not done at once, so this is only noted when the library waits for it.
      await Task.Delay(20);
      services.Calls.Add($"afterUninstall [{string.Join("|", uninstall.InstalledArguments)}] [{string.Join("|", uninstall.Arguments)}] {uninstall.Instance} {uninstall.AccountName}");
    });

  private void AssertNoFiles() => Assert.Empty(Directory.GetFileSystemEntries(_root));

  [Fact]
  public void ACustomAccount_IsAskedForBeforeAnythingChanges_AndCleanedUpAfterTheService()
  {
    var services = new FakeServiceManager { InstallRoot = _root };
    var account = Custom(services);

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services, account, ["--port", "81"], "test"));
    Assert.Equal(["getAccount [--port|81] test", "create example$test (example (test)) [--instance|test|--port|81] someone", "start"], services.Calls);

    services.Calls.Clear();
    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Uninstall, services, account, ["--keep-data"], "test"));
    Assert.Equal(["stop", "delete", "afterUninstall [--port|81] [--keep-data] test someone"], services.Calls);
    AssertNoFiles();
  }

  [Fact]
  public void WhenTheProgramCancels_NothingIsChanged()
  {
    var services = new FakeServiceManager { InstallRoot = _root };

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, Custom(services, cancel: true)));
    Assert.Equal(["getAccount [] "], services.Calls);
    AssertNoFiles();
    Assert.Contains("cancelled", _error.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("create", "getAccount [] ,afterUninstall [] []  someone")]
  [InlineData("start", "getAccount [] ,create example () [] someone,delete,afterUninstall [] []  someone")]
  public void WhenInstallingFails_EverythingIsUndone_AndTheProgramCanCleanUp(string refusedAction, string calls)
  {
    var services = new FakeServiceManager { InstallRoot = _root, Refusal = new("The password is wrong."), RefusedAction = refusedAction };

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, Custom(services)));
    Assert.Equal(calls, string.Join(",", services.Calls));
    AssertNoFiles();
    Assert.Contains("The password is wrong.", _error.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("secret", _error.ToString() + _output, StringComparison.Ordinal);
  }

  [Fact]
  public void AnUpdate_KeepsACustomAccount_WithoutAsking()
  {
    var services = new FakeServiceManager { InstallRoot = _root };
    var account = Custom(services);
    Execute(ManagementCommand.Install, services, account);
    services.Calls.Clear();

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services, account));
    Assert.DoesNotContain(services.Calls, c => c.StartsWith("getAccount", StringComparison.Ordinal));
    Assert.Equal((AccountKind.Custom, "someone"), (services.Installed.Account, services.Installed.AccountName));
  }

  [Fact]
  public void AnUpdate_AppliesTheRightsOfTheNewVersion()
  {
    var services = new FakeServiceManager { InstallRoot = _root };
    Execute(ManagementCommand.Install, services, ServiceAccount.FullRights);

    Assert.Equal(ExitCodes.Done, Execute(ManagementCommand.Install, services, ServiceAccount.Limited));
    Assert.Equal(AccountKind.Limited, services.Installed.Account);
  }

  [Fact]
  public void AnUpdateThatFails_AlsoGetsItsOldRightsBack()
  {
    var services = new FakeServiceManager { InstallRoot = _root, Works = arguments => !arguments.Contains("--broken", StringComparer.Ordinal) };
    Execute(ManagementCommand.Install, services, ServiceAccount.FullRights);

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, ServiceAccount.Limited, ["--broken"]));
    Assert.Equal(AccountKind.FullRights, services.Installed.Account);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void AnUpdate_CannotChangeToOrFromACustomAccount(bool toCustom)
  {
    var services = new FakeServiceManager { InstallRoot = _root };
    var custom = Custom(services);
    Execute(ManagementCommand.Install, services, toCustom ? ServiceAccount.Limited : custom);
    services.Calls.Clear();

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, toCustom ? custom : ServiceAccount.Limited));
    Assert.Empty(services.Calls);
    Assert.Equal(ServiceState.Running, services.State);
    Assert.Contains("Use --uninstall first", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void AProgramThatFailsToChooseAnAccount_ChangesNothing()
  {
    var services = new FakeServiceManager { InstallRoot = _root };

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Install, services, ServiceAccount.Custom(_ => throw new InvalidOperationException("no window"))));
    Assert.Empty(services.Calls);
    Assert.Contains("no window", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void AProgramThatFailsToCleanUp_IsStillRemoved()
  {
    var services = new FakeServiceManager { InstallRoot = _root };
    var account = ServiceAccount.Custom(_ => Task.FromResult<AccountCredentials?>(new("someone", "secret")), _ => throw new InvalidOperationException("user in use"));
    Execute(ManagementCommand.Install, services, account);

    Assert.Equal(ExitCodes.Failed, Execute(ManagementCommand.Uninstall, services, account));
    Assert.Equal(ServiceState.NotInstalled, services.State);
    AssertNoFiles();
    Assert.Contains("user in use", _error.ToString(), StringComparison.Ordinal);
  }

  // The library never deletes data, but nobody should have to find out by accident that some is left.
  [Fact]
  public void Uninstall_NamesTheFolderThatStays_OnlyForALimitedAccount()
  {
    var services = new FakeServiceManager { InstallRoot = _root };
    Execute(ManagementCommand.Install, services, ServiceAccount.FullRights);
    Execute(ManagementCommand.Uninstall, services, ServiceAccount.FullRights);
    Assert.DoesNotContain("/profiles/", _output.ToString(), StringComparison.Ordinal);

    Execute(ManagementCommand.Install, services, ServiceAccount.Limited);
    Execute(ManagementCommand.Uninstall, services, ServiceAccount.Limited);
    Assert.Contains("/profiles/Limited", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public void ThePassword_IsNeverPartOfTheText() =>
    Assert.DoesNotContain("secret", new AccountCredentials("someone", "secret").ToString(), StringComparison.Ordinal);
}
