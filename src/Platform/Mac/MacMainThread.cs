using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Magnifier.Platform.Mac;

/// <summary>
/// Owns the process's real main thread, which AppKit requires. The thread only waits until the first lens is
/// requested, so a plugin nobody presses, a conformance run included, never connects to the window server.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe class MacMainThread
{
	private const long ActivationPolicyAccessory = 1;
	private const nuint ApplicationDefinedEvent = 15;

	private static readonly ManualResetEventSlim Wake = new();
	private static readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private static nint _application;

	/// <summary>Occupies the calling thread, which has to be the main one, until <paramref name="running"/> ends.</summary>
	public static void Run(Task running)
	{
		_ = running.ContinueWith(_ => Shutdown(), TaskScheduler.Default);

		Wake.Wait();
		if (running.IsCompleted)
		{
			return;
		}

		using (new AutoreleaseScope())
		{
			_application = Objc.Send(Objc.Class("NSApplication"), Objc.Sel("sharedApplication"));

			// No Dock icon and no menu bar: the plugin stays a background process that happens to own one window.
			Objc.SendVoid(_application, Objc.Sel("setActivationPolicy:"), ActivationPolicyAccessory);
		}

		// Queued now and served by the run loop below, so whoever awaits Ready knows the loop is really turning.
		Post(() => Ready.TrySetResult());
		Objc.SendVoid(_application, Objc.Sel("run"));
	}

	/// <summary>Starts AppKit if nothing has yet. Safe to call repeatedly.</summary>
	public static Task EnsureStartedAsync()
	{
		Wake.Set();
		return Ready.Task;
	}

	public static void Post(Action action)
	{
		var context = GCHandle.ToIntPtr(GCHandle.Alloc(action));
		NativeApi.dispatch_async_f(NativeApi.MainQueue, context, (nint)(delegate* unmanaged<nint, void>)&RunPosted);
	}

	public static Task InvokeAsync(Action action)
		=> InvokeAsync<object?>(() =>
		{
			action();
			return null;
		});

	public static Task<T> InvokeAsync<T>(Func<T> function)
	{
		var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		Post(() =>
		{
			try
			{
				completion.TrySetResult(function());
			}
			catch (Exception ex)
			{
				completion.TrySetException(ex);
			}
		});
		return completion.Task;
	}

	private static void Shutdown()
	{
		var started = Wake.IsSet;
		Wake.Set();
		if (started)
		{
			Post(Stop);
		}
	}

	private static void Stop()
	{
		if (_application == 0)
		{
			return;
		}

		using var pool = new AutoreleaseScope();
		Objc.SendVoid(_application, Objc.Sel("stop:"), (nint)0);

		// stop: only takes effect once the loop has handled one more event.
		var wakeUp = Objc.SendCreateEvent(
			Objc.Class("NSEvent"),
			Objc.Sel("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"),
			ApplicationDefinedEvent, default, 0, 0, 0, 0, 0, 0, 0);
		Objc.SendVoid(_application, Objc.Sel("postEvent:atStart:"), wakeUp, true);
	}

	[UnmanagedCallersOnly]
	private static void RunPosted(nint context)
	{
		var handle = GCHandle.FromIntPtr(context);
		var action = (Action?)handle.Target;
		handle.Free();
		try
		{
			using var pool = new AutoreleaseScope();
			action?.Invoke();
		}
		catch (Exception ex)
		{
			// Nothing above a native callback can catch this, and letting it escape ends the process.
			Console.Error.WriteLine(ex);
		}
	}
}
