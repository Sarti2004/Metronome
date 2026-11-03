using System.Runtime.Versioning;
using Magnifier.Platform.Mac;
using NUnit.Framework;

namespace Magnifier.Tests;

/// <summary>
/// A selector the system does not have only surfaces as a crash at runtime, so this checks each one the lens sends.
/// None of it needs Screen Recording or a running application. Signatures are not visible from here: a wrong call
/// shape in Objc.cs still has to be caught by running the lens.
/// </summary>
[TestFixture]
[SupportedOSPlatform("macos")]
public class MacBindingTests
{
	[SetUp]
	public void RequireMacOS() => Assume.That(OperatingSystem.IsMacOS(), "macOS only");

	[TestCase("NSApplication", "sharedApplication")]
	[TestCase("NSWorkspace", "sharedWorkspace")]
	[TestCase("NSEvent", "mouseLocation")]
	[TestCase("NSEvent", "otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:")]
	[TestCase("NSWindow", "windowNumberAtPoint:belowWindowWithWindowNumber:")]
	[TestCase("NSColor", "clearColor")]
	[TestCase("NSScreen", "mainScreen")]
	[TestCase("SCContentSharingPicker", "sharedPicker")]
	[TestCase("CALayer", "layer")]
	[TestCase("CAMetalLayer", "layer")]
	[TestCase("NSString", "stringWithUTF8String:")]
	[TestCase("MTLRenderPassDescriptor", "renderPassDescriptor")]
	[TestCase("MTLTextureDescriptor", "texture2DDescriptorWithPixelFormat:width:height:mipmapped:")]
	[TestCase("CATransaction", "begin")]
	[TestCase("CATransaction", "commit")]
	[TestCase("CATransaction", "setDisableActions:")]
	[TestCase("SCShareableContent", "getShareableContentExcludingDesktopWindows:onScreenWindowsOnly:completionHandler:")]
	public void ClassRespondsTo(string cls, string selector)
		=> Assert.That(Objc.SendBool(Objc.Class(cls), Objc.Sel("respondsToSelector:"), Objc.Sel(selector)), Is.True);

