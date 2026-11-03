using Magnifier.Lens;
using NUnit.Framework;

namespace Magnifier.Tests;

[TestFixture]
public class LensGeometryTests
{
	private static readonly LensRect Window = new(100, 50, 1000, 800);

	[Test]
	public void LensIsCentredOnThePointer()
	{
		var placement = LensGeometry.Compute(new LensPoint(600, 450), Window, 400, 200, 2);

		Assert.That(placement.Frame, Is.EqualTo(new LensRect(400, 350, 400, 200)));
	}

	[Test]
	public void AwayFromAnEdgeTheSourceFillsTheLens()
	{
		var placement = LensGeometry.Compute(new LensPoint(600, 450), Window, 400, 200, 2);

		Assert.Multiple(() =>
		{
			Assert.That(placement.Source, Is.EqualTo(new LensRect(400, 350, 200, 100)));
			Assert.That(placement.Destination, Is.EqualTo(new LensRect(0, 0, 400, 200)));
		});
	}

	[TestCase(600, 450)]
	[TestCase(101, 450)]
	[TestCase(1099, 51)]
	[TestCase(100, 849)]
	public void ThePixelUnderThePointerIsDrawnAtTheLensCentre(double x, double y)
	{
		const double zoom = 3;
		var placement = LensGeometry.Compute(new LensPoint(x, y), Window, 400, 200, zoom);

		var drawnX = placement.Destination.X + (x - Window.X - placement.Source.X) * zoom;
		var drawnY = placement.Destination.Y + (y - Window.Y - placement.Source.Y) * zoom;

		Assert.Multiple(() =>
		{
			Assert.That(drawnX, Is.EqualTo(200).Within(1e-9));
			Assert.That(drawnY, Is.EqualTo(100).Within(1e-9));
		});
	}

	[Test]
	public void AtAWindowEdgeTheSourceIsClippedAndTheCentreDoesNotShift()
	{
		var placement = LensGeometry.Compute(new LensPoint(100, 50), Window, 400, 200, 2);

		Assert.Multiple(() =>
		{
			Assert.That(placement.Source, Is.EqualTo(new LensRect(0, 0, 100, 50)));
			Assert.That(placement.Destination, Is.EqualTo(new LensRect(200, 100, 200, 100)));
		});
	}

	[Test]
	public void AligningAnIntegerPlacementChangesNothing()
	{
		var placement = LensGeometry.Compute(new LensPoint(600, 450), Window, 400, 200, 2);

		Assert.That(LensGeometry.AlignToPixels(placement, 2), Is.EqualTo(placement));
	}

	[TestCase(601, 451, 1.25)]
	[TestCase(733, 411, 1.75)]
	[TestCase(600, 450, 3)]
	[TestCase(100, 50, 2.5)]
	[TestCase(101, 849, 6)]
	public void AlignedPlacementsAreWholeAndKeepThePointerNearTheCentre(double x, double y, double zoom)
	{
		var aligned = LensGeometry.AlignToPixels(LensGeometry.Compute(new LensPoint(x, y), Window, 561, 321, zoom), zoom);

		var drawnX = aligned.Destination.X + (x - Window.X - aligned.Source.X) * zoom;
		var drawnY = aligned.Destination.Y + (y - Window.Y - aligned.Source.Y) * zoom;

		Assert.Multiple(() =>
		{
			foreach (var value in new[] { aligned.Frame.X, aligned.Source.X, aligned.Source.Width, aligned.Destination.X, aligned.Destination.Height })
			{
				Assert.That(value, Is.EqualTo(Math.Round(value)));
			}

			Assert.That(drawnX, Is.EqualTo(561 / 2.0).Within(1));
			Assert.That(drawnY, Is.EqualTo(321 / 2.0).Within(1));
		});
	}

	[Test]
	public void SurfaceRectAtOneXIsTheSourceItself()
	{
		var metrics = new FrameMetrics(new LensRect(0, 0, 1349, 474), 1, 1);

		Assert.That(LensGeometry.ToSurfaceRect(new LensRect(100, 200, 280, 160), metrics), Is.EqualTo(new LensRect(100, 200, 280, 160)));
	}

	[Test]
	public void SurfaceRectOnRetinaDoublesEverything()
	{
		var metrics = new FrameMetrics(new LensRect(0, 0, 1000, 800), 1, 2);

		Assert.That(LensGeometry.ToSurfaceRect(new LensRect(100, 200, 50, 40), metrics), Is.EqualTo(new LensRect(200, 400, 100, 80)));
	}

	[Test]
	public void SurfaceRectHonoursAContentOffset()
	{
		var metrics = new FrameMetrics(new LensRect(10, 20, 400, 400), 1, 2);

		Assert.That(LensGeometry.ToSurfaceRect(new LensRect(0, 0, 100, 100), metrics), Is.EqualTo(new LensRect(20, 40, 200, 200)));
	}

	[Test]
	public void FlippingARectangleMovesItToBottomLeftCoordinates()
		=> Assert.That(LensGeometry.FlipVertically(new LensRect(5, 10, 100, 30), 200), Is.EqualTo(new LensRect(5, 160, 100, 30)));
}
