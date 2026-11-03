namespace Magnifier.Lens;

internal readonly record struct LensPoint(double X, double Y);

internal readonly record struct LensRect(double X, double Y, double Width, double Height)
{
	public double Right => X + Width;

	public double Bottom => Y + Height;

	public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>Where the lens goes and what it shows, with all rectangles using a top-left origin.</summary>
/// <param name="Frame">The lens window, in global screen points.</param>
/// <param name="Source">The magnified region, in points relative to the captured window.</param>
/// <param name="Destination">Where <paramref name="Source"/> is drawn, in points relative to the lens.</param>
internal readonly record struct LensPlacement(LensRect Frame, LensRect Source, LensRect Destination);

/// <summary>How a captured frame's pixels relate to the window it shows.</summary>
internal readonly record struct FrameMetrics(
	LensRect ContentRect,
	double ContentScale,
	double ScaleFactor);

internal static class LensGeometry
{
	/// <summary>
	/// The lens stays centred on the pointer even at a window edge. Clamping the source there would move the
	/// magnified centre away from where a click lands, so the part beyond the edge is left unfilled instead.
	/// </summary>
	public static LensPlacement Compute(LensPoint pointer, LensRect window, double lensWidth, double lensHeight, double zoom)
	{
		var frame = new LensRect(pointer.X - lensWidth / 2, pointer.Y - lensHeight / 2, lensWidth, lensHeight);

		var sourceWidth = lensWidth / zoom;
		var sourceHeight = lensHeight / zoom;
		var unclippedX = pointer.X - window.X - sourceWidth / 2;
		var unclippedY = pointer.Y - window.Y - sourceHeight / 2;

		var left = Math.Max(unclippedX, 0);
		var top = Math.Max(unclippedY, 0);
		var right = Math.Min(unclippedX + sourceWidth, window.Width);
		var bottom = Math.Min(unclippedY + sourceHeight, window.Height);
		var source = new LensRect(left, top, Math.Max(right - left, 0), Math.Max(bottom - top, 0));

		var destination = new LensRect(
			(left - unclippedX) * zoom,
			(top - unclippedY) * zoom,
			source.Width * zoom,
			source.Height * zoom);

		return new LensPlacement(frame, source, destination);
	}

	/// <summary>
	/// Snaps a placement to whole pixels for APIs that only take integers. The destination follows the rounded
	/// source rather than being rounded alone, so the scale stays true to the zoom and the content does not shimmer.
	/// </summary>
	public static LensPlacement AlignToPixels(LensPlacement placement, double zoom)
	{
		var (frame, source, destination) = placement;
		var left = Math.Round(source.X);
		var top = Math.Round(source.Y);
		var right = Math.Round(source.Right);
		var bottom = Math.Round(source.Bottom);
		var destinationLeft = Math.Round(destination.X + (left - source.X) * zoom);
		var destinationTop = Math.Round(destination.Y + (top - source.Y) * zoom);

		return new LensPlacement(
			new LensRect(Math.Round(frame.X), Math.Round(frame.Y), Math.Round(frame.Width), Math.Round(frame.Height)),
			new LensRect(left, top, right - left, bottom - top),
			new LensRect(destinationLeft, destinationTop, Math.Round((right - left) * zoom), Math.Round((bottom - top) * zoom)));
	}

	public static bool Contains(LensRect rect, LensPoint point)
		=> point.X >= rect.X && point.X < rect.Right && point.Y >= rect.Y && point.Y < rect.Bottom;

	/// <summary>
	/// Maps a window-relative source to pixels of the frame's surface, with a top-left origin. Pixel position is
	/// <c>scaleFactor * (contentRect.origin + contentScale * point)</c>.
	/// </summary>
	public static LensRect ToSurfaceRect(LensRect source, FrameMetrics frame)
	{
		var pixelsPerPoint = frame.ScaleFactor * frame.ContentScale;
		return new LensRect(
			frame.ScaleFactor * frame.ContentRect.X + source.X * pixelsPerPoint,
			frame.ScaleFactor * frame.ContentRect.Y + source.Y * pixelsPerPoint,
			source.Width * pixelsPerPoint,
			source.Height * pixelsPerPoint);
	}

	/// <summary>Converts a top-left origin rectangle to Cocoa's bottom-left origin within a container.</summary>
	public static LensRect FlipVertically(LensRect rect, double containerHeight)
		=> rect with { Y = containerHeight - rect.Y - rect.Height };
}
