namespace Magnifier.Lens;

internal enum LensShape
{
	RoundedRectangle,
	Circle,
}

/// <summary>What the lens looks like. Width and height are in screen points, not pixels.</summary>
internal sealed record LensOptions(double Zoom, double Width, double Height, LensShape Shape)
{
	public const double DefaultZoom = 2;
	public const double MinZoom = 1.25;
	public const double MaxZoom = 6;
	public const double DefaultWidth = 560;
	public const double DefaultHeight = 320;
	public const double MinSize = 100;
	public const double MaxSize = 1600;

	/// <summary>A circle has one diameter, so it takes the smaller of the two configured sizes.</summary>
	public double EffectiveWidth => Shape == LensShape.Circle ? Math.Min(Width, Height) : Width;

	public double EffectiveHeight => Shape == LensShape.Circle ? Math.Min(Width, Height) : Height;
}
