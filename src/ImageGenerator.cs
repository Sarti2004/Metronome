using System.Globalization;
using System.Text;
using MacroDeck.Plugin.Hosting.Transport;
using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Resources;
using Serilog;

namespace Metronome;

// blinking led, just workaround, doesn't blink reliably otherwise.
public sealed class ImageGenerator
{
	private const int CentisecondsPerMinute = 6000;
	internal const double LitFraction = 0.4;

	private const int MaxLoopBeats = 8;
	private const int ResourceNames = 64;

	private static readonly byte[] LitColor = Convert.FromHexString(MetronomeWidget.AccentColor.AsSpan(1));
	private static readonly byte[] DarkColor = Convert.FromHexString(MetronomeWidget.LedOffColor.AsSpan(1));

	private readonly ILogger _logger;
	private volatile IUiResourceRegistry? _registry;
	private int _sequence;

	public ImageGenerator(ILogger logger) => _logger = logger.ForContext<ImageGenerator>();

	public void Attach(IUiResourceRegistry registry) => _registry = registry;

	public async Task<UiResource?> GetAsync(int tempo)
	{
		if (_registry is not { } registry)
		{
			return null;
		}

		var sequence = (uint)Interlocked.Increment(ref _sequence);
		try
		{
			return await registry.RegisterAsync($"beat-{sequence % ResourceNames}", Encode(tempo, sequence), "image/gif", CancellationToken.None);
		}
		catch (Exception ex) when (ex is UiResourceException or HostInvocationException)
		{
			_logger.Debug(ex, "Could not register the beat light image");
			return null;
		}
	}

	private static int BeatStart(int beat, int tempo) => (int)Math.Round((double)beat * CentisecondsPerMinute / tempo);

	private static int LoopBeats(int tempo) => Enumerable.Range(1, MaxLoopBeats)
		.MinBy(beats => Math.Abs((BeatStart(beats, tempo) * tempo) - (beats * CentisecondsPerMinute)));

	private static byte[] Encode(int tempo, uint sequence)
	{
		var beats = LoopBeats(tempo);
		using var gif = new MemoryStream();
		gif.Write("GIF89a"u8);
		gif.Write([1, 0, 1, 0, 0x80, 0, 0]);
		gif.Write(LitColor);
		gif.Write(DarkColor);
		gif.Write([0x21, 0xFF, 0x0B]);
		gif.Write("NETSCAPE2.0"u8);
		gif.Write([3, 1, 0, 0, 0]);

		var comment = Encoding.ASCII.GetBytes(sequence.ToString(CultureInfo.InvariantCulture));
		gif.Write([0x21, 0xFE, (byte)comment.Length]);
		gif.Write(comment);
		gif.WriteByte(0);

		var beatStart = 0;
		for (var beat = 1; beat <= beats; beat++)
		{
			var nextBeatStart = BeatStart(beat, tempo);
			var lit = (int)Math.Round((nextBeatStart - beatStart) * LitFraction);
			WriteFrame(gif, 0, lit);
			WriteFrame(gif, 1, nextBeatStart - beatStart - lit);
			beatStart = nextBeatStart;
		}

		gif.WriteByte(0x3B);
		return gif.ToArray();
	}

	// One 1x1 frame of a single palette color: LZW codes clear (4), the pixel and end (5), three bits each.
	private static void WriteFrame(MemoryStream gif, byte colorIndex, int delayCentiseconds)
	{
		gif.Write([0x21, 0xF9, 4, 0, (byte)delayCentiseconds, (byte)(delayCentiseconds >> 8), 0, 0]);
		gif.Write([0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0]);
		var codes = 4 | (colorIndex << 3) | (5 << 6);
		gif.Write([2, 2, (byte)codes, (byte)(codes >> 8), 0]);
	}
}
