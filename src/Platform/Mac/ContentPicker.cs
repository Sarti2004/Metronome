using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Magnifier.Platform.Mac;

/// <summary>A window the user chose in the system picker, with its filter held retained.</summary>
internal sealed record PickedWindow(nint Filter, uint WindowId, int OwnerPid);

/// <summary>
/// The system's window picker. Choosing a window there is itself the user's consent, so capturing it needs no
/// Screen Recording grant. Its callbacks arrive on an arbitrary thread, and whatever they hand over has to be
/// retained before they return. Only one picker exists in a process, hence the static routing.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe class ContentPicker
{
	private const nuint ModeSingleWindow = 1;

	private static readonly Lazy<nint> Observer = new(CreateObserver);
	private static Action<nint>? _picked;
	private static Action? _dismissed;
	private static bool _configured;

	public static bool IsAvailable => Objc.TryClass("SCContentSharingPicker") != 0;

	/// <summary>
	/// Opens the picker. <paramref name="picked"/> receives a retained filter it then owns, and can fire again if
	/// the user changes the selection from the system's menu bar control. Main thread only.
	/// </summary>
	public static void Present(Action<nint> picked, Action dismissed)
	{
		using var pool = new AutoreleaseScope();
		_picked = picked;
		_dismissed = dismissed;

		var picker = Objc.Send(Objc.Class("SCContentSharingPicker"), Objc.Sel("sharedPicker"));
		if (!_configured)
		{
			_configured = true;
			var configuration = Objc.Send(Objc.Send(Objc.Class("SCContentSharingPickerConfiguration"), Objc.Sel("alloc")), Objc.Sel("init"));
			Objc.SendVoid(configuration, Objc.Sel("setAllowedPickerModes:"), ModeSingleWindow);
			Objc.SendVoid(picker, Objc.Sel("setDefaultConfiguration:"), configuration);
			Objc.Release(configuration);
			Objc.SendVoid(picker, Objc.Sel("addObserver:"), Observer.Value);
		}

		Objc.SendVoid(picker, Objc.Sel("setActive:"), true);
		Objc.SendVoid(picker, Objc.Sel("present"));
	}

	/// <summary>Closes the picker if it is open. Main thread only.</summary>
	public static void Dismiss()
	{
		using var pool = new AutoreleaseScope();
		Objc.SendVoid(Objc.Send(Objc.Class("SCContentSharingPicker"), Objc.Sel("sharedPicker")), Objc.Sel("setActive:"), false);
	}

	/// <summary>
	/// Works out which window a filter shows. Before macOS 15.2 a filter does not say, so the window is matched by
	/// the size of its content, front to back, which can only go wrong between identically sized windows.
	/// </summary>
	public static bool TryResolveWindow(nint filter, out uint windowId, out int ownerPid)
	{
		using var pool = new AutoreleaseScope();
		windowId = 0;
		ownerPid = 0;

		if (Objc.SendBool(filter, Objc.Sel("respondsToSelector:"), Objc.Sel("includedWindows")))
		{
			var windows = Objc.Send(filter, Objc.Sel("includedWindows"));
			if (windows != 0 && Objc.SendLong(windows, Objc.Sel("count")) == 1)
			{
				var window = Objc.Send(windows, Objc.Sel("objectAtIndex:"), (nuint)0);
				windowId = Objc.SendUInt(window, Objc.Sel("windowID"));
				if (WindowServer.TryGetInfo(windowId, out var info))
				{
					ownerPid = info.OwnerPid;
					return true;
				}
			}
		}

		var content = Objc.SendRect(filter, Objc.Sel("contentRect"));
		return WindowServer.TryFindBySize(content.Width, content.Height, out windowId, out ownerPid);
	}

	private static nint CreateObserver()
	{
		var cls = Objc.objc_allocateClassPair(Objc.Class("NSObject"), "MagnifierPickerObserver", 0);
		Objc.class_addMethod(cls, Objc.Sel("contentSharingPicker:didUpdateWithFilter:forStream:"),
			(nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnPicked, "v@:@@@");
		Objc.class_addMethod(cls, Objc.Sel("contentSharingPicker:didCancelForStream:"),
			(nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&OnCancelled, "v@:@@");
		Objc.class_addMethod(cls, Objc.Sel("contentSharingPickerStartDidFailWithError:"),
			(nint)(delegate* unmanaged<nint, nint, nint, void>)&OnFailed, "v@:@");

		// As for the stream output, the protocol has no runtime metadata to adopt.
		Objc.class_addMethod(cls, Objc.Sel("conformsToProtocol:"),
			(nint)(delegate* unmanaged<nint, nint, nint, byte>)&ConformsToProtocol, "c@:@");
		Objc.objc_registerClassPair(cls);
		return Objc.Send(Objc.Send(cls, Objc.Sel("alloc")), Objc.Sel("init"));
	}

	[UnmanagedCallersOnly]
	private static byte ConformsToProtocol(nint self, nint selector, nint protocol) => 1;

	[UnmanagedCallersOnly]
	private static void OnPicked(nint self, nint selector, nint picker, nint filter, nint stream)
	{
		try
		{
			var retained = Objc.Retain(filter);
			if (_picked is { } picked)
			{
				picked(retained);
			}
			else
			{
				Objc.Release(retained);
			}
		}
		catch (Exception ex)
		{
			// Nothing above a native callback can catch this, and letting it escape ends the process.
			Console.Error.WriteLine(ex);
		}
	}

	[UnmanagedCallersOnly]
	private static void OnCancelled(nint self, nint selector, nint picker, nint stream) => NotifyDismissed();

	[UnmanagedCallersOnly]
	private static void OnFailed(nint self, nint selector, nint error)
	{
		try
		{
			Console.Error.WriteLine($"The window picker could not start: {ObjcBlock.ReadError(error)}");
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine(ex);
		}

		NotifyDismissed();
	}

	private static void NotifyDismissed()
	{
		try
		{
			_dismissed?.Invoke();
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine(ex);
		}
	}
}
