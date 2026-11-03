using System.Runtime.Versioning;
using Magnifier.Lens;

namespace Magnifier.Platform.Mac;

/// <summary>The running applications a target matches, held retained so their exit can be noticed.</summary>
[SupportedOSPlatform("macos")]
internal sealed class TargetApplications : IDisposable
{
	private readonly List<nint> _applications;

	private TargetApplications(List<nint> applications, HashSet<int> processIds)
	{
		_applications = applications;
		ProcessIds = processIds;
	}

	public IReadOnlySet<int> ProcessIds { get; }

	public bool AnyRunning
	{
		get
		{
			foreach (var application in _applications)
			{
				if (!Objc.SendBool(application, Objc.Sel("isTerminated")))
				{
					return true;
				}
			}

			return false;
		}
	}

	public static TargetApplications Find(string target)
	{
		using var pool = new AutoreleaseScope();
		var workspace = Objc.Send(Objc.Class("NSWorkspace"), Objc.Sel("sharedWorkspace"));
		var running = Objc.Send(workspace, Objc.Sel("runningApplications"));
		var count = (nuint)Objc.SendLong(running, Objc.Sel("count"));

		var applications = new List<nint>();
		var processIds = new HashSet<int>();
		for (nuint index = 0; index < count; index++)
		{
			var application = Objc.Send(running, Objc.Sel("objectAtIndex:"), index);
			var identifier = Objc.ToManagedString(Objc.Send(application, Objc.Sel("bundleIdentifier")));
			var name = Objc.ToManagedString(Objc.Send(application, Objc.Sel("localizedName")));
			if (TargetMatcher.Matches(target, identifier, name))
			{
				applications.Add(Objc.Retain(application));
				processIds.Add(Objc.SendInt(application, Objc.Sel("processIdentifier")));
			}
		}

		return new TargetApplications(applications, processIds);
	}

	public void Dispose()
	{
		foreach (var application in _applications)
		{
			Objc.Release(application);
		}

		_applications.Clear();
	}
}
