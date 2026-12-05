using System.Reflection;
using Xunit;

namespace PatTech.Localization.Tests;

/// <summary>
///     What a package shows the world, as a list a test holds it to (runtime SPEC: What
///     stays public). A package is public API, and what it shows cannot be taken back: a
///     member made public by accident, or one narrowed, shows here as a change to the
///     package's <c>PublicApi.txt</c>, to be seen and meant. Set
///     <c>WORDS_ACCEPT_PUBLIC_API=1</c> and run the suite to write the lists afresh.
/// </summary>
internal static class PublicSurface {
	/// <summary>Every public type of <paramref name="assembly"/> with its public and protected members, in ordinal order.</summary>
	public static string Of(Assembly assembly) {
		const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
		List<string> lines = [];
		//Avalonia's compiled XAML leaves a public type of its own making behind, which is no one's API
		foreach (Type type in assembly.GetExportedTypes()
			.Where(type => type.Namespace != "CompiledAvaloniaXaml")
			.OrderBy(type => type.FullName, StringComparer.Ordinal)) {
			string kind = type.IsInterface ? "interface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class";
			lines.Add($"{kind} {type.FullName}");
			lines.AddRange(type.GetMembers(declared)
				.Where(IsShown)
				.Select(member => $"  {member.MemberType} {member}")
				.OrderBy(line => line, StringComparer.Ordinal));
		}
		return string.Join("\n", lines) + "\n";
	}

	//a property and an event are their accessors, which carry the visibility; a nested type is listed as a type
	private static bool IsShown(MemberInfo member) => member switch {
		MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
		FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
		_ => false,
	};

	/// <summary>Holds <paramref name="assembly"/> to the list at <paramref name="list"/>, a path from the repo's root.</summary>
	public static void Hold(Assembly assembly, string list) {
		DirectoryInfo? root = new(AppContext.BaseDirectory);
		while (root is not null && !File.Exists(Path.Combine(root.FullName, "Words.slnx"))) {
			root = root.Parent;
		}
		Assert.True(root is not null, "the repo's root, by its Words.slnx");
		string path = Path.Combine(root!.FullName, list);
		string shown = Of(assembly);
		if (Environment.GetEnvironmentVariable("WORDS_ACCEPT_PUBLIC_API") == "1") {
			File.WriteAllText(path, shown);
			return;
		}
		Assert.True(File.Exists(path), $"{list} is missing: run once with WORDS_ACCEPT_PUBLIC_API=1");
		string[] listed = File.ReadAllText(path).ReplaceLineEndings("\n").Split('\n');
		string[] now = shown.Split('\n');
		string[] added = [.. now.Except(listed)];
		string[] gone = [.. listed.Except(now)];
		Assert.True(added.Length == 0 && gone.Length == 0,
			$"{list} no longer matches the package.\nNow public and not listed:\n{string.Join("\n", added)}\nListed and no longer public:\n{string.Join("\n", gone)}");
	}
}
