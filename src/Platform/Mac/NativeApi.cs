using System.Runtime.InteropServices;
using System.Runtime.Versioning;

#pragma warning disable CA2101 // Every string parameter is marshalled explicitly as UTF-8.

namespace Magnifier.Platform.Mac;

/// <summary>The plain C functions and exported constants of the system frameworks the lens uses.</summary>
[SupportedOSPlatform("macos")]
internal static class NativeApi
{
	public const int CFNumberSInt64Type = 4;
	public const int CFNumberFloat64Type = 6;

	private const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
	private const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
	private const string CoreMediaLib = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
	private const string CoreVideoLib = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
	private const string IOSurfaceLib = "/System/Library/Frameworks/IOSurface.framework/IOSurface";
	private const string ScreenCaptureKitLib = "/System/Library/Frameworks/ScreenCaptureKit.framework/ScreenCaptureKit";
	private const string MetalLib = "/System/Library/Frameworks/Metal.framework/Metal";
	private const string SystemLib = "/usr/lib/libSystem.B.dylib";

	public static readonly nint WindowOwnerPidKey = Constant(CoreGraphicsLib, "kCGWindowOwnerPID");
	public static readonly nint WindowLayerKey = Constant(CoreGraphicsLib, "kCGWindowLayer");
	public static readonly nint WindowBoundsKey = Constant(CoreGraphicsLib, "kCGWindowBounds");
	public static readonly nint WindowNumberKey = Constant(CoreGraphicsLib, "kCGWindowNumber");
	public static readonly nint ColorSpaceSrgb = Constant(CoreGraphicsLib, "kCGColorSpaceSRGB");
	public static readonly nint FrameStatusKey = Constant(ScreenCaptureKitLib, "SCStreamFrameInfoStatus");
	public static readonly nint FrameContentRectKey = Constant(ScreenCaptureKitLib, "SCStreamFrameInfoContentRect");
	public static readonly nint FrameContentScaleKey = Constant(ScreenCaptureKitLib, "SCStreamFrameInfoContentScale");
	public static readonly nint FrameScaleFactorKey = Constant(ScreenCaptureKitLib, "SCStreamFrameInfoScaleFactor");

	/// <summary>dispatch_get_main_queue() is a macro over this exported object.</summary>
	public static readonly nint MainQueue = NativeLibrary.GetExport(NativeLibrary.Load(SystemLib), "_dispatch_main_q");

	public static readonly nint TimerSourceType = NativeLibrary.GetExport(NativeLibrary.Load(SystemLib), "_dispatch_source_type_timer");

	public static readonly nint MallocBlockClass = NativeLibrary.GetExport(NativeLibrary.Load(SystemLib), "_NSConcreteMallocBlock");

	public static bool TryReadNumber(nint dictionary, nint key, out double value)
	{
		value = 0;
		var number = CFDictionaryGetValue(dictionary, key);
		return number != 0 && CFNumberGetValue(number, CFNumberFloat64Type, out value);
	}

	public static bool TryReadNumber(nint dictionary, nint key, out long value)
	{
		value = 0;
		var number = CFDictionaryGetValue(dictionary, key);
		return number != 0 && CFNumberGetValue(number, CFNumberSInt64Type, out value);
	}

	public static bool TryReadRect(nint dictionary, nint key, out CGRect rect)
	{
		rect = default;
		var value = CFDictionaryGetValue(dictionary, key);
		return value != 0 && CGRectMakeWithDictionaryRepresentation(value, out rect);
	}

	[DllImport(CoreFoundationLib)]
	public static extern nint CFRetain(nint value);

	[DllImport(CoreFoundationLib)]
	public static extern void CFRelease(nint value);

	[DllImport(CoreFoundationLib)]
	public static extern long CFArrayGetCount(nint array);

	[DllImport(CoreFoundationLib)]
	public static extern nint CFArrayGetValueAtIndex(nint array, long index);

	[DllImport(CoreFoundationLib)]
	public static extern unsafe nint CFArrayCreate(nint allocator, nint* values, long count, nint callbacks);

	[DllImport(CoreFoundationLib)]
	public static extern nint CFDictionaryGetValue(nint dictionary, nint key);

	[DllImport(CoreFoundationLib)]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool CFNumberGetValue(nint number, long type, out double value);

	[DllImport(CoreFoundationLib)]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool CFNumberGetValue(nint number, long type, out long value);

	[DllImport(CoreGraphicsLib)]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool CGPreflightScreenCaptureAccess();

	[DllImport(CoreGraphicsLib)]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool CGRequestScreenCaptureAccess();

	[DllImport(CoreGraphicsLib)]
	public static extern nint CGWindowListCreateDescriptionFromArray(nint windowIds);

	[DllImport(CoreGraphicsLib)]
	public static extern nint CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

	[DllImport(CoreGraphicsLib)]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool CGRectMakeWithDictionaryRepresentation(nint dictionary, out CGRect rect);

	[DllImport(CoreGraphicsLib)]
	public static extern uint CGMainDisplayID();

	[DllImport(CoreGraphicsLib)]
	public static extern CGRect CGDisplayBounds(uint display);

	[DllImport(CoreGraphicsLib)]
	public static extern nint CGColorCreateSRGB(double red, double green, double blue, double alpha);

	[DllImport(CoreGraphicsLib)]
	public static extern void CGColorRelease(nint color);

	[DllImport(CoreGraphicsLib)]
	public static extern nint CGColorSpaceCreateWithName(nint name);

	[DllImport(CoreGraphicsLib)]
	public static extern void CGColorSpaceRelease(nint colorSpace);

	[DllImport(MetalLib)]
	public static extern nint MTLCreateSystemDefaultDevice();

	[DllImport(CoreMediaLib)]
	public static extern nint CMSampleBufferGetSampleAttachmentsArray(nint sampleBuffer, [MarshalAs(UnmanagedType.I1)] bool createIfNecessary);

	[DllImport(CoreMediaLib)]
	public static extern nint CMSampleBufferGetImageBuffer(nint sampleBuffer);

	[DllImport(CoreVideoLib)]
	public static extern nint CVPixelBufferGetIOSurface(nint pixelBuffer);

	[DllImport(IOSurfaceLib)]
	public static extern nuint IOSurfaceGetWidth(nint surface);

	[DllImport(IOSurfaceLib)]
	public static extern nuint IOSurfaceGetHeight(nint surface);

	[DllImport(SystemLib, EntryPoint = "_Block_release")]
	public static extern void Block_release(nint block);

	[DllImport(SystemLib)]
	public static extern void dispatch_async_f(nint queue, nint context, nint work);

	[DllImport(SystemLib)]
	public static extern nint dispatch_queue_create([MarshalAs(UnmanagedType.LPUTF8Str)] string label, nint attributes);

	[DllImport(SystemLib)]
	public static extern nint dispatch_source_create(nint type, nuint handle, nuint mask, nint queue);

	[DllImport(SystemLib)]
	public static extern void dispatch_source_set_timer(nint source, ulong start, ulong intervalNanoseconds, ulong leewayNanoseconds);

	[DllImport(SystemLib)]
	public static extern void dispatch_source_set_event_handler_f(nint source, nint handler);

	[DllImport(SystemLib)]
	public static extern void dispatch_source_cancel(nint source);

	[DllImport(SystemLib)]
	public static extern void dispatch_resume(nint source);

	[DllImport(SystemLib)]
	public static extern void dispatch_release(nint value);

	/// <summary>An exported NSString constant is a pointer to the string, so it takes one dereference.</summary>
	private static nint Constant(string library, string symbol)
		=> Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(library), symbol));
}
