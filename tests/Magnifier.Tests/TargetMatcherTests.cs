using Magnifier.Lens;
using NUnit.Framework;

namespace Magnifier.Tests;

[TestFixture]
public class TargetMatcherTests
{
	[TestCase("com.steinberg.dorico*", "com.steinberg.dorico6", "Dorico 6", true)]
	[TestCase("com.steinberg.dorico*", "com.steinberg.dorico7", "Dorico 7", true)]
	[TestCase("COM.STEINBERG.DORICO6", "com.steinberg.dorico6", null, true)]
	[TestCase("Dorico 6", "com.steinberg.dorico6", "Dorico 6", true)]
	[TestCase("dorico*", "com.steinberg.dorico6", "Dorico 6", true)]
	[TestCase("com.steinberg.dorico", "com.steinberg.dorico6", "Dorico 6", false)]
	[TestCase("Dorico*", "com.steinberg.dorico6", "Dorico 6", true)]
	[TestCase("Dorico*", "Dorico6", "Dorico6.exe", true)]
	[TestCase("Dorico6.exe", "Dorico6", "Dorico6.exe", true)]
	[TestCase("com.steinberg.dorico*", "com.apple.finder", "Finder", false)]
	[TestCase("*", "com.apple.finder", "Finder", false)]
	[TestCase("  ", "com.apple.finder", "Finder", false)]
	[TestCase("Finder", null, null, false)]
	public void Matches(string pattern, string? identifier, string? name, bool expected)
		=> Assert.That(TargetMatcher.Matches(pattern, identifier, name), Is.EqualTo(expected));
}
