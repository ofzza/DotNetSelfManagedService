namespace Ofzza.SelfManagedService.Tests;

public sealed class ManagementCommandLineTests
{
  private static ManagementCommandLine Parse(string[] args, bool allowInstances = true, bool allowSlash = true) =>
    ManagementCommandLine.Parse(args, Program(ServiceAccount.Limited, allowInstances), allowSlash);

  private static ManagedProgram Program(ServiceAccount account, bool allowInstances = true) =>
    ManagedProgram.From(new ServiceDefinition { Name = "example", AllowInstances = allowInstances, Account = account }, (_, _) => { });

  [Theory]
  [InlineData("--install", ManagementCommand.Install)]
  [InlineData("--uninstall", ManagementCommand.Uninstall)]
  [InlineData("--start", ManagementCommand.Start)]
  [InlineData("--stop", ManagementCommand.Stop)]
  [InlineData("--restart", ManagementCommand.Restart)]
  [InlineData("--status", ManagementCommand.Status)]
  [InlineData("-Install", ManagementCommand.Install)]
  [InlineData("/INSTALL", ManagementCommand.Install)]
  internal void AManagementFlag_IsRecognised(string flag, ManagementCommand expected)
  {
    var line = Parse([flag]);

    Assert.Equal(expected, line.Command);
    Assert.Null(line.Error);
  }

  [Fact]
  public void OtherArguments_AreLeftToTheProgram()
  {
    var line = Parse(["--data", "D:\\Data", "start"]);

    Assert.Null(line.Command);
    Assert.Null(line.Error);
    Assert.Equal(["--data", "D:\\Data", "start"], line.ProgramArguments);
  }

  [Fact]
  public void ArgumentsGivenWithInstall_AreKeptInOrder()
  {
    var line = Parse(["--data", "D:\\Data", "--install", "--verbose"]);

    Assert.Equal(ManagementCommand.Install, line.Command);
    Assert.Equal(["--data", "D:\\Data", "--verbose"], line.ProgramArguments);
  }

  [Fact]
  public void TwoDifferentManagementFlags_AreRefused()
  {
    var line = Parse(["--stop", "--uninstall"]);

    Assert.Null(line.Command);
    Assert.Contains("--stop, --uninstall", line.Error, StringComparison.Ordinal);
  }

  [Fact]
  public void ArgumentsGivenWithAnyOtherFlag_AreRefused()
  {
    var line = Parse(["--restart", "--data", "D:\\Data"]);

    Assert.Null(line.Command);
    Assert.Contains("--data D:\\Data", line.Error, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("//install", "--install")]
  [InlineData("---Stop", "--stop")]
  [InlineData("-/status", "--status")]
  [InlineData("//instance", "--instance")]
  public void AFlagWithAnotherPrefix_IsRefused_AndTheRightOneShown(string argument, string expected)
  {
    var line = Parse([argument]);

    Assert.Null(line.Command);
    Assert.Contains($"Did you mean {expected}?", line.Error, StringComparison.Ordinal);
  }

  // On Linux, these are normal paths.
  [Theory]
  [InlineData("/install")]
  [InlineData("//install")]
  public void WithoutSlashFlags_AnArgumentWithASlash_BelongsToTheProgram(string argument)
  {
    var line = Parse([argument], allowSlash: false);

    Assert.Null(line.Command);
    Assert.Null(line.Error);
    Assert.Equal([argument], line.ProgramArguments);
  }

  [Theory]
  [InlineData("install")]
  [InlineData("--instal")]
  [InlineData("--status=now")]
  [InlineData("--")]
  [InlineData("/")]
  public void AnythingElse_BelongsToTheProgram(string argument)
  {
    var line = Parse([argument]);

    Assert.Null(line.Command);
    Assert.Null(line.Error);
    Assert.Equal([argument], line.ProgramArguments);
  }

  [Fact]
  public void TheSameFlagInTwoStyles_IsOneFlag() =>
    Assert.Equal(ManagementCommand.Stop, Parse(["--stop", "/Stop"]).Command);

  [Theory]
  [InlineData("--instance", "test")]
  [InlineData("-Instance", "TEST")]
  [InlineData("/instance=Test")]
  public void AnInstance_IsTakenOutOfTheProgramArguments_InLowerCase(params string[] arguments)
  {
    var line = Parse(["--install", "--port", "5080", .. arguments, "--verbose"]);

    Assert.Null(line.Error);
    Assert.Equal("test", line.Instance);
    Assert.Equal(["--port", "5080", "--verbose"], line.ProgramArguments);
  }

  [Fact]
  public void AnInstance_CanBeChosenWhenRunningByHand()
  {
    var line = Parse(["--instance", "test"]);

    Assert.Null(line.Command);
    Assert.Equal("test", line.Instance);
  }

  [Theory]
  [InlineData("--instance")]
  [InlineData("--instance=")]
  [InlineData("--instance", "--port")]
  [InlineData("--instance", "a b")]
  [InlineData("--instance", "a$b")]
  [InlineData("--instance", "..\\a")]
  [InlineData("--instance", "ž")]
  [InlineData("--instance", "a23456789012345678901234567890123")]
  public void AMissingOrUnsafeInstanceName_IsRefused(params string[] arguments) =>
    Assert.Contains("--instance needs a name", Parse(["--stop", .. arguments]).Error, StringComparison.Ordinal);

  // A program with an account of its own may want to know what to clean up.
  [Fact]
  public void ArgumentsGivenWithUninstall_AreKept_WhenTheProgramUsesThem()
  {
    Assert.NotNull(Parse(["--uninstall", "--keep-data"]).Error);

    var line = ManagementCommandLine.Parse(["--uninstall", "--keep-data"], Program(ServiceAccount.Custom(_ => Task.FromResult<AccountCredentials?>(null), _ => Task.CompletedTask)), allowSlash: true);

    Assert.Equal(ManagementCommand.Uninstall, line.Command);
    Assert.Equal(["--keep-data"], line.ProgramArguments);
  }

  [Fact]
  public void TwoInstances_AreRefused() =>
    Assert.Contains("only once", Parse(["--stop", "--instance", "a", "--instance", "b"]).Error, StringComparison.Ordinal);

  [Fact]
  public void WithoutInstances_TheInstanceFlagBelongsToTheProgram()
  {
    var line = Parse(["--install", "--instance", "test"], allowInstances: false);

    Assert.Null(line.Error);
    Assert.Null(line.Instance);
    Assert.Equal(["--instance", "test"], line.ProgramArguments);
  }
}
