using Magnifier.Lens;
using NUnit.Framework;

namespace Magnifier.Tests;

[TestFixture]
public class MagnifierSessionTests
{
	private static readonly LensOptions Options = new(2, 560, 320, LensShape.RoundedRectangle);

	[Test]
	public async Task ToggleTurnsOnThenOff()
	{
		var platform = new FakePlatform();
		using var session = new MagnifierSession(platform);

		await session.ToggleAsync("app", Options, CancellationToken.None);
		Assert.That(session.IsActive, Is.True);

		await session.ToggleAsync("app", Options, CancellationToken.None);
		Assert.Multiple(() =>
		{
			Assert.That(session.IsActive, Is.False);
			Assert.That(platform.Starts, Is.EqualTo(1));
			Assert.That(platform.Stops, Is.EqualTo(1));
		});
	}

	[Test]
	public async Task ConcurrentTogglesRunOneAtATime()
	{
		var platform = new FakePlatform();
		using var session = new MagnifierSession(platform);

		await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => session.ToggleAsync("app", Options, CancellationToken.None)));

		Assert.Multiple(() =>
		{
			Assert.That(platform.MaxConcurrent, Is.EqualTo(1));
			Assert.That(session.IsActive, Is.False, "An even number of presses ends off");
		});
	}

	[Test]
	public async Task StartingTheSameLensTwiceIsANoOp()
	{
		var platform = new FakePlatform();
		using var session = new MagnifierSession(platform);

		await session.StartAsync("app", Options, CancellationToken.None);
		await session.StartAsync("app", Options, CancellationToken.None);

		Assert.That(platform.Starts, Is.EqualTo(1));
	}

	[Test]
	public async Task StartingWithOtherOptionsRestarts()
	{
		var platform = new FakePlatform();
		using var session = new MagnifierSession(platform);

		await session.StartAsync("app", Options, CancellationToken.None);
		await session.StartAsync("app", Options with { Zoom = 3 }, CancellationToken.None);

		Assert.That(platform.Starts, Is.EqualTo(2));
	}

	[Test]
	public async Task AStartWaitingOnTheUserCountsAsOnSoTheNextPressCancelsIt()
	{
		var platform = new FakePlatform { NextResult = LensStartResult.AwaitingSelection };
		using var session = new MagnifierSession(platform);

		var result = await session.ToggleAsync("app", Options, CancellationToken.None);
		await session.ToggleAsync("app", Options, CancellationToken.None);

		Assert.Multiple(() =>
		{
			Assert.That(result, Is.EqualTo(LensStartResult.AwaitingSelection));
			Assert.That(platform.Starts, Is.EqualTo(1));
			Assert.That(platform.Stops, Is.EqualTo(1));
		});
	}

	[Test]
	public async Task AFailedStartIsReportedAndLeavesItOff()
	{
		var platform = new FakePlatform { NextResult = LensStartResult.TargetNotRunning };
		using var session = new MagnifierSession(platform);

		var result = await session.ToggleAsync("app", Options, CancellationToken.None);

		Assert.Multiple(() =>
		{
			Assert.That(result, Is.EqualTo(LensStartResult.TargetNotRunning));
			Assert.That(session.IsActive, Is.False);
		});
	}

	private sealed class FakePlatform : ILensPlatform
	{
		private int _concurrent;

		public LensStartResult NextResult { get; init; } = LensStartResult.Started;

		public int Starts { get; private set; }

		public int Stops { get; private set; }

		public int MaxConcurrent { get; private set; }

		public bool IsActive { get; private set; }

		public async Task<LensStartResult> StartAsync(string target, LensOptions options, CancellationToken cancellationToken)
		{
			await EnterAsync();
			Starts++;
			IsActive = NextResult is LensStartResult.Started or LensStartResult.AwaitingSelection;
			Interlocked.Decrement(ref _concurrent);
			return NextResult;
		}

		public async Task StopAsync()
		{
			await EnterAsync();
			Stops++;
			IsActive = false;
			Interlocked.Decrement(ref _concurrent);
		}

		private async Task EnterAsync()
		{
			MaxConcurrent = Math.Max(MaxConcurrent, Interlocked.Increment(ref _concurrent));
			await Task.Yield();
		}
	}
}
