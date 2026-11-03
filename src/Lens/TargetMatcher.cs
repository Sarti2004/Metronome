namespace Magnifier.Lens;

/// <summary>
/// Matches a configured target against an application's identifier or display name, ignoring case. A trailing
/// <c>*</c> matches by prefix, so <c>com.steinberg.dorico*</c> keeps working across Dorico's major versions,
/// whose bundle identifiers include the version number.
/// </summary>
internal static class TargetMatcher
{
	public static bool Matches(string pattern, string? identifier, string? displayName)
	{
		var trimmed = pattern.Trim();
		if (trimmed.Length == 0 || trimmed == "*")
		{
			return false;
		}

		return MatchesOne(trimmed, identifier) || MatchesOne(trimmed, displayName);
	}

	private static bool MatchesOne(string pattern, string? value)
	{
		if (string.IsNullOrEmpty(value))
		{
			return false;
		}

		return pattern.EndsWith('*')
			? value.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
			: value.Equals(pattern, StringComparison.OrdinalIgnoreCase);
	}
}
