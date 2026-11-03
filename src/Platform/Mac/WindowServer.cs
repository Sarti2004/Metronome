using System.Runtime.Versioning;
using Magnifier.Lens;

namespace Magnifier.Platform.Mac;

internal readonly record struct WindowInfo(int OwnerPid, long Layer, LensRect Bounds);

/// <summary>Asks the window server about windows. None of this needs Screen Recording.</summary>
[SupportedOSPlatform("macos")]
internal static unsafe class WindowServer
{
	/// <summary>Layer of ordinary document windows; menus, popovers and panels sit on higher ones.</summary>
	public const long NormalLayer = 0;

	private const uint ListOnScreenOnly = 1 << 0;
	private const uint ListExcludeDesktopElements = 1 << 4;
	private const double SizeTolerance = 1;

	/// <summary>Reads the pointer in global points with a top-left origin, the convention of window bounds.</summary>
	public static LensPoint PointerLocation(out CGPoint cocoaLocation)
	{
		cocoaLocation = Objc.SendPoint(Objc.Class("NSEvent"), Objc.Sel("mouseLocation"));
		return new LensPoint(cocoaLocation.X, PrimaryDisplayHeight() - cocoaLocation.Y);
	}

	public static double PrimaryDisplayHeight() => NativeApi.CGDisplayBounds(NativeApi.CGMainDisplayID()).Height;

	/// <summary>The topmost window at a point, looking only below <paramref name="below"/> when it is not zero.</summary>
	public static uint WindowAt(CGPoint cocoaLocation, long below)
		=> (uint)Objc.SendLong(Objc.Class("NSWindow"), Objc.Sel("windowNumberAtPoint:belowWindowWithWindowNumber:"), cocoaLocation, below);

	/// <summary>The frontmost ordinary on-screen window of the given size.</summary>
	public static bool TryFindBySize(double width, double height, out uint windowId, out int ownerPid)
	{
		windowId = 0;
		ownerPid = 0;
		var windows = NativeApi.CGWindowListCopyWindowInfo(ListOnScreenOnly | ListExcludeDesktopElements, 0);
		if (windows == 0)
		{
			return false;
		}

		try
		{
			var count = NativeApi.CFArrayGetCount(windows);
			for (long index = 0; index < count; index++)
			{
				var window = NativeApi.CFArrayGetValueAtIndex(windows, index);
				if (NativeApi.TryReadRect(window, NativeApi.WindowBoundsKey, out var bounds)
					&& Math.Abs(bounds.Width - width) <= SizeTolerance
					&& Math.Abs(bounds.Height - height) <= SizeTolerance
					&& NativeApi.TryReadNumber(window, NativeApi.WindowLayerKey, out long layer)
					&& layer == NormalLayer
					&& NativeApi.TryReadNumber(window, NativeApi.WindowNumberKey, out long number)
					&& NativeApi.TryReadNumber(window, NativeApi.WindowOwnerPidKey, out long pid))
				{
					windowId = (uint)number;
					ownerPid = (int)pid;
					return true;
				}
			}

			return false;
		}
		finally
		{
			NativeApi.CFRelease(windows);
		}
	}

	public static bool TryGetInfo(uint windowId, out WindowInfo info)
	{
		info = default;
		var value = (nint)windowId;
		var ids = NativeApi.CFArrayCreate(0, &value, 1, 0);
		if (ids == 0)
		{
			return false;
		}

		var descriptions = NativeApi.CGWindowListCreateDescriptionFromArray(ids);
		NativeApi.CFRelease(ids);
		if (descriptions == 0)
		{
			return false;
		}

		try
		{
			if (NativeApi.CFArrayGetCount(descriptions) == 0)
			{
				return false;
			}

			var description = NativeApi.CFArrayGetValueAtIndex(descriptions, 0);
			if (!NativeApi.TryReadNumber(description, NativeApi.WindowOwnerPidKey, out long pid)
				|| !NativeApi.TryReadRect(description, NativeApi.WindowBoundsKey, out var bounds))
			{
				return false;
			}

			NativeApi.TryReadNumber(description, NativeApi.WindowLayerKey, out long layer);
			info = new WindowInfo((int)pid, layer, new LensRect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
			return true;
		}
		finally
		{
			NativeApi.CFRelease(descriptions);
		}
	}
}
