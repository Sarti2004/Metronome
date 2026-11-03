using System.Runtime.InteropServices;
using Magnifier.Platform.Windows;
using NUnit.Framework;

namespace Magnifier.Tests;

/// <summary>
/// A wrong native layout corrupts memory rather than failing cleanly. These sizes hold on any OS, so they guard the
/// Windows structs even where the Windows code cannot run.
/// </summary>
[TestFixture]
public class WindowsInteropTests
{
	[Test]
	public void StructuresMatchTheirNativeSizes()
		=> Assert.Multiple(() =>
		{
			Assert.That(Marshal.SizeOf<POINT>(), Is.EqualTo(8));
			Assert.That(Marshal.SizeOf<RECT>(), Is.EqualTo(16));
			Assert.That(Marshal.SizeOf<SIZE>(), Is.EqualTo(8));
			Assert.That(Marshal.SizeOf<MSG>(), Is.EqualTo(48));
			Assert.That(Marshal.SizeOf<WNDCLASSEXW>(), Is.EqualTo(80));
			Assert.That(Marshal.SizeOf<DWM_THUMBNAIL_PROPERTIES>(), Is.EqualTo(48));
		});

	[Test]
	public void ThumbnailPropertiesLayOutTheirFieldsNatively()
		=> Assert.Multiple(() =>
		{
			Assert.That(Marshal.OffsetOf<DWM_THUMBNAIL_PROPERTIES>(nameof(DWM_THUMBNAIL_PROPERTIES.Destination)), Is.EqualTo((nint)4));
			Assert.That(Marshal.OffsetOf<DWM_THUMBNAIL_PROPERTIES>(nameof(DWM_THUMBNAIL_PROPERTIES.Source)), Is.EqualTo((nint)20));
			Assert.That(Marshal.OffsetOf<DWM_THUMBNAIL_PROPERTIES>(nameof(DWM_THUMBNAIL_PROPERTIES.Opacity)), Is.EqualTo((nint)36));
			Assert.That(Marshal.OffsetOf<DWM_THUMBNAIL_PROPERTIES>(nameof(DWM_THUMBNAIL_PROPERTIES.Visible)), Is.EqualTo((nint)40));
			Assert.That(Marshal.OffsetOf<DWM_THUMBNAIL_PROPERTIES>(nameof(DWM_THUMBNAIL_PROPERTIES.SourceClientAreaOnly)), Is.EqualTo((nint)44));
		});
}