	[TestCase("NSApplication", "setActivationPolicy:")]
	[TestCase("NSApplication", "run")]
	[TestCase("NSApplication", "stop:")]
	[TestCase("NSApplication", "postEvent:atStart:")]
	[TestCase("NSWorkspace", "runningApplications")]
	[TestCase("NSRunningApplication", "bundleIdentifier")]
	[TestCase("NSRunningApplication", "localizedName")]
	[TestCase("NSRunningApplication", "processIdentifier")]
	[TestCase("NSRunningApplication", "isTerminated")]
	[TestCase("NSScreen", "backingScaleFactor")]
	[TestCase("NSPanel", "initWithContentRect:styleMask:backing:defer:")]
	[TestCase("NSPanel", "setReleasedWhenClosed:")]
	[TestCase("NSPanel", "setIgnoresMouseEvents:")]
	[TestCase("NSPanel", "setHidesOnDeactivate:")]
	[TestCase("NSPanel", "setOpaque:")]
	[TestCase("NSPanel", "setHasShadow:")]
	[TestCase("NSPanel", "setBackgroundColor:")]
	[TestCase("NSPanel", "setLevel:")]
	[TestCase("NSPanel", "setCollectionBehavior:")]
	[TestCase("NSPanel", "setSharingType:")]
	[TestCase("NSPanel", "setAnimationBehavior:")]
	[TestCase("NSPanel", "contentView")]
	[TestCase("NSPanel", "windowNumber")]
	[TestCase("NSPanel", "setFrame:display:")]
	[TestCase("NSPanel", "orderFrontRegardless")]
	[TestCase("NSPanel", "orderOut:")]
	[TestCase("NSPanel", "close")]
	[TestCase("NSView", "setWantsLayer:")]
	[TestCase("NSView", "layer")]
	[TestCase("CALayer", "setBackgroundColor:")]
	[TestCase("CALayer", "setBorderColor:")]
	[TestCase("CALayer", "setBorderWidth:")]
	[TestCase("CALayer", "setCornerRadius:")]
	[TestCase("CALayer", "setMasksToBounds:")]
	[TestCase("CALayer", "addSublayer:")]
	[TestCase("CALayer", "setFrame:")]
	[TestCase("CALayer", "setContentsScale:")]
	[TestCase("CAMetalLayer", "setDevice:")]
	[TestCase("CAMetalLayer", "setPixelFormat:")]
	[TestCase("CAMetalLayer", "setColorspace:")]
	[TestCase("CAMetalLayer", "setDrawableSize:")]
	[TestCase("CAMetalLayer", "nextDrawable")]
	[TestCase("NSPanel", "backingScaleFactor")]
	[TestCase("SCStreamConfiguration", "setColorSpaceName:")]
	[TestCase("SCShareableContent", "windows")]
	[TestCase("SCWindow", "windowID")]
	[TestCase("SCWindow", "frame")]
	[TestCase("SCWindow", "windowLayer")]
	[TestCase("SCWindow", "owningApplication")]
	[TestCase("SCRunningApplication", "processID")]
	[TestCase("SCContentFilter", "initWithDesktopIndependentWindow:")]
	[TestCase("SCContentFilter", "contentRect")]
	[TestCase("SCContentSharingPicker", "setDefaultConfiguration:")]
	[TestCase("SCContentSharingPicker", "addObserver:")]
	[TestCase("SCContentSharingPicker", "setActive:")]
	[TestCase("SCContentSharingPicker", "present")]
	[TestCase("SCContentSharingPickerConfiguration", "setAllowedPickerModes:")]
	[TestCase("SCStreamConfiguration", "setWidth:")]
	[TestCase("SCStreamConfiguration", "setHeight:")]
	[TestCase("SCStreamConfiguration", "setMinimumFrameInterval:")]
	[TestCase("SCStreamConfiguration", "setPixelFormat:")]
	[TestCase("SCStreamConfiguration", "setQueueDepth:")]
	[TestCase("SCStreamConfiguration", "setShowsCursor:")]
	[TestCase("SCStream", "initWithFilter:configuration:delegate:")]
	[TestCase("SCStream", "addStreamOutput:type:sampleHandlerQueue:error:")]
	[TestCase("SCStream", "startCaptureWithCompletionHandler:")]
	[TestCase("SCStream", "stopCaptureWithCompletionHandler:")]
	[TestCase("SCStream", "updateConfiguration:completionHandler:")]
	public void InstancesRespondTo(string cls, string selector)
		=> Assert.That(Objc.SendBool(Objc.Class(cls), Objc.Sel("instancesRespondToSelector:"), Objc.Sel(selector)), Is.True);

	[Test]
	public void ExportedConstantsResolve()
		=> Assert.Multiple(() =>
		{
			Assert.That(NativeApi.WindowOwnerPidKey, Is.Not.Zero);
			Assert.That(NativeApi.WindowLayerKey, Is.Not.Zero);
			Assert.That(NativeApi.WindowBoundsKey, Is.Not.Zero);
			Assert.That(NativeApi.WindowNumberKey, Is.Not.Zero);
			Assert.That(NativeApi.ColorSpaceSrgb, Is.Not.Zero);
			Assert.That(NativeApi.FrameStatusKey, Is.Not.Zero);
			Assert.That(NativeApi.FrameContentRectKey, Is.Not.Zero);
			Assert.That(NativeApi.FrameContentScaleKey, Is.Not.Zero);
			Assert.That(NativeApi.FrameScaleFactorKey, Is.Not.Zero);
			Assert.That(NativeApi.MainQueue, Is.Not.Zero);
			Assert.That(NativeApi.TimerSourceType, Is.Not.Zero);
			Assert.That(NativeApi.MallocBlockClass, Is.Not.Zero);
		});

