using PatTech.Localization.Avalonia;
using Xunit;

namespace PatTech.Localization.Tests;

/// <summary>
///     The Avalonia package shows what its list says (runtime SPEC: What stays public). The
///     two packages are one source built twice, and each has a list of its own.
/// </summary>
public class AvaPublicSurfaceTests {
	[Fact]
	public void Avalonia_ShowsWhatItsListSays()
#if AVALONIA12
		=> PublicSurface.Hold(typeof(WordsExtension).Assembly, "Localization-Ava12/PublicApi.txt");
#else
		=> PublicSurface.Hold(typeof(WordsExtension).Assembly, "Localization-Ava/PublicApi.txt");
#endif
}
