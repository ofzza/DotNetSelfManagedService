namespace Ofzza.SelfManagedService.Tests;

public sealed class ApprovedCopyTests
{
  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();

  // The prompt cannot be tested automatically, but everything around it can.
  [Fact]
  public async Task WhatTheCopySays_ArrivesInTheRightPlace_WithItsExitCode()
  {
    IReadOnlyList<string> seen = [];
    var couldAskAgain = true;

    var exitCode = await ApprovedCopy.RunAsync(["--stop", "--instance", "test"], all => Task.Run(() =>
    {
      var (arguments, environment) = ApprovedCopy.Connect([.. all], new());
      (seen, couldAskAgain) = (arguments, environment.CanAskForApproval);
      environment.Output.WriteLine("It has stopped. č ž đ");
      environment.Error.WriteLine("Two\nlines");
      // The program can write in any way it likes from its callbacks.
      environment.Error.Write("in ");
      environment.Error.Write("{0} parts", 2);
      environment.Error.Flush();
      // Ending the program closes the connection.
      environment.Output.Dispose();
      return 7;
    }), _output, _error).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

    Assert.Equal(7, exitCode);
    Assert.Equal(["--stop", "--instance", "test"], seen);
    Assert.False(couldAskAgain);
    Assert.Equal("It has stopped. č ž đ\n", _output.ToString().ReplaceLineEndings("\n"));
    Assert.Equal("Two\nlines\nin 2 parts\n", _error.ToString().ReplaceLineEndings("\n"));
  }

  [Fact]
  public async Task ACopyThatEndsWithoutConnecting_IsNotWaitedFor()
  {
    Assert.Equal(3, await ApprovedCopy.RunAsync([], _ => Task.FromResult(3), _output, _error).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
    Assert.Contains("did not report", _error.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task ACopyThatCannotBeStarted_IsReported() =>
    await Assert.ThrowsAsync<ServiceManagerException>(() => ApprovedCopy.RunAsync([], _ => Task.FromException<int>(new ServiceManagerException("declined")), _output, _error));

  [Fact]
  public void AnyOtherProgram_KeepsItsArgumentsAndTerminal()
  {
    var before = new ProgramEnvironment { Output = _output };

    var (arguments, after) = ApprovedCopy.Connect(["--install", "--port", "80"], before);

    Assert.Equal(["--install", "--port", "80"], arguments);
    Assert.Same(before, after);
  }
}