	/// <summary>
	/// What a framework does with a completion handler: keeps a copy past the call that took it, invokes it later
	/// on its own thread, then releases it. A block freed any earlier takes the process down in objc_release.
	/// </summary>
	[Test]
	public async Task ACompletionBlockSurvivesTheFrameworkReleasingItAfterTheCall()
	{
		var copied = 0;
		for (var iteration = 0; iteration < 200; iteration++)
		{
			var error = await ObjcBlock.CompleteAsync(block =>
			{
				var copy = Objc.Send(block, Objc.Sel("copy"));
				copied++;
				_ = Task.Run(() =>
				{
					InvokeErrorHandler(copy);
					Objc.Release(copy);
				});
			});
			Assert.That(error, Is.Null);
		}

		Assert.That(copied, Is.EqualTo(200));
	}

	[Test]
	public async Task AResultBlockRetainsItsResultAndSurvivesRelease()
	{
		var input = Objc.Send(Objc.Class("NSObject"), Objc.Sel("new"));
		var (result, error) = await ObjcBlock.CompleteAsync2(block =>
		{
			var copy = Objc.Send(block, Objc.Sel("copy"));
			_ = Task.Run(() =>
			{
				InvokeResultHandler(copy, input);
				Objc.Release(copy);
			});
		});
		Objc.Release(input);

		Assert.Multiple(() =>
		{
			Assert.That(error, Is.Null);
			Assert.That(result, Is.EqualTo(input));
		});
		Assert.That(Objc.SendLong(result, Objc.Sel("hash")), Is.Not.Zero, "Still alive after the caller released it");
		Objc.Release(result);
	}

	/// <summary>Metal's descriptors are abstract classes, so this also stands in for selector checks on them.</summary>
	[Test]
	public void TheLensShaderCompilesAndItsPipelineBuilds()
	{
		Assert.DoesNotThrow(() => new LensRenderer().Dispose());
	}

	[Test]
	public void FindingAWindowOfAnImpossibleSizeFindsNothing()
		=> Assert.That(WindowServer.TryFindBySize(1, 1, out _, out _), Is.False);

	[Test]
	public void FindsARunningApplicationByDisplayName()
	{
		using var targets = TargetApplications.Find("Finder");

		Assert.Multiple(() =>
		{
			Assert.That(targets.ProcessIds, Is.Not.Empty);
			Assert.That(targets.AnyRunning, Is.True);
		});
	}

	[Test]
	public void AnUnknownApplicationMatchesNothing()
	{
		using var targets = TargetApplications.Find("com.example.not-installed-anywhere");

		Assert.Multiple(() =>
		{
			Assert.That(targets.ProcessIds, Is.Empty);
			Assert.That(targets.AnyRunning, Is.False);
		});
	}

	[Test]
	public void ReadsInfoAboutTheWindowUnderThePointer()
	{
		WindowServer.PointerLocation(out var location);
		var window = WindowServer.WindowAt(location, 0);
		Assume.That(window, Is.Not.Zero, "No window under the pointer");

		Assert.Multiple(() =>
		{
			Assert.That(WindowServer.TryGetInfo(window, out var info), Is.True);
			Assert.That(info.OwnerPid, Is.GreaterThan(0));
			Assert.That(info.Bounds.Width, Is.GreaterThan(0));
		});
	}

	// A block's invoke function sits 16 bytes in: after isa, flags and reserved.
	private static unsafe void InvokeErrorHandler(nint block)
		=> (*(delegate* unmanaged<nint, nint, void>*)(block + 16))(block, 0);

	private static unsafe void InvokeResultHandler(nint block, nint result)
		=> (*(delegate* unmanaged<nint, nint, nint, void>*)(block + 16))(block, result, 0);
}
