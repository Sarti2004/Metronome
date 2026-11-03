using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Magnifier.Platform.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct POINT
{
	public int X;
	public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
	public int Left;
	public int Top;
	public int Right;
	public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE
{
	public int Width;
	public int Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
	public nint Window;
	public uint Message;
	public nuint WParam;
	public nint LParam;
	public uint Time;
	public POINT Point;
	public uint Private;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WNDCLASSEXW
{
	public uint Size;
	public uint Style;
	public nint WindowProcedure;
	public int ClassExtra;
	public int WindowExtra;
	public nint Instance;
	public nint Icon;
	public nint Cursor;
	public nint Background;
	public nint MenuName;
	public nint ClassName;
	public nint SmallIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWM_THUMBNAIL_PROPERTIES
{
	public uint Flags;
	public RECT Destination;
	public RECT Source;
	public byte Opacity;
	public int Visible;
	public int SourceClientAreaOnly;
}

/// <summary>The Win32 and DWM calls the lens uses. All of it works in physical pixels on a DPI-aware thread.</summary>
[SupportedOSPlatform("windows")]
internal static partial class Win32
{
	public const uint ErrorClassAlreadyExists = 1410;
	public const uint WsPopup = 0x80000000;
	public const uint WsExTopmost = 0x00000008;
	public const uint WsExTransparent = 0x00000020;
	public const uint WsExToolWindow = 0x00000080;
	public const uint WsExLayered = 0x00080000;
	public const uint WsExNoActivate = 0x08000000;
	public const uint LayeredAlpha = 0x2;
	public const uint PeekRemove = 0x1;
	public const uint SwpNoActivate = 0x0010;
	public const uint SwpShowWindow = 0x0040;
	public const int ShowHide = 0;
	public const int ExStyleIndex = -20;
	public const uint AncestorRoot = 2;
	public const uint WindowOwner = 4;
	public const uint MonitorNearest = 2;
	public const int MonitorEffectiveDpi = 0;
	public const int ExtendedFrameBounds = 9;
	public const uint ThumbnailDestination = 0x1;
	public const uint ThumbnailSource = 0x2;
	public const uint ThumbnailOpacity = 0x4;
	public const uint ThumbnailVisible = 0x8;
	public const uint ThumbnailClientAreaOnly = 0x10;
	public const double DefaultDpi = 96;

	public static readonly nint Topmost = -1;

	/// <summary>DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2.</summary>
	public static readonly nint PerMonitorAwareV2 = -4;

	public delegate bool EnumWindowsCallback(nint window, nint context);

	[DllImport("user32.dll")]
	public static extern nint SetThreadDpiAwarenessContext(nint context);

	[DllImport("user32.dll", SetLastError = true)]
	public static extern ushort RegisterClassExW(ref WNDCLASSEXW windowClass);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	public static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool DestroyWindow(nint window);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool ShowWindow(nint window, int command);

	[DllImport("user32.dll")]
	public static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool PeekMessageW(out MSG message, nint window, uint filterMin, uint filterMax, uint remove);

	[DllImport("user32.dll")]
	public static extern nint DispatchMessageW(ref MSG message);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool GetCursorPos(out POINT point);

	[DllImport("user32.dll")]
	public static extern nint WindowFromPoint(POINT point);

	[DllImport("user32.dll")]
	public static extern nint GetAncestor(nint window, uint flags);

	[DllImport("user32.dll")]
	public static extern nint GetWindow(nint window, uint command);

	[DllImport("user32.dll")]
	public static extern uint GetWindowThreadProcessId(nint window, out int processId);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	public static extern nint GetWindowLongPtr(nint window, int index);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool GetWindowRect(nint window, out RECT rect);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsWindowVisible(nint window);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsIconic(nint window);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool EnumWindows(EnumWindowsCallback callback, nint context);

	[DllImport("user32.dll")]
	public static extern nint MonitorFromPoint(POINT point, uint flags);

	[DllImport("shcore.dll")]
	public static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

	[DllImport("gdi32.dll")]
	public static extern nint CreateSolidBrush(uint color);

	[DllImport("gdi32.dll")]
	public static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	public static extern nint GetModuleHandleW(string? name);

	[DllImport("dwmapi.dll")]
	public static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);

	[DllImport("dwmapi.dll")]
	public static extern int DwmUnregisterThumbnail(nint thumbnail);

	[DllImport("dwmapi.dll")]
	public static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref DWM_THUMBNAIL_PROPERTIES properties);

	[DllImport("dwmapi.dll")]
	public static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out SIZE size);

	[DllImport("dwmapi.dll")]
	public static extern int DwmGetWindowAttribute(nint window, int attribute, out RECT value, int size);

	[DllImport("dwmapi.dll")]
	public static extern int DwmFlush();
}
