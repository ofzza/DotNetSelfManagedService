namespace Ofzza.SelfManagedService.Tests;

public sealed class ManagementCommandLineTests
{
  [Theory]
  [InlineData("--install", ManagementCommand.Install)]
  [InlineData("--uninstall", ManagementCommand.Uninstall)]
  [InlineData("--start", ManagementCommand.Start)]
  [InlineData("--stop", ManagementCommand.Stop)]
  [InlineData("--restart", ManagementCommand.Restart)]
  [InlineData("--status", ManagementCommand.Status)]
  internal void AManagementFlag_IsRecognised(string flag, ManagementCommand expected)
  {
    var line = ManagementCommandLine.Parse([flag]);

    Assert.Equal(expected, line.Command);
    Assert.Null(line.Error);
  }

  [Fact]
  public void OtherArguments_AreLeftToTheProgram()
  {
    var line = ManagementCommandLine.Parse(["--data", "D:\\Data", "start"]);

    Assert.Null(line.Command);
    Assert.Null(line.Error);
    Assert.Equal(["--data", "D:\\Data", "start"], line.ProgramArguments);
  }

  [Fact]
  public void ArgumentsGivenWithInstall_AreKeptInOrder()
  {
    var line = ManagementCommandLine.Parse(["--data", "D:\\Data", "--install", "--verbose"]);

    Assert.Equal(ManagementCommand.Install, line.Command);
    Assert.Equal(["--data", "D:\\Data", "--verbose"], line.ProgramArguments);
  }

  [Fact]
  public void TwoDifferentManagementFlags_AreRefused()
  {
    var line = ManagementCommandLine.Parse(["--stop", "--uninstall"]);

    Assert.Null(line.Command);
    Assert.Contains("--stop, --uninstall", line.Error, StringComparison.Ordinal);
  }

  [Fact]
  public void ArgumentsGivenWithAnyOtherFlag_AreRefused()
  {
    var line = ManagementCommandLine.Parse(["--restart", "--data", "D:\\Data"]);

    Assert.Null(line.Command);
    Assert.Contains("--data D:\\Data", line.Error, StringComparison.Ordinal);
  }
}
