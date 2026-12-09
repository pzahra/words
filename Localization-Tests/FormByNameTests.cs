using Xunit;

namespace PatTech.Localization.Tests;

/// <summary>
///     A form by name (SPEC: A form by name): <c>{&gt;word#other}</c> reads what a count
///     in that category reads, and no word of a key refers to another of its own. The
///     warnings go through <see cref="Words.Logger"/>, hence the shared collection.
/// </summary>
[Collection("Words globals")]
public class FormByNameTests {
	private sealed class CaptureLogger : ITakeException {
		public readonly List<string> Messages = [];
		public void Warn(string text) => Messages.Add(text);
		public void Error(Exception exception, string message) => Messages.Add(message);
	}

	private const string StandInMark = "🎲";

	private const string Ini = """
		value=!en
		value-ru=Русский
		value-ja=日本語
		value-fr=Français
		value-fil=Filipino

		[$app]
		value=Words

		[file]
		value=file
		value#other=files
		value-ru=файл
		value-ru#few=файла
		value-ru#many=файлов
		value-ru#other=файла
		value-ja=ファイル
		value-fr=fichier
		value-fr#other=fichiers
		value-fil=file

		[box]
		value=box
		value#other=boxes
		value-ru=коробка
		value-ru#other=коробки

		[solo]
		value=solo
		value-ru=соло

		[heading]
		value=All {>file#other}
		value-ru=Все {>file#many}
		value-fr=Tous les {>file#many}

		[group]
		value=the {>.n#other}

		[.n]
		value=item
		value#other=items

		[sentence]
		value={0} file in {>.place}
		value#other={0} files in {>.place}

		[.place]
		value=the box

		[item]
		value=item
		value#other={>item}s

		[self]
		value=one of {>self#other}
		value#other=many

		[selves]
		value={>self}

		""";

	private static IWords In(string language, bool debug = false) {
		var builder = WordsBuilder.Create().LoadString(Ini);
		return (debug ? builder.Debug() : builder).ToWords(language);
	}

	[Fact]
	public void ANamedForm_ReadsTheForm_WhereTheLanguageWritesIt() {
		Assert.Equal("files", In("en").RenderText("{>file#other}"));
		Assert.Equal("файла", In("ru").RenderText("{>file#few}"));
		Assert.Equal("файлов", In("ru").RenderText("{>file#many}"));
	}

	[Fact]
	public void ANamedForm_FallsAsACountInItsCategoryDoes() {
		Assert.Equal("fichiers", In("fr").RenderText("{>file#many}"));   //an optional category reads its stand-in
		Assert.Equal("коробки", In("ru").RenderText("{>box#few}"));      //a category the key lacks: its other
		Assert.Equal("files", In("en").RenderText("{>file#few}"));       //a category the language lacks: other
		Assert.Equal("соло", In("ru").RenderText("{>solo#other}"));      //no forms: the plain value
		Assert.Equal("file", In("fil").RenderText("{>file#other}"));     //its own plain word, not the default's forms
		Assert.Equal("ファイル", In("ja").RenderText("{>file#other}"));   //one category: the plain value
	}

	[Fact]
	public void One_IsThePlainValue_AndAFormsNameIsReadInAnyCase() {
		var ru = In("ru");

		Assert.Equal("файл", ru.RenderText("{>file#one}"));
		Assert.Equal("файл", ru.RenderText("{>file#ONE}"));
		Assert.Equal("файлов", ru.RenderText("{>file#Many}"));
	}

	[Fact]
	public void ANullKey_IsRefusedByName_ThroughEveryDoor() {
		var en = In("en");

		Assert.Throws<ArgumentNullException>(() => en.RenderKey(null!));
		Assert.Throws<ArgumentNullException>(() => en.RenderKey(null!, [1]));
		Assert.Throws<ArgumentNullException>(() => Words.RenderKey(en.Provider, null!));
	}

	[Fact]
	public void ANamedForm_ReadsTheSame_HoweverItsTextIsReached() {
		var fr = In("fr");

		Assert.Equal("Tous les fichiers", fr["heading"]);
		Assert.Equal("Tous les fichiers", fr.RenderKey("heading"));
		Assert.Equal("Tous les fichiers", fr.Format("heading", 3));
		Assert.Equal("Все файлов", In("ru")["heading"]);
		Assert.Equal("All files", In("en").RenderText("All {>file#other}", null, [3]));
	}

