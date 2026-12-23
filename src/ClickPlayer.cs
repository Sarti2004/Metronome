using System.Diagnostics;
using Serilog;
using Silk.NET.OpenAL;

namespace Metronome;


/// Plays the metronome click on computer
public sealed class ClickPlayer : IDisposable
{
	private const int SampleRate = 48000;
	
	private const int MixRefreshHz = 250;

	private const int DeviceClock = 0x1600; // ALC_DEVICE_CLOCK_SOFT
	private const int DeviceClockLatency = 0x1602; // ALC_DEVICE_CLOCK_LATENCY_SOFT
	private const long Millisecond = 1_000_000; // in device clock units
	private const long Lead = 10 * Millisecond;
	private const long MixWindow = 30 * Millisecond; // longer than one mixer update
	private const long MaxOutputDelay = 500 * Millisecond;
	private const long ResyncThreshold = 200 * Millisecond;
	private const int ClockSmoothing = 8;

	private static readonly TimeSpan CalibrationTime = TimeSpan.FromMilliseconds(45);
	private static readonly TimeSpan AuditionLength = TimeSpan.FromMilliseconds(400);
	private static readonly Dictionary<string, short[]> Samples =
		ClickSounds.All.ToDictionary(sound => sound.Id, sound => ClickSounds.Synthesize(sound, SampleRate));

	private readonly ILogger _logger;
	private readonly Lock _gate = new();
	private ALContext? _alc;
	private AL? _al;
	private unsafe Device* _device;
	private unsafe Context* _context;
	private readonly Dictionary<string, Voice> _voices = [];
	private unsafe delegate* unmanaged[Cdecl]<Device*, int, int, long*, void> _getInteger64;
	private unsafe delegate* unmanaged[Cdecl]<uint, long, void> _playAtTime;
	private long _clockOffset;
	private int _users;

	public ClickPlayer(ILogger logger) => _logger = logger.ForContext<ClickPlayer>();
	
	public IDisposable Acquire()
	{
		lock (_gate)
		{
			_users++;
			if (_al is null)
			{
				TryOpen();
			}
		}

		return new Lease(this);
	}

	public void Play(string sound) => Play(sound, Stopwatch.GetTimestamp());

	/// Plays the click a constant delay after the given Stopwatch timestamp, regardless of when the mixer next runs.
	/// Returns that delay, up to when the click is heard, so the beat light can wait for it.
	public unsafe TimeSpan Play(string sound, long timestamp)
	{
		lock (_gate)
		{
			if (_al is null || !_voices.TryGetValue(sound, out var voice))
			{
				return TimeSpan.Zero;
			}

			// Alternating sources let the previous click ring out while the next one is already queued.
			var source = voice.NextSource();
			if (_playAtTime == null)
			{
				_al.SourcePlay(source);
				return TimeSpan.Zero;
			}

			_playAtTime(source, ToDeviceTime(timestamp));
			return ReadOutputDelay();
		}
	}

	private long ToDeviceTime(long timestamp)
	{
		var error = ReadClockOffset() - _clockOffset;
		if (Math.Abs(error) > ResyncThreshold)
		{
			_clockOffset += error;
		}
		else if (error > 0)
		{
			_clockOffset += error / ClockSmoothing;
		}
		else if (error < -MixWindow)
		{
			_clockOffset += (error + MixWindow) / ClockSmoothing;
		}

		return ToNanoseconds(timestamp) + _clockOffset + Lead;
	}

	private unsafe TimeSpan ReadOutputDelay()
	{
		var reading = stackalloc long[2];
		_getInteger64(_device, DeviceClockLatency, 2, reading);
		var heardOffset = reading[0] - reading[1] - ToNanoseconds(Stopwatch.GetTimestamp());
		var delay = Math.Clamp(_clockOffset + Lead - heardOffset, 0, MaxOutputDelay);
		return TimeSpan.FromTicks(delay / TimeSpan.NanosecondsPerTick);
	}

