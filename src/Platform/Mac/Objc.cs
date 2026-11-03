using System.Runtime.InteropServices;
using System.Runtime.Versioning;

#pragma warning disable CA2101 // Every string parameter is marshalled explicitly as UTF-8.

namespace Magnifier.Platform.Mac;

[StructLayout(LayoutKind.Sequential)]
internal struct CGPoint
{
	public double X;
	public double Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CGRect(double x, double y, double width, double height)
{
	public double X = x;
	public double Y = y;
	public double Width = width;
	public double Height = height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CMTime
{
	public long Value;
	public int Timescale;
	public uint Flags;
	public long Epoch;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CGSize
{
	public double Width;
	public double Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MTLClearColor
{
	public double Red;
	public double Green;
	public double Blue;
	public double Alpha;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MTLViewport
{
	public double OriginX;
	public double OriginY;
	public double Width;
	public double Height;
	public double ZNear;
	public double ZFar;
}

/// <summary>
/// Typed entry points into the Objective-C runtime. There is deliberately no binding library behind this:
/// Microsoft.macOS needs the native launcher of a net-macos app and fails under the plain dotnet host plugins run
/// on. Every overload of objc_msgSend is one call shape, and a shape that does not match its selector crashes the
/// process, so keep them here and cover every selector in MacBindingTests. These overloads assume arm64, where
/// objc_msgSend also returns structs; the manifest declares no x64 macOS entrypoint.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class Objc
{
	private const string Lib = "/usr/lib/libobjc.A.dylib";

	static Objc()
	{
		NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
		NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");
		NativeLibrary.Load("/System/Library/Frameworks/Metal.framework/Metal");
		NativeLibrary.Load("/System/Library/Frameworks/ScreenCaptureKit.framework/ScreenCaptureKit");
	}

	/// <summary>Looks up a class, throwing instead of letting messages to nil silently do nothing.</summary>
	public static nint Class(string name)
	{
		var handle = objc_getClass(name);
		return handle != 0 ? handle : throw new InvalidOperationException($"Objective-C class {name} is not available.");
	}

	/// <summary>Looks up a class that older systems may not have, returning zero when they do not.</summary>
	public static nint TryClass(string name) => objc_getClass(name);

	public static nint Sel(string name) => sel_registerName(name);

	public static string? ToManagedString(nint nsString)
		=> nsString == 0 ? null : Marshal.PtrToStringUTF8(Send(nsString, Sel("UTF8String")));

	public static nint Retain(nint value) => value == 0 ? 0 : Send(value, Sel("retain"));

	public static void Release(nint value)
	{
		if (value != 0)
		{
			SendVoid(value, Sel("release"));
		}
	}

	[DllImport(Lib)]
	private static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

	[DllImport(Lib)]
	private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

	[DllImport(Lib)]
	public static extern nint objc_allocateClassPair(nint superclass, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint extraBytes);

	[DllImport(Lib)]
	public static extern void objc_registerClassPair(nint cls);

	[DllImport(Lib)]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool class_addMethod(nint cls, nint selector, nint implementation, [MarshalAs(UnmanagedType.LPUTF8Str)] string types);

	[DllImport(Lib)]
	public static extern nint objc_autoreleasePoolPush();

	[DllImport(Lib)]
	public static extern void objc_autoreleasePoolPop(nint pool);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nint a);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nint a, nint b, nint c);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nuint index);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, CGRect rect, nuint style, nuint backing, [MarshalAs(UnmanagedType.I1)] bool defer);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, [MarshalAs(UnmanagedType.I1)] bool a, [MarshalAs(UnmanagedType.I1)] bool b, nint handler);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint SendString(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nint a, nint b, out nint error);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nint a, out nint error);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nuint format, nuint width, nuint height, [MarshalAs(UnmanagedType.I1)] bool mipmapped);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint Send(nint receiver, nint selector, nint a, nint b, nuint c);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern nint SendCreateEvent(nint receiver, nint selector, nuint type, CGPoint location, nuint flags, double timestamp, long window, nint context, short subtype, long data1, long data2);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nint a);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nint a, nint b);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nint a, [MarshalAs(UnmanagedType.I1)] bool b);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, [MarshalAs(UnmanagedType.I1)] bool value);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, long value);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nuint value);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, uint value);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, double value);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, CGRect rect);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, CGRect rect, [MarshalAs(UnmanagedType.I1)] bool display);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, CMTime time);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, CGSize size);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, MTLClearColor color);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, MTLViewport viewport);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nint a, nuint index);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nint a, nuint length, nuint index);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern void SendVoid(nint receiver, nint selector, nuint a, nuint b, nuint c);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool SendBool(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool SendBool(nint receiver, nint selector, nint a);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool SendBool(nint receiver, nint selector, nint output, long type, nint queue, out nint error);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern long SendLong(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern long SendLong(nint receiver, nint selector, CGPoint point, long below);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern uint SendUInt(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern int SendInt(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern double SendDouble(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern CGPoint SendPoint(nint receiver, nint selector);

	[DllImport(Lib, EntryPoint = "objc_msgSend")]
	public static extern CGRect SendRect(nint receiver, nint selector);
}

/// <summary>
/// An autorelease pool for one synchronous stretch of native calls. Never hold one across an await: a pool has to
/// be popped on the thread that pushed it.
/// </summary>
[SupportedOSPlatform("macos")]
internal readonly ref struct AutoreleaseScope()
{
	private readonly nint _pool = Objc.objc_autoreleasePoolPush();

	public void Dispose() => Objc.objc_autoreleasePoolPop(_pool);
}
