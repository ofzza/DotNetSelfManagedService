using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace Ofzza.SelfManagedService;

/// <summary>
/// The connection between a program and the copy of itself that was approved to run with administrator rights.
/// The copy has no terminal of its own, so it sends every line it writes to the program that started it.
/// </summary>
/// <remarks>Only text goes through it, and only in one direction, so the program cannot make the copy do anything.</remarks>
internal static class ApprovedCopy
{
  private const string Flag = "--self-managed-service-report-to";
  private static readonly TimeSpan ConnectionDelay = TimeSpan.FromMilliseconds(500);
  private const char OutputMark = 'O';
  private const char ErrorMark = 'E';

  /// <summary>Starts the copy with <paramref name="start"/>, passes on what it says, and returns its exit code.</summary>
  /// <param name="arguments">What the copy has to do.</param>
  /// <param name="start">Starts the program with the given arguments. Returns a task that ends with its exit code.</param>
  /// <param name="output">Where its results go.</param>
  /// <param name="error">Where its problems go.</param>
  public static async Task<int> RunAsync(IReadOnlyList<string> arguments, Func<IReadOnlyList<string>, Task<int>> start, TextWriter output, TextWriter error)
  {
    var name = $"self-managed-service-{Guid.NewGuid():N}";
    using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
    var connection = pipe.WaitForConnectionAsync();
    var exitCode = start([Flag, name, .. arguments]);
    // A copy that fails before it connects must not be waited for forever. But one that was just quick has
    // connected, even when its end is noticed first, and what it said is still waiting to be read.
    await Task.WhenAny(connection, exitCode);
    if (await Task.WhenAny(connection, Task.Delay(ConnectionDelay)) == connection)
    {
      using var reader = new StreamReader(pipe, Encoding.UTF8);
      while (await reader.ReadLineAsync() is { } line)
      {
        if (line.Length > 0)
        {
          (line[0] == ErrorMark ? error : output).WriteLine(line[1..]);
        }
      }
    }
    else if (!exitCode.IsFaulted)
    {
      error.WriteLine("The copy with administrator rights did not report what it has done. Use --status to see the result.");
    }
    return await exitCode;
  }

  /// <summary>Recognises that this is the copy, and takes what is meant for the connection out of the arguments.</summary>
  public static (string[] Arguments, ProgramEnvironment Environment) Connect(string[] arguments, ProgramEnvironment environment)
  {
    if (arguments is not [Flag, var name, .. var rest])
    {
      return (arguments, environment);
    }
    if (OperatingSystem.IsWindows())
    {
      WindowsHiddenStart.EndWithFirstWindow();
    }
    // Identification: the other side can see who connects, but cannot act with the rights of this side.
    var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
    StreamWriter? writer = null;
    try
    {
      pipe.Connect(TimeSpan.FromSeconds(10));
      writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
    }
    catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
    {
      // It was approved, so it still does what it was started for. The exit code tells whether that worked.
    }
    return (rest, environment with { CanAskForApproval = false, Output = new MarkedWriter(writer, OutputMark), Error = new MarkedWriter(writer, ErrorMark) });
  }

  /// <summary>Sends whole lines, each with a mark that says where it belongs.</summary>
  private sealed class MarkedWriter(StreamWriter? writer, char mark) : TextWriter
  {
    private readonly StringBuilder _line = new();

    public override Encoding Encoding => Encoding.UTF8;

    // Everything else that a writer can do ends up here.
    public override void Write(char value)
    {
      if (value == '\n')
      {
        Send();
      }
      else if (value != '\r')
      {
        _line.Append(value);
      }
    }

    public override void Flush()
    {
      if (_line.Length > 0)
      {
        Send();
      }
    }

    protected override void Dispose(bool disposing)
    {
      if (disposing)
      {
        Flush();
        writer?.Dispose();
      }
      base.Dispose(disposing);
    }

    private void Send()
    {
      try
      {
        writer?.WriteLine(mark + _line.ToString());
      }
      catch (IOException)
      {
        // The program that started this copy has ended. That is no reason to stop halfway.
      }
      _line.Clear();
    }
  }
}
