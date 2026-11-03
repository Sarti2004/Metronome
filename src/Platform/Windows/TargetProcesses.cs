using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Magnifier.Lens;

namespace Magnifier.Platform.Windows;

/// <summary>The running processes a target matches, held so their exit can be noticed.</summary>
[SupportedOSPlatform("windows")]
internal sealed class TargetProcesses : IDisposable
{
	private readonly List<Process> _processes;

	private TargetProcesses(List<Process> processes)
	{
		_processes = processes;
		ProcessIds = processes.Select(process => process.Id).ToHashSet();
	}

	public IReadOnlySet<int> ProcessIds { get; }

	public bool AnyRunning
	{
		get
		{
			foreach (var process in _processes)
			{
				try
				{
					if (!process.HasExited)
					{
						return true;
					}
				}
				catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
				{
					// An elevated target cannot be queried, and it counts as running until its windows say otherwise.
					return true;
				}
			}

			return false;
		}
	}

	/// <summary>Matches the executable's name, with or without its extension.</summary>
	public static TargetProcesses Find(string target)
	{
		var matches = new List<Process>();
		foreach (var process in Process.GetProcesses())
		{
			if (TargetMatcher.Matches(target, process.ProcessName, process.ProcessName + ".exe"))
			{
				matches.Add(process);
			}
			else
			{
				process.Dispose();
			}
		}

		return new TargetProcesses(matches);
	}

	public void Dispose()
	{
		foreach (var process in _processes)
		{
			process.Dispose();
		}

		_processes.Clear();
	}
}
