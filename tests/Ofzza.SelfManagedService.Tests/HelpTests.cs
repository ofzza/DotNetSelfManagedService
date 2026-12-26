namespace Ofzza.SelfManagedService.Tests;

public sealed class HelpTests
{
  private static readonly ServiceDefinition Definition = new() { Name = "example", Account = ServiceAccount.Limited };

  private readonly StringWriter _output = new();
  private readonly StringWriter _error = new();
  private readonly FakeServiceManager _services = new();

  private async Task<string> Run(int exitCode, ServiceDefinition definition, bool allowSlash, params string[] args)
  {
    var actual = await ServiceProgram.RunAsync(args, ManagedProgram.From(definition, (_, _) => Assert.Fail("The work was set up.")),
      new() { Services = _services, ProgramPath = "tool.exe", AllowSlash = allowSlash, Output = _output, Error = _error }, TestContext.Current.CancellationToken);
    Assert.Equal(exitCode, actual);
    Assert.Empty(_services.Calls);
    return _output.ToString();
  }

  [Theory]
  [InlineData("--help")]
  [InlineData("-Help")]
  [InlineData("-h")]
  [InlineData("-?")]
  [InlineData("/?")]
  [InlineData("--install", "--help")]
  [InlineData("--install", "--stop", "-h")]
  [InlineData("--instance", "--help")]
  [InlineData("--port", "80", "/HELP")]
  public async Task Help_WinsOverEverythingElse(params string[] args) =>
    Assert.Contains("Usage: tool [flag]", await Run(ExitCodes.Done, Definition with { AllowInstances = true }, allowSlash: true, args), StringComparison.Ordinal);

  [Fact]
  public void WithoutSlashFlags_TheyBelongToTheProgram()
  {
    var line = ManagementCommandLine.Parse(["/?", "/help"], ManagedProgram.From(Definition, (_, _) => { }), allowSlash: false);

    Assert.Null(line.Command);
    Assert.Equal(["/?", "/help"], line.ProgramArguments);
  }

  // These only look like the flag, and a program may use them.
  [Theory]
  [InlineData("help")]
  [InlineData("h")]
  [InlineData("?")]
  [InlineData("--help=topic")]
  [InlineData("--helper")]
  public void OtherArguments_AreNoHelp(string argument) =>
    Assert.Equal([argument], ManagementCommandLine.Parse([argument], ManagedProgram.From(Definition, (_, _) => { }), allowSlash: true).ProgramArguments);

  [Fact]
  public async Task OnlyWhatTheProgramSupports_IsShown()
  {
    var text = await Run(ExitCodes.Done, Definition, allowSlash: false, "--help");

    Assert.StartsWith("example", text, StringComparison.Ordinal);
    Assert.Contains("a limited account", text, StringComparison.Ordinal);
    Assert.DoesNotContain("--instance", text, StringComparison.Ordinal);
    Assert.DoesNotContain("/install", text, StringComparison.Ordinal);
    Assert.DoesNotContain("Arguments,", text, StringComparison.Ordinal);
  }

  [Fact]
  public async Task WhatTheAuthorDescribes_IsShown()
  {
    var definition = Definition with { DisplayName = "Example service", Description = "Shows things.", AllowInstances = true, ArgumentsHelp = "  --port <n>  The port\n", Account = ServiceAccount.FullRights };

    var text = await Run(ExitCodes.Done, definition, allowSlash: true, "--help");

    foreach (var part in (string[])["Example service", "Shows things.", "--instance <name>", "/install", "full rights", "  --port <n>  The port"])
    {
      Assert.Contains(part, text, StringComparison.Ordinal);
    }
  }

  // A flag that is added later must not be forgotten here.
  [Fact]
  public async Task EveryManagementFlag_IsShown()
  {
    var text = await Run(ExitCodes.Done, Definition, allowSlash: false, "--help");

    Assert.All(Enum.GetValues<ManagementCommand>(), c => Assert.Contains($"  {ManagementCommandLine.FlagOf(c)} ", text, StringComparison.Ordinal));
  }

  [Fact]
  public async Task ARefusedCommandLine_NamesTheHelp()
  {
    await Run(ExitCodes.WrongUse, Definition, allowSlash: false, "--start", "--stop");

    Assert.Contains("--help", _error.ToString(), StringComparison.Ordinal);
  }
}
