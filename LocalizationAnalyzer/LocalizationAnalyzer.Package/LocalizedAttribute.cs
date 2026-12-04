using System;

namespace PatTech.Localization
{
	/// <summary>
	/// Declares that the marked parameter, property, field, or return value expects
	/// localized text rather than a raw, hard-coded string.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Applying this attribute enlists the target in analyzer rule
	/// <c>PTL001</c> ("Expecting localized value"): whatever the target is handed
	/// must itself be localized, or the analyzer reports a warning at the offending
	/// expression. That is an argument passed to a marked parameter of a method, a
	/// constructor, an indexer or an attribute; a value assigned to a marked property
	/// or field (or, inside a method, to its own marked <c>ref</c> or <c>out</c>
	/// parameter); and what a marked field, property or parameter is declared with,
	/// an initializer or a default. An array is checked element by element.
	/// </para>
	/// <para>
	/// On a return value, <c>[return: Localized]</c> is a promise the analyzer takes
	/// at its word: a call to the method counts as localized. What the method returns
	/// is checked for one thing only, a constant string, which can be no translation.
	/// </para>
	/// <para>
	/// An expression counts as localized when it reads from another
	/// <see cref="LocalizedAttribute"/>-marked member (including indexers such as a
	/// Words lookup) or calls a method whose return value is marked
	/// <c>[return: Localized]</c>. String literals, interpolated strings, and
	/// unmarked members all trigger the warning. The analyzer looks through
	/// parentheses, <c>await</c>, <c>?.</c>, <c>??</c>, conditional (<c>?:</c>) expressions, and
	/// <c>switch</c> expressions, flagging only the branches that misbehave.
	/// </para>
	/// <example>
	/// <code>
	/// static void WriteLocal([Localized] string message) { ... }
	///
	/// WriteLocal(Words.Known["main.greeting"]); // fine
	/// WriteLocal("hello");                      // warning PTL001
	/// </code>
	/// </example>
	/// </remarks>
	[AttributeUsage(
		AttributeTargets.Parameter
		| AttributeTargets.ReturnValue
		| AttributeTargets.Property
		| AttributeTargets.Field,
		AllowMultiple = false)]
	public class LocalizedAttribute : Attribute { }
}
