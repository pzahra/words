using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace PatTech.Localization.Tests;

/// <summary>
///     Who sees a package's internals (runtime SPEC: What stays public): Core names
///     the tooling and the suites, and no UI package, which builds on the public
///     surface alone so a package for another framework can too.
/// </summary>
public class FriendsTests {
	private static string[] FriendsOf(Assembly assembly)
		=> [.. assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(friend => friend.AssemblyName).Order(StringComparer.Ordinal)];

	[Fact]
	public void Core_NamesTheToolingAndTheSuites_AndNoUiPackage()
		=> Assert.Equal(
			["Localization-Tests", "LocalizationAnalyzer.Test", "PatTech.Localization.Authoring", "WordsEdit.Tests", "Wordsmith", "words"],
			FriendsOf(typeof(Words).Assembly));

	[Fact]
	public void Wpf_NamesItsSuiteAlone()
		=> Assert.Equal(["Localization-Tests"], FriendsOf(typeof(Wpf.WordsExtension).Assembly));
}
