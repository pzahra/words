using PatTech.Localization;
using PatTech.Utils;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PatTech.Localization.Authoring {

	public class WordsKey : ViewModelBase {
		/// <summary>The key's name as its file writes it, <c>view.key</c> or <c>$constant</c>: its file holds it by this name (<see cref="WordsFile.Keys"/>).</summary>
		public string BlockKey { get; set => ChangeProperty(ref field, value); }

		public bool IsConstant { get; set => ChangeProperty(ref field, value); }

		public string DefaultValue { get; set => ChangeProperty(ref field, value); }

		public string Context { get; set => ChangeProperty(ref field, value); }

		public string Comment { get; set => ChangeProperty(ref field, value); }

		/// <summary>
		///     The review flag's text, <c>stale=</c>: <see langword="null"/> while the hand is
		///     down, and up, what the file gives it, a stamp when the editor raised it, or
		///     none (the editor's SPEC: Spreadsheets, The review flag's text).
		/// </summary>
		public string? Review { get; set => _ = ChangeProperty(ref field, value) && AffectProperty(nameof(NeedsReview)); }

		/// <summary>Whether the hand is up: the review flag is there, with words or without.</summary>
		public bool NeedsReview => Review is not null;

		public ObservableCollection<WordsParameter> Parameters { get; } = [];

		public Dictionary<string, WordsEntry> Entries { get; } = [];

		/// <summary>
		///     The default's plural forms by CLDR category, <c>value#other</c>; the plain
		///     value is the <c>one</c> form, implied (runtime SPEC: Plural forms). Only
		///     CLDR's categories are written, and an empty form is none.
		/// </summary>
		public Dictionary<string, string> Forms { get; } = [];

		public WordsKey(string blockKey) {
			BlockKey = blockKey;
			DefaultValue = "";
			Context = "";
			Comment = "";
		}

		public WordsKey(WordsKey original) {
			BlockKey = original.BlockKey;
			IsConstant = original.IsConstant;
			DefaultValue = original.DefaultValue;
			Context = original.Context;
			Comment = original.Comment;
			Review = original.Review;
			Entries = original.Entries.ToDictionary(k => k.Key, v => new WordsEntry(v.Value));
			Forms = new(original.Forms);
			foreach (WordsParameter parameter in original.Parameters) {
				Parameters.Add(new WordsParameter(parameter));
			}
		}

		public bool IsEmpty()
			=> IsConstant == false
			&& DefaultValue == ""
			&& Context == ""
			&& Comment == ""
			&& Parameters.Count == 0
			&& Review is null
			&& !Forms.HasWords()
			&& Entries.Values.All(entry => entry.IsEmpty());

		public bool HasStaleValue(string languageCode)
			=> Entries.TryGetValue(languageCode, out var entry) && entry.Stale is not null;

		/// <summary>A copy of each language's entry, by code: what a change about to clear them keeps.</summary>
		public IReadOnlyDictionary<string, WordsEntry> CopyEntries() => Entries.ToDictionary(pair => pair.Key, pair => new WordsEntry(pair.Value));

		/// <summary>Puts kept entries (<see cref="CopyEntries"/>) back, each a copy, so the kept ones stay as they were.</summary>
		public void PutBackEntries(IReadOnlyDictionary<string, WordsEntry> kept) {
			foreach (var (code, entry) in kept) {
				Entries[code] = new WordsEntry(entry);
			}
		}

		/// <summary>A copy of the parameters as they stand: what a change to them is made against.</summary>
		public IReadOnlyList<WordsParameter> CopyParameters() => [.. Parameters.Select(parameter => new WordsParameter(parameter))];

		/// <summary>Puts kept parameters (<see cref="CopyParameters"/>) back in place of the key's, each a copy.</summary>
		public void PutBackParameters(IEnumerable<WordsParameter> kept) {
			Parameters.Clear();
			foreach (WordsParameter parameter in kept) {
				Parameters.Add(new WordsParameter(parameter));
			}
		}

		/// <summary>
		///     The translations a change to the default leaves stale: every language
		///     with words of its own and no stale mark yet. A mark already there
		///     stays, since its words and its date say how long the translation has
		///     gone unreviewed and why. An empty translation is missing, not stale.
		/// </summary>
		public IEnumerable<string> TranslationsToStale()
			=> Entries.Where(pair => pair.Value.Stale is null && (pair.Value.Value != "" || pair.Value.Forms.HasWords())).Select(pair => pair.Key);

		/// <summary>The stale mark Wordsmith and <c>words</c> write when the default changes: the time, in the invariant culture.</summary>
		public static string StaleStamp(DateTimeOffset now) => now.ToString(CultureInfo.InvariantCulture);

		/// <summary>
		///     True when a regional variant of <paramref name="languageCode"/>
		///     (<c>en-GB</c> for <c>en</c>) carries a value of its own, so what the
		///     family renders is overridden somewhere below it.
		/// </summary>
		public bool HasRegionalOverride(string languageCode) {
			string prefix = languageCode + "-";
			foreach (var (code, entry) in Entries) {
				if (code.StartsWith(prefix, StringComparison.Ordinal) && entry.Value != "") {
					return true;
				}
			}
			return false;
		}
	}

	public class WordsEntry : ViewModelBase {
		public string Value { get; set => ChangeProperty(ref field, value); }

		public string? Stale { get; set => ChangeProperty(ref field, value); }

		public string Context { get; set => ChangeProperty(ref field, value); }

		public string Comment { get; set => ChangeProperty(ref field, value); }

		/// <summary>The language's plural forms by CLDR category, <c>value-xx#few</c>, as <see cref="WordsKey.Forms"/> holds the default's.</summary>
		public Dictionary<string, string> Forms { get; } = [];

		public WordsEntry() {
			Value = "";
			Stale = null;
			Context = "";
			Comment = "";
		}

		public WordsEntry(WordsEntry original) {
			Value = original.Value;
			Stale = original.Stale;
			Context = original.Context;
			Comment = original.Comment;
			Forms = new(original.Forms);
		}

		public bool IsEmpty()
			=> Value == ""
			&& Stale is null
			&& Context == ""
			&& Comment == ""
			&& !Forms.HasWords();
	}

	/// <summary>Plural forms as the model holds them: category → text, an empty text being no form.</summary>
	public static class PluralFormsExtensions {
		/// <summary>True when any form has words.</summary>
		public static bool HasWords(this IReadOnlyDictionary<string, string> forms) => forms.Values.Any(text => text != "");

		/// <summary>The forms with words, in CLDR's order; a category CLDR does not have is left out.</summary>
		public static IEnumerable<KeyValuePair<string, string>> Written(this IReadOnlyDictionary<string, string> forms) {
			foreach (string form in PluralRules.Names) {
				if (forms.TryGetValue(form, out string? text) && text != "") {
					yield return new(form, text);
				}
			}
		}

		/// <summary>Writes a form's text; an empty one is removed, as a form with no words is none. True when it changed.</summary>
		public static bool Write(this Dictionary<string, string> forms, string category, string text) {
			if (text == "") {
				return forms.Remove(category);
			}
			if (forms.GetValueOrDefault(category) == text) {
				return false;
			}
			forms[category] = text;
			return true;
		}
	}

	public class LanguageEntry : ViewModelBase {
		public string Code { get; set => ChangeProperty(ref field, value); }
		/// <summary>From Value</summary>
		public string NativeName { get; set => Rename(ref field, value); }
		/// <summary>From Comment: the name in the default's language, empty when none was given (and none is written).</summary>
		public string EnglishName { get; set => Rename(ref field, value); } = "";
		/// <summary>The name to show: <see cref="EnglishName"/>, or <see cref="NativeName"/> without one.</summary>
		public string DisplayName => EnglishName != "" ? EnglishName : NativeName;

		private void Rename(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string property = "") {
			if (ChangeProperty(ref field, value, property)) {
				AffectProperty(nameof(DisplayName));
			}
		}

		public LanguageEntry(string code, string nativeName) {
			Code = code;
			NativeName = nativeName;
		}

		/// <summary>
		///     A placeholder for a language that has entries but no top-of-file
		///     label: shown as <c>!code</c> so it stays selectable, never written
		///     back as a label. <see cref="IsPlaceholder"/> recognizes it.
		/// </summary>
		public LanguageEntry(string code) {
			Code = code;
			NativeName = "!" + code;
		}

		public bool IsPlaceholder => NativeName == $"!{Code}";

		public LanguageEntry(LanguageEntry other) {
			Code = other.Code;
			NativeName = other.NativeName;
			EnglishName = other.EnglishName;
		}
	}

	/// <summary>
	///     A parameter's definition, the programmer's (editor SPEC: Parameters → In the
	///     file): <c>param-x=type:Description</c>, what the code passes for <c>{x}</c> and
	///     what it is, for the translator. A value to try it with is the editor's
	///     session's, never the document's.
	/// </summary>
	public class WordsParameter : ViewModelBase {
		/// <summary>The parameter as the text names it: <c>0</c> for <c>{0}</c>, <c>Name</c> for <c>{Name}</c>.</summary>
		public string Key {
			get => field;
			set => ChangeProperty(ref field, value);
		}

		/// <summary>What it is, for the translator.</summary>
		public string Description {
			get => field;
			set => ChangeProperty(ref field, value);
		}

		/// <summary>What the code passes.</summary>
		public WordsParameterType DataType {
			get => field;
			set => ChangeProperty(ref field, value);
		}

		public WordsParameter(string key, WordsParameterType dataType, string description) {
			Key = key;
			DataType = dataType;
			Description = description;
		}

		public WordsParameter(WordsParameter parameter) {
			Key = parameter.Key;
			Description = parameter.Description;
			DataType = parameter.DataType;
		}

		/// <summary>The field's text as the writer writes it (<see cref="WordsParameterType.Join"/>).</summary>
		public string FieldText => WordsParameterType.Join(DataType, Description);

		/// <summary>Whether two lists define the same parameters in the same order: name, type and description alike.</summary>
		public static bool Same(IReadOnlyList<WordsParameter> a, IReadOnlyList<WordsParameter> b)
			=> a.Count == b.Count && a.Zip(b).All(pair => pair.First.Key == pair.Second.Key
				&& pair.First.Description == pair.Second.Description
				&& Equals(pair.First.DataType, pair.Second.DataType));
	}

	/// <summary>
	///     What the code passes for a parameter (editor SPEC: Parameters → Types): one of
	///     six, named in any case, each read from an input in the invariant culture, as
	///     the file's own numbers are. <c>enum</c> carries a key prefix, its members the
	///     keys directly under it. 1.3.0's names read as the short ones, and are written
	///     short.
	/// </summary>
	public sealed record WordsParameterType {
		/// <summary>Free text.</summary>
		public static WordsParameterType Str { get; } = new("str");
		/// <summary>A whole number, an <see cref="int"/>.</summary>
		public static WordsParameterType Int { get; } = new("int");
		/// <summary>A number with a fraction, a <see cref="double"/>.</summary>
		public static WordsParameterType Real { get; } = new("real");
		/// <summary>A span, a <see cref="TimeSpan"/>: <c>1:30:00</c>.</summary>
		public static WordsParameterType Time { get; } = new("time");
		/// <summary>A moment, a <see cref="DateTimeOffset"/>: <c>2026-10-10 09:30</c>, UTC unless it says otherwise.</summary>
		public static WordsParameterType Date { get; } = new("date");

		/// <summary>The five no prefix completes, in the order a list offers them.</summary>
		public static IReadOnlyList<WordsParameterType> Plain { get; } = [Str, Int, Real, Time, Date];

		/// <summary>One of the keys directly under <paramref name="prefix"/>: <c>enum(enums.brew)</c>.</summary>
		public static WordsParameterType Enum(string prefix) => new("enum", prefix);

		//1.3.0's names, which a file it wrote still holds
		private static readonly Dictionary<string, WordsParameterType> legacy = new(StringComparer.OrdinalIgnoreCase) {
			["String"] = Str, ["Integer"] = Int, ["Double"] = Real, ["TimeSpan"] = Time, ["DateTimeOffset"] = Date,
		};
		private static readonly Regex rxEnum = new(@"^enum\((?<prefix>[^()]*)\)\z", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture);

		private WordsParameterType(string name, string? prefix = null) {
			Name = name;
			Prefix = prefix;
		}

		/// <summary>The type's word, short and lower case: <c>str</c>, <c>enum</c>.</summary>
		public string Name { get; }
		/// <summary>An <c>enum</c>'s key prefix, as written; <see langword="null"/> for the others.</summary>
		public string? Prefix { get; }

		/// <summary>The type as the file writes it: <c>int</c>, <c>enum(enums.brew)</c>.</summary>
		public override string ToString() => Prefix is null ? Name : $"{Name}({Prefix})";

		/// <summary>
		///     The type <paramref name="text"/> names, in any case: one of the six, its
		///     <c>enum</c> with a prefix that is a key's name, or one of 1.3.0's names.
		/// </summary>
		public static bool TryParse(string text, [NotNullWhen(true)] out WordsParameterType? type) {
			type = Plain.FirstOrDefault(plain => string.Equals(plain.Name, text, StringComparison.OrdinalIgnoreCase))
				?? legacy.GetValueOrDefault(text)
				?? (rxEnum.Match(text) is { Success: true } match && WordsParser.IsKeyName(match.Groups["prefix"].Value) ? Enum(match.Groups["prefix"].Value) : null);
			return type is not null;
		}

		/// <summary>
		///     A <c>param-x</c> field's text read: the words before the first <c>:</c> are
		///     the type only where they name one, so <c>the file: its full path</c> is a
		///     <c>str</c>'s description, whole, and so is a text with no <c>:</c>.
		/// </summary>
		public static (WordsParameterType Type, string Description) Split(string text) {
			int colon = text.IndexOf(':');
			return colon >= 0 && TryParse(text[..colon], out var type) ? (type, text[(colon + 1)..]) : (Str, text);
		}

		/// <summary>
		///     A <c>param-x</c> field's text as the writer writes it: the type before a
		///     <c>:</c> wherever it is not <c>str</c>, and for a <c>str</c> only where the
		///     description's own first words would read as a type.
		/// </summary>
		public static string Join(WordsParameterType type, string description)
			=> type == Str && Split(description) == (Str, description) ? description : $"{type}:{description}";

		/// <summary>
		///     What the code would pass, read from <paramref name="input"/> in the
		///     invariant culture: the text, the number, the span or the moment; for an
		///     <c>enum</c>, the member the input names under the prefix, as a describable
		///     built off its key (<see cref="Describable.OfKey"/>), which a template
		///     describes in its own words, as it describes an app's enum.
		/// </summary>
		/// <param name="name">The parameter's name, for the complaint.</param>
		/// <param name="input">What was typed.</param>
		/// <exception cref="FormatException">The input is none of what the type reads.</exception>
		public object Read(string name, string input) {
			object? value = Name switch {
				"int" => int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out int whole) ? whole : null,
				"real" => double.TryParse(input, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double real) ? real : null,
				"time" => TimeSpan.TryParse(input, CultureInfo.InvariantCulture, out TimeSpan span) ? span : null,
				"date" => DateTimeOffset.TryParse(input, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset moment) ? moment : null,
				"enum" => WordsParser.IsKeySegment(input) ? Describable.OfKey($"{Prefix}.{input}") : null,
				_ => input,
			};
			return value ?? throw new FormatException(Name switch {
				"int" => $"{{{name}}}: \"{input}\" is no whole number, such as 42",
				"real" => $"{{{name}}}: \"{input}\" is no number, such as 1.5",
				"time" => $"{{{name}}}: \"{input}\" is no span of time, such as 1:30:00",
				"date" => $"{{{name}}}: \"{input}\" is no moment, such as 2026-10-10 09:30",
				_ => $"{{{name}}}: \"{input}\" is no member under {Prefix}",
			});
		}
	}

	/// <summary>
	///     Resolves a key against stacked stores the way the runtime flattens the
	///     files it loads: a key, or a reference like <c>{&gt;group.key}</c> or
	///     <c>{$constant}</c>, is the name a file writes, there when any store has it.
	///     Its words are merged by language first, as the runtime merges each
	///     language's files: at each of the language, its family and the default, the
	///     plain value and each form are the latest store's that has them, so an
	///     earlier file's translation stands beside a later file's default. The value
	///     is then the first of those levels that has one, and a plural form,
	///     <c>key#few</c>, is there when the key has it at the first of them that has
	///     any of its words.
	/// </summary>
	public abstract class WordsProviderBase : IWordsProvider {
		//latest first
		private readonly IReadOnlyDictionary<string, WordsKey>[] stores;

		/// <param name="stores">Each file's keys by name, in precedence order: a later store wins.</param>
		protected WordsProviderBase(IEnumerable<IReadOnlyDictionary<string, WordsKey>> stores) {
			this.stores = [.. stores.Reverse()];
		}

		public string this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);

		public bool ContainsKey(string key) => TryGetValue(key, out _);

		//the key in each store that has it, the latest first
		private List<WordsKey> Find(string key) {
			List<WordsKey> words = [];
			foreach (var store in stores) {
				if (store.TryGetValue(key, out var word)) {
					words.Add(word);
				}
			}
			return words;
		}

		public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value) {
			if (Find(key) is { Count: > 0 } words) {
				value = Value(words);
				return true;
			}
			//a constant has no forms, as the runtime reads it, whatever its block keeps
			int mark = key.LastIndexOf('#');
			if (mark > 0 && key[0] != '$' && Find(key[..mark]) is { Count: > 0 } owners && Form(owners, key[(mark + 1)..]) is { Length: > 0 } form) {
				value = form;
				return true;
			}
			value = null;
			return false;
		}

		/// <summary>What the key reads as, given as each store that has it holds it, the latest first.</summary>
		protected abstract string Value(IReadOnlyList<WordsKey> words);

		/// <summary>The key's <paramref name="form"/>, given as in <see cref="Value"/>, or empty when it has none.</summary>
		protected abstract string Form(IReadOnlyList<WordsKey> words, string form);

		/// <summary>The default's plain value: the latest store's that has one, or empty.</summary>
		protected static string DefaultValue(IReadOnlyList<WordsKey> words) => First(words.Select(word => word.DefaultValue));

		/// <summary>The default's <paramref name="form"/>: the latest store's that has it, or empty.</summary>
		protected static string DefaultForm(IReadOnlyList<WordsKey> words, string form) => First(words.Select(word => word.Forms.GetValueOrDefault(form, "")));

		/// <summary>The first text with words, or empty: an empty text is none.</summary>
		protected static string First(IEnumerable<string> texts) => texts.FirstOrDefault(text => text != "") ?? "";
	}

	/// <summary>The defaults' words.</summary>
	/// <param name="stores">Each file's keys by name, in precedence order: a later store wins.</param>
	public class DefaultWordsProvider(IEnumerable<IReadOnlyDictionary<string, WordsKey>> stores) : WordsProviderBase(stores) {
		/// <summary>The defaults' words in one store.</summary>
		public DefaultWordsProvider(IReadOnlyDictionary<string, WordsKey> keys) : this([keys]) {
		}

		protected override string Value(IReadOnlyList<WordsKey> words) => DefaultValue(words);

		protected override string Form(IReadOnlyList<WordsKey> words, string form) => DefaultForm(words, form);
	}

	/// <summary>A language's words, falling back as the runtime falls back.</summary>
	/// <param name="stores">Each file's keys by name, in precedence order: a later store wins.</param>
	/// <param name="code">The language.</param>
	public class LanguageWordsProvider(IEnumerable<IReadOnlyDictionary<string, WordsKey>> stores, string code) : WordsProviderBase(stores) {
		/// <summary>A language's words in one store.</summary>
		public LanguageWordsProvider(IReadOnlyDictionary<string, WordsKey> keys, string code) : this([keys], code) {
		}

		//the code, then each shorter one it falls back to, as the runtime flattens them
		private readonly string[] chain = LanguageCode.TryParse(code, out var parsed) ? [.. parsed.Chain.Select(level => level.ToString())] : [code];

		//the language's, else the first shorter code's, else the default's; at each, the latest store's
		protected override string Value(IReadOnlyList<WordsKey> words) {
			foreach (string level in chain) {
				if (First(Entries(words, level).Select(entry => entry.Value)) is { Length: > 0 } value) {
					return value;
				}
			}
			return DefaultValue(words);
		}

		//the forms of the first level with any of the key's words in any store; of those, the latest store's
		protected override string Form(IReadOnlyList<WordsKey> words, string form) {
			foreach (string level in chain) {
				var entries = Entries(words, level);
				if (entries.Any(entry => entry.Value != "" || entry.Forms.HasWords())) {
					return First(entries.Select(entry => entry.Forms.GetValueOrDefault(form, "")));
				}
			}
			return DefaultForm(words, form);
		}

		//the level's entry in each store that has one, the latest first
		private static List<WordsEntry> Entries(IReadOnlyList<WordsKey> words, string level)
			=> [.. words.Select(word => word.Entries.GetValueOrDefault(level)).OfType<WordsEntry>()];
	}
}
