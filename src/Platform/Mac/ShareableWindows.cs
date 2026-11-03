using System.Runtime.Versioning;

namespace Magnifier.Platform.Mac;

/// <summary>An on-screen window ScreenCaptureKit can capture. Its handle lives as long as the snapshot.</summary>
internal readonly record struct ShareableWindow(nint Handle, uint Id, int OwnerPid, long Layer, CGRect Frame);

/// <summary>A snapshot of ScreenCaptureKit's shareable windows, which is what a capture filter has to be built from.</summary>
[SupportedOSPlatform("macos")]
internal sealed class ShareableWindows : IDisposable
{
	private readonly nint _content;

	private ShareableWindows(nint content, List<ShareableWindow> windows)
	{
		_content = content;
		Windows = windows;
	}

	public IReadOnlyList<ShareableWindow> Windows { get; }

	public static async Task<(ShareableWindows? Windows, NativeError? Error)> GetAsync()
	{
		var (content, error) = await ObjcBlock.CompleteAsync2(block =>
		{
			using var pool = new AutoreleaseScope();
			Objc.Send(
				Objc.Class("SCShareableContent"),
				Objc.Sel("getShareableContentExcludingDesktopWindows:onScreenWindowsOnly:completionHandler:"),
				true,
				true,
				block);
		});

		if (content == 0)
		{
			return (null, error ?? new NativeError(0, "No shareable content was returned."));
		}

		return (new ShareableWindows(content, ReadWindows(content)), null);
	}

	public void Dispose() => Objc.Release(_content);

	private static List<ShareableWindow> ReadWindows(nint content)
	{
		using var pool = new AutoreleaseScope();
		var windows = Objc.Send(content, Objc.Sel("windows"));
		var count = (nuint)Objc.SendLong(windows, Objc.Sel("count"));

		var result = new List<ShareableWindow>((int)count);
		for (nuint index = 0; index < count; index++)
		{
			var window = Objc.Send(windows, Objc.Sel("objectAtIndex:"), index);
			var owner = Objc.Send(window, Objc.Sel("owningApplication"));
			result.Add(new ShareableWindow(
				window,
				Objc.SendUInt(window, Objc.Sel("windowID")),
				owner == 0 ? 0 : Objc.SendInt(owner, Objc.Sel("processID")),
				Objc.SendLong(window, Objc.Sel("windowLayer")),
				Objc.SendRect(window, Objc.Sel("frame"))));
		}

		return result;
	}
}