	[Fact]
	public void AProviderOnItsOwn_HasNoLanguage_AndReadsTheForm_ThenOther_ThenThePlainValue() {
		var fr = In("fr").Provider;

		Assert.Equal("fichiers", Words.RenderText(fr, "{>file#other}"));
		Assert.Equal("fichiers", Words.RenderText(fr, "{>file#many}"));
		Assert.Equal("fichier", Words.RenderText(fr, "{>file#one}"));
		Assert.Equal("Tous les fichiers", Words.RenderKey(fr, "heading"));
		Assert.Equal("ファイル", Words.RenderText(In("ja").Provider, "{>file#other}"));
	}

	[Fact]
	public void ARelativeKey_TakesAForm() {
		var en = In("en");

		Assert.Equal("the items", en["group"]);
		Assert.Equal("items", en.RenderText("{>.n#other}", "group"));
	}

	[Fact]
	public void AConstant_HasNoForms_ToWriteOrToName() {
		using var globals = new WordsGlobals();
		var logger = new CaptureLogger();
		Words.Logger = logger;
		var loading = new CaptureLogger();
		var en = WordsBuilder.Create(loading).LoadString("value=!en\n\n[$ver]\nvalue=1\nvalue#other=1s\n").ToWords("en");

		Assert.Equal(["WP:FORM:`$ver.value-#other`"], loading.Messages); //left out as it is read
		Assert.False(en.Provider.ContainsKey("$ver#other"));
		Assert.Equal("1", en.RenderText("{$ver}"));
		Assert.Equal("#$ver#other#", en.RenderText("{$ver#other}"));
		Assert.Equal("#$ver#one#", en.RenderText("{$ver#one}"));
		Assert.Equal("#$ver#other#", en.RenderText("{>$ver#other}"));
		Assert.Equal(3, logger.Messages.Count(message => message.StartsWith("WORDS:CONST:`$ver#")));
	}

	[Fact]
	public void AFormsRelativeReferences_AreItsKeys() {
		Assert.Equal("{0} files in the box", In("en").RenderText("{>sentence#other}"));
		Assert.Equal("2 files in the box", In("en").RenderText("{>sentence#other}", null, [2]));
	}

	[Fact]
	public void ANameThatIsNoCategory_AndAMissingKey_RenderMarked_AndWarn() {
		using var globals = new WordsGlobals();
		var logger = new CaptureLogger();
		Words.Logger = logger;
		var en = In("en");

		Assert.Equal("#file#lots#", en.RenderText("{>file#lots}"));
		Assert.Equal("#nothing#", en.RenderText("{>nothing#other}")); //no form of nothing
		Assert.Equal(["WORDS:KEY:`file#lots`", "WORDS:KEY:`nothing`"], logger.Messages);
	}

	[Fact]
	public void Debug_MarksANamedFormThatReadsAnotherCategorysText() {
		var ru = In("ru", debug: true);

		Assert.Equal(StandInMark + "коробки", ru.RenderText("{>box#few}")); //no few: its other, marked
		Assert.Equal("файла", ru.RenderText("{>file#few}"));                //its own form
		Assert.Equal("коробка", ru.RenderText("{>box#one}"));               //the plain value is the one form
	}

	[Fact]
	public void NoWordOfAKey_RefersToAnotherOfItsOwn() {
		using var globals = new WordsGlobals();
		var logger = new CaptureLogger();
		Words.Logger = logger;
		var en = In("en");

		//a form that names its plain value rendered before a form could be named
		Assert.Equal("# ∞ #s", en["item", 2]);
		Assert.Equal("# ∞ #s", en.RenderText("{>item#other}"));
		Assert.Equal("item", en["item", 1]);
		Assert.Contains(logger.Messages, message => message.StartsWith("WORDS:CIRC:`item` <- `item#other`"));

		//and a plain value that names its own form, which may fall back to it
		Assert.Equal("one of # ∞ #", en["self"]);
		Assert.Equal("one of # ∞ #", en["selves"]);
		Assert.Contains(logger.Messages, message => message.StartsWith("WORDS:CIRC:`self` <- `self`"));
		Assert.Equal("many", en["self", 2]);
	}
}
