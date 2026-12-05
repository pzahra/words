using Xunit;

namespace PatTech.Localization.Tests;

/// <summary>Core and the WPF package show what their lists say, and nothing else (runtime SPEC: What stays public).</summary>
public class PublicSurfaceTests {
	[Fact]
	public void Core_ShowsWhatItsListSays()
		=> PublicSurface.Hold(typeof(Words).Assembly, "Localization-Core/PublicApi.txt");

	[Fact]
	public void Wpf_ShowsWhatItsListSays()
		=> PublicSurface.Hold(typeof(Wpf.WordsExtension).Assembly, "Localization-Wpf/PublicApi.txt");
}
