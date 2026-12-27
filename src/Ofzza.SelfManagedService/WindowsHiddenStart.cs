using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ofzza.SelfManagedService;

/// <summary>
/// The approved copy is started hidden, so that no empty terminal appears. But Windows then also hides the first
/// ordinary window that the program opens itself, such as one that asks for a password, and it would wait there
/// forever.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsHiddenStart
{
  /// <summary>
  /// Uses up that first time with a window nobody needs. Only an ordinary one with a frame counts, and not a
  /// popup or one that belongs to another window.
  /// </summary>
  public static void EndWithFirstWindow()
  {
    var window = CreateWindowExW(0, "STATIC", null, OrdinaryWindow, OutOfSight, OutOfSight, 1, 1, 0, 0, 0, 0);
    if (window != 0)
    {
      _ = ShowWindow(window, ShowNormal);
      _ = DestroyWindow(window);
    }
  }

  private const uint OrdinaryWindow = 0x00CF0000;
  private const int OutOfSight = -32000;
  private const int ShowNormal = 1;

  [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern nint CreateWindowExW(uint extendedStyle, string kind, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool ShowWindow(nint window, int command);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool DestroyWindow(nint window);
}