	private void CalibrateClock()
	{
		_clockOffset = long.MinValue;
		var started = Stopwatch.GetTimestamp();
		while (Stopwatch.GetElapsedTime(started) < CalibrationTime)
		{
			_clockOffset = Math.Max(_clockOffset, ReadClockOffset());
			Thread.Yield();
		}
	}

	private unsafe long ReadClockOffset()
	{
		long clock;
		_getInteger64(_device, DeviceClock, 1, &clock);
		return clock - ToNanoseconds(Stopwatch.GetTimestamp());
	}

	private static long ToNanoseconds(long timestamp) =>
		(long)((Int128)timestamp * 1_000_000_000 / Stopwatch.Frequency);

	public async Task AuditionAsync(string sound)
	{
		using var lease = await Task.Run(Acquire);
		Play(sound);
		await Task.Delay(AuditionLength);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			Close();
			_users = 0;
		}
	}

	private void Release()
	{
		lock (_gate)
		{
			if (_users > 0 && --_users == 0)
			{
				Close();
			}
		}
	}

	// retry if was not able to open the device
	private unsafe void TryOpen()
	{
		try
		{
			_alc = ALContext.GetApi(soft: true);
			_al = AL.GetApi(soft: true);
			_device = _alc.OpenDevice(null!);
			if (_device == null)
			{
				throw new InvalidOperationException("No audio output device is available.");
			}

			var attributes = stackalloc int[] { (int)ContextAttributes.Refresh, MixRefreshHz, 0 };
			_context = _alc.CreateContext(_device, attributes);
			_alc.MakeContextCurrent(_context);
			foreach (var (id, samples) in Samples)
			{
				var buffer = _al.GenBuffer();
				_al.BufferData(buffer, BufferFormat.Mono16, samples, SampleRate);
				var voice = new Voice(buffer, _al.GenSource(), _al.GenSource());
				_al.SetSourceProperty(voice.First, SourceInteger.Buffer, buffer);
				_al.SetSourceProperty(voice.Second, SourceInteger.Buffer, buffer);
				_voices[id] = voice;
			}

			if (_alc.IsExtensionPresent(_device, "ALC_SOFT_device_clock") && _al.IsExtensionPresent("AL_SOFT_source_start_delay"))
			{
				_getInteger64 = (delegate* unmanaged[Cdecl]<Device*, int, int, long*, void>)_alc.GetProcAddress(_device, "alcGetInteger64vSOFT");
				_playAtTime = (delegate* unmanaged[Cdecl]<uint, long, void>)_al.GetProcAddress("alSourcePlayAtTimeSOFT");
				CalibrateClock();
			}
		}
#pragma warning disable CA1031 // A missing native library or audio device surfaces as many exception types; the metronome must keep running silently.
		catch (Exception ex)
#pragma warning restore CA1031
		{
			_logger.Warning(ex, "Audio output is unavailable");
			Close();
		}
	}

	private unsafe void Close()
	{
		if (_al is not null)
		{
			foreach (var voice in _voices.Values)
			{
				_al.DeleteSource(voice.First);
				_al.DeleteSource(voice.Second);
				_al.DeleteBuffer(voice.Buffer);
			}
		}

		_voices.Clear();

		if (_alc is not null)
		{
			if (_context != null)
			{
				_alc.MakeContextCurrent(null);
				_alc.DestroyContext(_context);
			}

			if (_device != null)
			{
				_alc.CloseDevice(_device);
			}
		}

		_al?.Dispose();
		_alc?.Dispose();
		_al = null;
		_alc = null;
		_device = null;
		_context = null;
		_getInteger64 = null;
		_playAtTime = null;
	}

	private sealed class Voice(uint buffer, uint first, uint second)
	{
		private bool _useSecond;

		public uint Buffer => buffer;
		public uint First => first;
		public uint Second => second;

		public uint NextSource()
		{
			_useSecond = !_useSecond;
			return _useSecond ? first : second;
		}
	}

	private sealed class Lease(ClickPlayer owner) : IDisposable
	{
		private int _released;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _released, 1) == 0)
			{
				owner.Release();
			}
		}
	}
}
