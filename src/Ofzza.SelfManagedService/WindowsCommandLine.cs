using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Ofzza.SelfManagedService;

/// <summary>
/// Joins a program and its arguments into the single string Windows stores for a service, so that the program
/// gets exactly the same arguments back.
/// </summary>
internal static class WindowsCommandLine
{
  /// <remarks>
  /// The program is always quoted. Without quotes, Windows would try to start <c>C:\Program.exe</c> for a
  /// program in <c>C:\Program Files</c>, which is a well-known way to take over a service.
  /// </remarks>
  public static string Join(string programPath, IEnumerable<string> arguments) =>
    string.Join(' ', arguments.Select(Quote).Prepend($"\"{programPath}\""));

  /// <summary>Takes a command line apart in the same way as Windows does for the program.</summary>
  [SupportedOSPlatform("windows")]
  public static string[] Split(string commandLine)
  {
    var array = CommandLineToArgvW(commandLine, out var count);
    if (array == 0)
    {
      throw new Win32Exception();
    }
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

  /// <summary>
  /// Backslashes only have a special meaning before a quote, where each one has to be doubled. That includes
  /// the closing quote, for an argument that ends with a backslash such as a folder.
  /// </summary>
  private static string Quote(string argument)
  {
    if (argument.Length > 0 && !argument.AsSpan().ContainsAny(" \t\n\v\""))
    {
      return argument;
    }
    var quoted = new StringBuilder("\"");
    var backslashes = 0;
    foreach (var c in argument)
    {
      if (c == '\\')
      {
        backslashes++;
        continue;
      }
      quoted.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes).Append(c);
      backslashes = 0;
    }
    return quoted.Append('\\', backslashes * 2).Append('"').ToString();
  }
}
