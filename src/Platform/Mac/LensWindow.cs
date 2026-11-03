using System.Runtime.Versioning;
using Magnifier.Lens;

namespace Magnifier.Platform.Mac;

/// <summary>The click-through panel showing the magnified surface. Main thread only.</summary>
[SupportedOSPlatform("macos")]
internal sealed class LensWindow : IDisposable
{
	private const nuint StyleNonactivatingPanel = 1 << 7;
	private const nuint BackingBuffered = 2;
	private const long ScreenSaverWindowLevel = 1000;
	private const nuint SharingReadOnly = 1;
	private const long AnimationNone = 2;
	private const double CornerRadius = 16;
	private const double BorderWidth = 1;

	// canJoinAllSpaces | stationary | ignoresCycle | fullScreenAuxiliary, so the lens also appears over full-screen apps.
	private const nuint CollectionBehavior = (1 << 0) | (1 << 4) | (1 << 6) | (1 << 8);

	private readonly nint _panel;
	private readonly nint _surfaceLayer;
	private readonly LensRenderer _renderer = new();
	private readonly double _width;
	private readonly double _height;
	private CapturedFrame? _frame;
	private bool _needsRender;
	private double _scale;
	private LensRect _renderedSource;
	private LensRect _renderedDestination;

	public LensWindow(LensOptions options)
	{
		using var pool = new AutoreleaseScope();
		_width = options.EffectiveWidth;
		_height = options.EffectiveHeight;

		_panel = Objc.Send(
			Objc.Send(Objc.Class("NSPanel"), Objc.Sel("alloc")),
			Objc.Sel("initWithContentRect:styleMask:backing:defer:"),
			new CGRect(0, 0, options.EffectiveWidth, options.EffectiveHeight),
			StyleNonactivatingPanel,
			BackingBuffered,
			false);

		Objc.SendVoid(_panel, Objc.Sel("setReleasedWhenClosed:"), false);
		Objc.SendVoid(_panel, Objc.Sel("setIgnoresMouseEvents:"), true);
		Objc.SendVoid(_panel, Objc.Sel("setHidesOnDeactivate:"), false);
		Objc.SendVoid(_panel, Objc.Sel("setOpaque:"), false);
		Objc.SendVoid(_panel, Objc.Sel("setHasShadow:"), true);
		Objc.SendVoid(_panel, Objc.Sel("setBackgroundColor:"), Objc.Send(Objc.Class("NSColor"), Objc.Sel("clearColor")));
		Objc.SendVoid(_panel, Objc.Sel("setLevel:"), ScreenSaverWindowLevel);
		Objc.SendVoid(_panel, Objc.Sel("setCollectionBehavior:"), CollectionBehavior);
		Objc.SendVoid(_panel, Objc.Sel("setSharingType:"), SharingReadOnly);
		Objc.SendVoid(_panel, Objc.Sel("setAnimationBehavior:"), AnimationNone);

		var view = Objc.Send(_panel, Objc.Sel("contentView"));
		Objc.SendVoid(view, Objc.Sel("setWantsLayer:"), true);
		var root = Objc.Send(view, Objc.Sel("layer"));
		var radius = options.Shape == LensShape.Circle ? options.EffectiveHeight / 2 : CornerRadius;

		var background = NativeApi.CGColorCreateSRGB(0.12, 0.12, 0.13, 1);
		var border = NativeApi.CGColorCreateSRGB(0.55, 0.55, 0.58, 1);
		Objc.SendVoid(root, Objc.Sel("setBackgroundColor:"), background);
		Objc.SendVoid(root, Objc.Sel("setBorderColor:"), border);
		Objc.SendVoid(root, Objc.Sel("setBorderWidth:"), BorderWidth);
		Objc.SendVoid(root, Objc.Sel("setCornerRadius:"), radius);
		Objc.SendVoid(root, Objc.Sel("setMasksToBounds:"), true);
		NativeApi.CGColorRelease(background);
		NativeApi.CGColorRelease(border);

		_surfaceLayer = _renderer.CreateLayer();
		Objc.SendVoid(_surfaceLayer, Objc.Sel("setFrame:"), new CGRect(0, 0, _width, _height));
		Objc.SendVoid(root, Objc.Sel("addSublayer:"), _surfaceLayer);

		Number = Objc.SendLong(_panel, Objc.Sel("windowNumber"));
	}

	public bool IsVisible { get; private set; }

	public long Number { get; private set; }

	public bool HasFrame => _frame is not null;

	/// <summary>Replaces the shown frame, releasing the previous one, or keeps it when given null.</summary>
	public void SetFrame(CapturedFrame? frame)
	{
		if (frame is null)
		{
			return;
		}

		_frame?.Release();
		_frame = frame;
		_renderer.SetSurface(frame.Surface);
		_needsRender = true;
	}

	/// <summary>Forgets the shown frame, so a different window's stale content is never magnified.</summary>
	public void ClearFrame()
	{
		_frame?.Release();
		_frame = null;
	}

	public void Show(LensPlacement placement)
	{
		if (_frame is null || placement.Source.IsEmpty)
		{
			Hide();
			return;
		}

		using var pool = new AutoreleaseScope();
		var frame = LensGeometry.FlipVertically(placement.Frame, WindowServer.PrimaryDisplayHeight());
		Objc.SendVoid(_panel, Objc.Sel("setFrame:display:"), new CGRect(frame.X, frame.Y, frame.Width, frame.Height), false);

		if (!IsVisible)
		{
			IsVisible = true;
			Objc.SendVoid(_panel, Objc.Sel("orderFrontRegardless"));
			Number = Objc.SendLong(_panel, Objc.Sel("windowNumber"));
		}

		Render(placement);
	}

	public void Hide()
	{
		if (IsVisible)
		{
			IsVisible = false;
			using var pool = new AutoreleaseScope();
			Objc.SendVoid(_panel, Objc.Sel("orderOut:"), (nint)0);
		}
	}

	public void Dispose()
	{
		using var pool = new AutoreleaseScope();
		Hide();
		ClearFrame();
		Objc.Release(_surfaceLayer);
		_renderer.Dispose();
		Objc.SendVoid(_panel, Objc.Sel("close"));
		Objc.Release(_panel);
	}

	private void Render(LensPlacement placement)
	{
		// The panel reports its display's scale, which changes as the lens crosses between monitors.
		var scale = Objc.SendDouble(_panel, Objc.Sel("backingScaleFactor"));
		if (scale != _scale)
		{
			_scale = scale;
			_needsRender = true;
			Objc.SendVoid(_surfaceLayer, Objc.Sel("setContentsScale:"), scale);
			Objc.SendVoid(_surfaceLayer, Objc.Sel("setDrawableSize:"), new CGSize { Width = _width * scale, Height = _height * scale });
		}

		// A still pointer over an unchanged window needs no GPU work.
		if (!_needsRender && placement.Source == _renderedSource && placement.Destination == _renderedDestination)
		{
			return;
		}

		_needsRender = false;
		_renderedSource = placement.Source;
		_renderedDestination = placement.Destination;
		_renderer.Render(_surfaceLayer, LensGeometry.ToSurfaceRect(placement.Source, _frame!.Metrics), placement.Destination, scale);
	}
}
