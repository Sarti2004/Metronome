using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Magnifier.Platform.Mac;

/// <summary>An NSError's details, copied out so they outlive the native callback.</summary>
internal readonly record struct NativeError(long Code, string Message)
{
	/// <summary>SCStreamErrorUserDeclined: the user has not allowed Screen Recording.</summary>
	public const long UserDeclined = -3801;

	/// <summary>SCStreamErrorUserStopped: the user ended the capture from the system's menu bar control.</summary>
	public const long UserStopped = -3817;

	public bool IsPermissionDenied => Code == UserDeclined;

	public bool IsStoppedByUser => Code == UserStopped;
}

/// <summary>
/// Builds Objective-C completion blocks by hand, laid out as ordinary reference-counted heap blocks. A framework
/// copies a handler and releases it after calling it, so the block's lifetime belongs to the blocks runtime: it
/// frees the memory and calls <see cref="Dispose"/> when the last reference goes, never the invocation itself.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe class ObjcBlock
{
	private const int NeedsFree = 1 << 24;
	private const int HasCopyDispose = 1 << 25;
	private const int HasSignature = 1 << 30;

	// The reference count lives in the flags' low bits, starting at bit 1, so this is a count of one.
	private const int OneReference = 2;

	private static readonly nint ErrorHandlerDescriptor = CreateDescriptor("v@?@");
	private static readonly nint ResultHandlerDescriptor = CreateDescriptor("v@?@@");

	/// <summary>Runs an API taking a <c>^(NSError *)</c> completion handler; null means it succeeded.</summary>
	public static Task<NativeError?> CompleteAsync(Action<nint> start)
	{
		var completion = new TaskCompletionSource<NativeError?>(TaskCreationOptions.RunContinuationsAsynchronously);
		var block = Create(ErrorHandlerDescriptor, (delegate* unmanaged<Literal*, nint, void>)&InvokeErrorHandler,
			new Action<nint>(error => completion.TrySetResult(ReadError(error))));
		Run(start, block);
		return completion.Task;
	}

	/// <summary>Runs an API taking a <c>^(id result, NSError *)</c> handler, returning the result retained.</summary>
	public static Task<(nint Result, NativeError? Error)> CompleteAsync2(Action<nint> start)
	{
		var completion = new TaskCompletionSource<(nint, NativeError?)>(TaskCreationOptions.RunContinuationsAsynchronously);
		var block = Create(ResultHandlerDescriptor, (delegate* unmanaged<Literal*, nint, nint, void>)&InvokeResultHandler,
			new Action<nint, nint>((result, error) => completion.TrySetResult((Objc.Retain(result), ReadError(error)))));
		Run(start, block);
		return completion.Task;
	}

	public static NativeError? ReadError(nint error)
	{
		if (error == 0)
		{
			return null;
		}

		var message = Objc.ToManagedString(Objc.Send(error, Objc.Sel("localizedDescription")));
		return new NativeError(Objc.SendLong(error, Objc.Sel("code")), message ?? "Unknown error");
	}

	/// <summary>The API takes its own reference if it keeps the handler, so ours ends when the call returns.</summary>
	private static void Run(Action<nint> start, nint block)
	{
		try
		{
			start(block);
		}
		finally
		{
			NativeApi.Block_release(block);
		}
	}

	private static nint Create(nint descriptor, void* invoke, Delegate callback)
	{
		// malloc, which is what the blocks runtime frees this with.
		var block = (Literal*)NativeMemory.AllocZeroed((nuint)sizeof(Literal));
		block->Isa = NativeApi.MallocBlockClass;
		block->Flags = NeedsFree | HasCopyDispose | HasSignature | OneReference;
		block->Invoke = (nint)invoke;
		block->Descriptor = descriptor;
		block->Callback = GCHandle.ToIntPtr(GCHandle.Alloc(callback));
		return (nint)block;
	}

	private static nint CreateDescriptor(string signature)
	{
		var descriptor = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor));
		descriptor->Size = (nuint)sizeof(Literal);
		descriptor->Copy = (nint)(delegate* unmanaged<Literal*, Literal*, void>)&CopyHelper;
		descriptor->Dispose = (nint)(delegate* unmanaged<Literal*, void>)&Dispose;
		descriptor->Signature = Marshal.StringToCoTaskMemUTF8(signature);
		return (nint)descriptor;
	}

	private static TCallback? Callback<TCallback>(Literal* block)
		where TCallback : Delegate
		=> GCHandle.FromIntPtr(block->Callback).Target as TCallback;

	[UnmanagedCallersOnly]
	private static void InvokeErrorHandler(Literal* block, nint error)
	{
		try
		{
			Callback<Action<nint>>(block)?.Invoke(error);
		}
		catch (Exception ex)
		{
			// Nothing above a native callback can catch this, and letting it escape ends the process.
			Console.Error.WriteLine(ex);
		}
	}

	[UnmanagedCallersOnly]
	private static void InvokeResultHandler(Literal* block, nint result, nint error)
	{
		try
		{
			Callback<Action<nint, nint>>(block)?.Invoke(result, error);
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine(ex);
		}
	}

	/// <summary>Only runs when moving a block off the stack, and these start on the heap.</summary>
	[UnmanagedCallersOnly]
	private static void CopyHelper(Literal* destination, Literal* source)
	{
	}

	[UnmanagedCallersOnly]
	private static void Dispose(Literal* block) => GCHandle.FromIntPtr(block->Callback).Free();

	[StructLayout(LayoutKind.Sequential)]
	private struct Literal
	{
		public nint Isa;
		public int Flags;
		public int Reserved;
		public nint Invoke;
		public nint Descriptor;
		public nint Callback;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Descriptor
	{
		public nuint Reserved;
		public nuint Size;
		public nint Copy;
		public nint Dispose;
		public nint Signature;
	}
}
