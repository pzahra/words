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
	/// or field (or, inside a method, to its own marked parameter); and what a
	/// marked field, property or parameter is declared with, an initializer or a
	/// default. An array is checked element by element.
	/// </para>
	/// <para>
	/// What a marked member hands back is held to the same promise. Each value a
	/// method marked <c>[return: Localized]</c> returns, each value a marked
	/// property's getter returns, and each value a method assigns to its marked
	/// <c>out</c> parameter must be localized, and a call to the method or a read of
	/// the property counts as localized in turn. What is checked is text, a
	/// <c>string</c> or strings written out in an array or a collection; anything else
	/// returned, a <c>Task&lt;string&gt;</c> made by hand, a query, an array held in a
	/// variable, is taken at the mark's word. A member that makes its own text,
	/// a lookup, a renderer, a join of labels it vouches for, says so with
	/// <see cref="Origin"/>, and is not checked.
	/// </para>
	/// <para>
	/// An override or an implementation that carries no mark of its own answers to
	/// the mark of the member it overrides or implements.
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
	public class LocalizedAttribute : Attribute
	{
		/// <summary>
		/// Says the marked member is where its text becomes localized, rather than
		/// where localized text is passed on, so the analyzer does not check what it
		/// hands back.
		/// </summary>
		/// <remarks>
		/// It speaks for what a member hands out: a method's return
		/// (<c>[return: Localized(Origin = true)]</c>), a property's or an indexer's
		/// getter, and an <c>out</c> parameter. What is assigned to an origin's
		/// property is still checked. On any other parameter and on a field it says
		/// nothing. On an interface's or an abstract member it says that each
		/// implementation makes its own text.
		/// <example>
		/// <code>
		/// [return: Localized(Origin = true)]
		/// static string Missing(string key) => $"#{key}#";
		/// </code>
		/// </example>
		/// </remarks>
		public bool Origin { get; set; }
	}
}
