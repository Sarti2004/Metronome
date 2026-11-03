using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Magnifier.Lens;
using Serilog;

namespace Magnifier.Platform.Mac;

/// <summary>A delivered frame. Holding it keeps the pixel buffer, and so its surface, out of the stream's pool.</summary>
[SupportedOSPlatform("macos")]
internal sealed class CapturedFrame(nint pixelBuffer, nint surface, FrameMetrics metrics)
{
	public nint Surface { get; } = surface;

	public FrameMetrics Metrics { get; } = metrics;

	public void Release() => NativeApi.CFRelease(pixelBuffer);
}

/// <summary>
/// One ScreenCaptureKit stream of one window. Only one exists at a time, which is what lets the output class, a
/// class registered with the Objective-C runtime, find it through a static field.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class WindowCapture
{
	private const uint PixelFormatBgra = 0x42475241; // 'BGRA'
	private const long OutputTypeScreen = 0;
	private const long FrameStatusComplete = 0;
	private const int FramesPerSecond = 60;
	private const long QueueDepth = 5;

	private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);
	private static readonly nint OutputClass = RegisterOutputClass();
	private static volatile WindowCapture? _active;

	private readonly ILogger _logger;
	private readonly nint _configuration;
	private readonly nint _output;
	private readonly nint _queue;
	private nint _stream;
	private CapturedFrame? _pending;
	private nuint _width;
	private nuint _height;
	private bool _loggedFirstFrame;
	private volatile bool _stoppedByItself;
	private volatile bool _stoppedByUser;

	private WindowCapture(uint windowId, ILogger logger)
	{
		WindowId = windowId;
		_logger = logger;
		_configuration = Objc.Send(Objc.Send(Objc.Class("SCStreamConfiguration"), Objc.Sel("alloc")), Objc.Sel("init"));
		_output = Objc.Send(Objc.Send(OutputClass, Objc.Sel("alloc")), Objc.Sel("init"));
		_queue = NativeApi.dispatch_queue_create("com.sarti2004.magnifier.capture", 0);
	}

	public uint WindowId { get; }

	/// <summary>True when the system ended the stream, typically because the window closed.</summary>
	public bool StoppedByItself => _stoppedByItself;

	/// <summary>True when the user ended the capture from the system's menu bar control.</summary>
	public bool StoppedByUser => _stoppedByUser;

	public static async Task<(WindowCapture? Capture, NativeError? Error)> StartAsync(ShareableWindow window, double scale, ILogger logger)
	{
		var filter = Objc.Send(Objc.Send(Objc.Class("SCContentFilter"), Objc.Sel("alloc")), Objc.Sel("initWithDesktopIndependentWindow:"), window.Handle);
		try
		{
			return await StartAsync(filter, window.Id, window.Frame.Width, window.Frame.Height, scale, logger);
		}
		finally
		{
			Objc.Release(filter);
		}
	}

	/// <summary>Captures through an existing filter, which is the only way to reach a window the picker chose.</summary>
	public static async Task<(WindowCapture? Capture, NativeError? Error)> StartAsync(nint filter, uint windowId, double width, double height, double scale, ILogger logger)
	{
		var capture = new WindowCapture(windowId, logger);
		var error = capture.CreateStream(filter, width, height, scale);
		if (error is null)
		{
			_active = capture;
			error = await ObjcBlock.CompleteAsync(block =>
			{
				using var pool = new AutoreleaseScope();
				Objc.SendVoid(capture._stream, Objc.Sel("startCaptureWithCompletionHandler:"), block);
			});
		}

		if (error is null)
		{
			return (capture, null);
		}

		capture.ReleaseResources();
		return (null, error);
	}

	/// <summary>The newest frame not yet taken, or null. Callers own, and have to release, what they get.</summary>
	public CapturedFrame? TakeFrame() => Interlocked.Exchange(ref _pending, null);

	/// <summary>Keeps the output at one pixel per window pixel as the window resizes or changes display.</summary>
	public void SyncSize(double width, double height, double scale)
	{
		var pixelWidth = ToPixels(width, scale);
		var pixelHeight = ToPixels(height, scale);
		if (pixelWidth == _width && pixelHeight == _height)
		{
			return;
		}

		using var pool = new AutoreleaseScope();
		ApplySize(pixelWidth, pixelHeight);
		Objc.SendVoid(_stream, Objc.Sel("updateConfiguration:completionHandler:"), _configuration, (nint)0);
	}

	public async Task StopAsync()
	{
		try
		{
			var stopped = ObjcBlock.CompleteAsync(block =>
			{
				using var pool = new AutoreleaseScope();
				Objc.SendVoid(_stream, Objc.Sel("stopCaptureWithCompletionHandler:"), block);
			});
			var error = await stopped.WaitAsync(StopTimeout);
			if (error is { } stopError && !_stoppedByItself)
			{
				_logger.Warning("Stopping the capture reported {Code}: {Message}", stopError.Code, stopError.Message);
			}
		}
		catch (TimeoutException)
		{
			_logger.Warning("The capture did not confirm it stopped within {Timeout}.", StopTimeout);
		}

		ReleaseResources();
	}

	private static nuint ToPixels(double points, double scale) => (nuint)Math.Max(1, Math.Ceiling(points * scale));

	private static unsafe nint RegisterOutputClass()
	{
		var cls = Objc.objc_allocateClassPair(Objc.Class("NSObject"), "MagnifierStreamOutput", 0);
		Objc.class_addMethod(cls, Objc.Sel("stream:didOutputSampleBuffer:ofType:"),
			(nint)(delegate* unmanaged<nint, nint, nint, nint, long, void>)&OnOutput, "v@:@^{opaqueCMSampleBuffer=}q");
		Objc.class_addMethod(cls, Objc.Sel("stream:didStopWithError:"),
			(nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&OnStopped, "v@:@@");

		// The SCStreamOutput protocol has no runtime metadata to adopt: nothing in this process references it at
		// compile time, so objc_getProtocol does not find it. Answering the question directly covers any check.
		Objc.class_addMethod(cls, Objc.Sel("conformsToProtocol:"),
			(nint)(delegate* unmanaged<nint, nint, nint, byte>)&ConformsToProtocol, "c@:@");
		Objc.objc_registerClassPair(cls);
		return cls;
	}

	[UnmanagedCallersOnly]
	private static byte ConformsToProtocol(nint self, nint selector, nint protocol) => 1;

	[UnmanagedCallersOnly]
	private static void OnOutput(nint self, nint selector, nint stream, nint sampleBuffer, long type)
	{
		var capture = _active;
		if (capture is null || capture._stream != stream || type != OutputTypeScreen)
		{
			return;
		}

		try
		{
			capture.Accept(sampleBuffer);
		}
		catch (Exception ex)
		{
			// Nothing above a native callback can catch this, and letting it escape ends the process.
			capture._logger.Error(ex, "Could not read a captured frame.");
		}
	}

	[UnmanagedCallersOnly]
	private static void OnStopped(nint self, nint selector, nint stream, nint error)
	{
		var capture = _active;
		if (capture is null || capture._stream != stream)
		{
			return;
		}

		try
		{
			if (ObjcBlock.ReadError(error) is { } details)
			{
				capture._stoppedByUser = details.IsStoppedByUser;
				capture._logger.Information("The capture stopped: {Code} {Message}", details.Code, details.Message);
			}

			// Last, because the tick reads this first and then expects the reason to be there.
			capture._stoppedByItself = true;
		}
		catch (Exception ex)
		{
			capture._logger.Error(ex, "Could not read why the capture stopped.");
		}
	}

	private NativeError? CreateStream(nint filter, double width, double height, double scale)
	{
		using var pool = new AutoreleaseScope();
		ApplySize(ToPixels(width, scale), ToPixels(height, scale));
		Objc.SendVoid(_configuration, Objc.Sel("setMinimumFrameInterval:"), new CMTime { Value = 1, Timescale = FramesPerSecond, Flags = 1 });
		Objc.SendVoid(_configuration, Objc.Sel("setPixelFormat:"), PixelFormatBgra);
		Objc.SendVoid(_configuration, Objc.Sel("setQueueDepth:"), QueueDepth);
		Objc.SendVoid(_configuration, Objc.Sel("setColorSpaceName:"), NativeApi.ColorSpaceSrgb);

		// The real pointer stays visible on top of the lens, and a captured copy would sit under it, magnified.
		Objc.SendVoid(_configuration, Objc.Sel("setShowsCursor:"), false);

		_stream = Objc.Send(Objc.Send(Objc.Class("SCStream"), Objc.Sel("alloc")), Objc.Sel("initWithFilter:configuration:delegate:"), filter, _configuration, _output);

		var added = Objc.SendBool(_stream, Objc.Sel("addStreamOutput:type:sampleHandlerQueue:error:"), _output, OutputTypeScreen, _queue, out var error);
		return added ? null : ObjcBlock.ReadError(error) ?? new NativeError(0, "The stream rejected its output.");
	}

	private void ApplySize(nuint width, nuint height)
	{
		_width = width;
		_height = height;
		Objc.SendVoid(_configuration, Objc.Sel("setWidth:"), width);
		Objc.SendVoid(_configuration, Objc.Sel("setHeight:"), height);
	}

	private void Accept(nint sampleBuffer)
	{
		var attachments = NativeApi.CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, false);
		if (attachments == 0 || NativeApi.CFArrayGetCount(attachments) == 0)
		{
			return;
		}

		// A window that has not changed is reported as idle frames with no image: the last one is still current.
		var info = NativeApi.CFArrayGetValueAtIndex(attachments, 0);
		if (!NativeApi.TryReadNumber(info, NativeApi.FrameStatusKey, out long status) || status != FrameStatusComplete)
		{
			return;
		}

		var pixelBuffer = NativeApi.CMSampleBufferGetImageBuffer(sampleBuffer);
		var surface = pixelBuffer == 0 ? 0 : NativeApi.CVPixelBufferGetIOSurface(pixelBuffer);
		if (surface == 0
			|| !NativeApi.TryReadRect(info, NativeApi.FrameContentRectKey, out var contentRect)
			|| !NativeApi.TryReadNumber(info, NativeApi.FrameContentScaleKey, out double contentScale)
			|| !NativeApi.TryReadNumber(info, NativeApi.FrameScaleFactorKey, out double scaleFactor))
		{
			return;
		}

		var metrics = new FrameMetrics(
			new LensRect(contentRect.X, contentRect.Y, contentRect.Width, contentRect.Height),
			contentScale,
			scaleFactor);

		if (!_loggedFirstFrame)
		{
			_loggedFirstFrame = true;
			_logger.Information("First frame of window {WindowId}: {Metrics}", WindowId, metrics);
		}

		NativeApi.CFRetain(pixelBuffer);
		Interlocked.Exchange(ref _pending, new CapturedFrame(pixelBuffer, surface, metrics))?.Release();
	}

	private void ReleaseResources()
	{
		if (_active == this)
		{
			_active = null;
		}

		TakeFrame()?.Release();
		Objc.Release(_stream);
		_stream = 0;
		Objc.Release(_output);
		Objc.Release(_configuration);
		NativeApi.dispatch_release(_queue);
	}
}
