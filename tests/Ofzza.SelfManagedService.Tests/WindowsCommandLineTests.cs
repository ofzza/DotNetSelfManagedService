using System.Runtime.InteropServices;

namespace Ofzza.SelfManagedService.Tests;

public sealed class WindowsCommandLineTests
{
  private const string Program = @"C:\Program Files\Example\example.exe";

  [Theory]
  [InlineData("--data", "--data")]
  [InlineData(@"D:\Data\", @"D:\Data\")]
  [InlineData("", "\"\"")]
  [InlineData(@"D:\My Data", "\"D:\\My Data\"")]
  [InlineData(@"D:\My Data\", "\"D:\\My Data\\\\\"")]
  [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
  [InlineData("a\\\"b", "\"a\\\\\\\"b\"")]
  public void AnArgument_IsQuotedOnlyWhenNeeded(string argument, string expected) =>
    Assert.Equal($"\"{Program}\" {expected}", WindowsCommandLine.Join(Program, [argument]));

  // An unquoted path with a space lets Windows start C:\Program.exe instead.
  [Fact]
  public void TheProgram_IsAlwaysQuoted() =>
    Assert.Equal($"\"{Program}\"", WindowsCommandLine.Join(Program, []));

  [Fact(Skip = "Asks Windows to take the command line apart", SkipUnless = nameof(IsWindows))]
  public void Windows_ReadsTheSameArgumentsBack()
  {
    string[] arguments = ["--data", @"D:\My Data\", "", "say \"hi\"", "a\\\"b", @"\\server\share\", "tab\there", "ž"];

    Assert.Equal([Program, .. arguments], Split(WindowsCommandLine.Join(Program, arguments)));
  }

  public static bool IsWindows => OperatingSystem.IsWindows();

  private static string[] Split(string commandLine)
  {
    var array = CommandLineToArgvW(commandLine, out var count);
    try
    {
      return [.. Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(array, i * IntPtr.Size))!)];
    }
    finally
    {
      Marshal.FreeHGlobal(array);
    }
  }

  [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
  private static extern nint CommandLineToArgvW(string commandLine, out int count);
}
