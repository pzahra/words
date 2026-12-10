# Words

This is Words. It gives you Words.

Write your strings in a `words.ini`, load them at startup, and ask for them by
key. Words handles the languages, the fallbacks, the parameters, and the
references, so your code never has to know what "hello" is in `en-GB`.

Upgrading? Each release's notes end with what to change, under *Upgrading*.

## Make Words

Place a `words.ini` in the project assets or resources. It can be loaded from a
local file, or as an embedded resource.

``` INI
; the language the default values are written in; the ! keeps it off the menu
value=!en
; each value-xx= label is a language's own name for itself, and the labels
; are your list of display languages; a ! declares one without listing it
value-en=!English (Common)
; a comment-xx= label is its name in the default's language
comment-en=English
value-en-GB=English (Traditional)
comment-en-GB=British English

[group.key]
value=Default fallback value
value-en=Language Family version
value-en-GB=Region version
context=notes the programmer left about this value
context-en: equals or colon works, either way is fine
comment=notes the translators left about this value
comment-en=notes the translators left about this version
stale=programmer's attention is required
stale-en=this value is out of date and needs re-translating

[$rsi-unit]
comment=Regular keys can be referenced with {>view.section.key} but_
 cannot contain numbered parameters. This is a constant, which can_
 be referenced like {$this} and cannot contain sub-keys.
value=m2·K/W

[main.circle-1]
value=circular referencing {>main.circle-2}
comment=The engine actually prevents circular references from starting a runaway loop.

[main.circle-2]
value=works because {>main.circle-1}

[main.multiline]
comment=The words.ini format supports multiple lines.\
Use a backslash to break the line, and an underscore to_
 continue the string on the same line without a line break.\
Repeating a field is not a continuation: the last one wins (Wordsmith gripes_
 about a repeated value=), the same way a file loaded on top overrides an earlier one.

value=first draft
value=the last value wins

value-en-CA=line 1\
line 2\
line 3\
line 4


[main.single-line]
value=line 1 _
still line 1

[format]
value={0:N4}
[.object]
value=ToString() -> {0}
comment: Key name inheritance. This actually reads as `format.object`
[.named]
value=N{Top:g2}, E{Right:g2}, S{Bottom:g2}, W{Left:g2}
comment: unlike with String.Format, Words.FormatByName can take an object_
 and read properties by name.

[enum.none]
value=No Selection

[enum.two]
value=Two Selection
[.tooltip]
value=With Tooltip
[.desc]
value=With Desc

[prefix-whitespace]
value=_
 prefix whitespace

[whitespace-only]
value=_
 

```

## Import Words

``` csharp
WordsBuilder.Create()
	// You can stack as many of these as you want,
	// each one adds or overwrites as they are read.
	.Load("path/to/assets/words.ini")
	// This is the selected language,
	// use a config file to choose,
	// as it doesn't change after startup.
	// Digest installs the result as Words.Known.
	.Digest("en");
```

The top-of-file `value-xx=` labels double as your language menu:
`WordsBuilder.GetLanguages()` returns the code/label pairs in file order,
skipping labels that are empty or start with `!`. There is also a
`Digest(lang, out languages)` overload that installs the words and hands you
the menu in one call — the samples' language dropdown is the pattern, switching
live as below. (`ToWords` is the same build without the install, for a
dictionary that is not the process-wide one; `.Debug()` before either brands
values that fell back to another language, to spot missing translations.)
Words kept somewhere else, a database say, are an `IWordsProvider` of your own:
`Words.Over(provider, "en")` is the dictionary over them, to read from or to
assign to `Words.Known`.

The keyless `value=!en` up top says which language your defaults are written
in. English falling back to English defaults isn't a missing translation, so
`.Debug()` leaves those alone, and so does Wordsmith's missing view. Regional
variants come along too: an `en` default covers `en-AU`. An `en-AU` default
covers only itself, so `en-US` still gets told what it's missing. A
`comment-xx=` label, if you give one, is that language's name in the default's
language.

Relaunch is the default. `Words.Known` is process-wide and, out of the box,
nothing that already read it — `LazyWords`, strings a view model composed and
kept, XAML that has loaded — is told when it changes. Pick the language at
startup and restart the process to change it, or opt in to switching it live:

``` csharp
WordsBuilder.Create()
	.Load("path/to/words.ini")
	.Live()                        // keep the sources, arm the watchers
	.Digest("en");
// later, from any thread
Words.SwitchLanguage("de");        // re-flattens, installs, and the screen follows
```

Live, a `LazyWords` re-resolves and raises `PropertyChanged`, `{l:Words}` in the
XAML packages binds instead of copying — and, wrapped around a binding, looks
its key up or runs its converter again — and `WordsInline` renders again — all
held weakly, so nothing leaks, and marshalled back to the thread each one lives
on. What a view model composed and kept stays as it was; a view model that
wants to re-raise its own notifications implements `IKnowWords` and calls
`Words.Watch(this)`. Off, the library behaves exactly as before.
[SPEC.md](SPEC.md), *Live language switching*, has the whole design.

That is the contract the whole library assumes: the process-wide statics —
`Words.Known`, `Words.Logger`, `MarkdownParser.Default` and its scheme registry,
the one global hyperlink handler — are set up **once at startup** and read from a
**single UI thread** thereafter. `Words.Logger` is never null (assign
`ITakeException.Dummy` to silence it, not `null`). Configure everything before the
first lookup renders and you never touch the concurrency questions the statics
would otherwise raise.

Numbers and dates in substituted arguments format with the thread's
`CurrentCulture` — the same one whether they flow through `WordsInline` or
`Words.Format`. Selecting a language with `Digest` sets both the *UI* culture
(which picks the text) and the *formatting* culture to that language, so by
default your numbers match your words. Want English text but, say, system
decimal commas or system date formats? Chain `.UseSystemNumbers()` before
`Digest`: the words stay in the language (still the UI culture), while the
formatting culture stays the one the process started in — `Words.SystemCulture`,
captured before Words touches anything. `WordsConverter`, being a converter,
formats with the culture the binding hands it, like any other: Avalonia passes
`CurrentCulture` unless a `ConverterCulture` says otherwise, so it agrees with
the above; WPF passes the element's `Language`, `en-US` unless the WPF `Digest`
flag repoints it — see the WPF readme.

The `!` prefix is for multi-assembly setups: each assembly ships its own
`words.ini`, and a subordinate library may carry more languages than the
host app offers. Declaring those languages with a `!Name` label tells the
editor they are present on purpose — not an error — while keeping them out
of the app's menu. Only the languages the app actually offers get plain
labels, typically in the app's own file.

## Use Words

`Words.Known["key"]` returns the translated value of the specified key.

Use the attribute `[Localized]` to mark the fields, properties and parameters
that expect localised strings, and `[return: Localized]` on a method that
provides one. Pass or assign a raw string to a marked target, and the compiler
warns (PTL001). What a marked method returns is held to the same promise, so
it can't hand back a raw string either. A method that makes its own text, by
joining labels or by a lookup the compiler can't follow, says so and is taken
at its word:

``` csharp
[return: Localized(Origin = true)]
static string Listed(IEnumerable<Item> items)
	=> string.Join(", ", items.Select(item => Words.Known[item.Key]));
```

Hand your words file to the build and the keys are checked too:

``` xml
<ItemGroup>
	<AdditionalFiles Include="Assets\words.ini" />
</ItemGroup>
```

A key the code names that no file declares warns (PTL002), and so does a
`{>key}` inside the file that names one (PTL003). The file has to be called
`words.ini`, or have a name that ends in `-words.ini`. And if you'd like your
keys kept tidy, PTL004 holds their names to a few conventions; it is off until
you turn it on, and the
[analyzer's readme](https://www.nuget.org/packages/PatTech.Localization.Analyzer)
says how.

Use the attribute `[Words("key")]` to mark enum values. The `Enum.Describe`
function will assume the existence of "key.tooltip", "key.sub" and "key.desc"
as well as the exact name, to provide additional variations of the text
associated with an enum item, each picked by a letter of the format: `T`, `S`,
`d`, and `G` for the name itself; `D` gives the number, as Enum's own `D`
does. Keep something else beside each member? Tell the builder,
`.ConfigureDescribe(describe => describe.Slot('U', ".unit"))` before `Digest`,
and `U` reads "key.unit". A letter no slot answers reads as `G` with `#!U#`
stuck on, and gripes, so a typo in a format is hard to miss. Whatever you
register rides along in the dictionary `Digest` makes, and `Describe` reads
the dictionary you hand it, `Words.Known` when you don't, so two dictionaries
side by side each describe their own way.

Migrating an existing enum? `Describe` already understands
`[Description("...")]`, your own subclass of it included, and uses it as
fallback display text. If your tooltips
or subtitles live in some custom attribute instead, register it in the same
callback, `describe.Fill<HintAttribute>('T', hint => hint.Text)`, and `Describe`
reads it for that format until the words move into a `words.ini` under a
`[Words]` key. Coming from another system whose attribute already carries a
key? Leave the source alone and say so:
`describe.FillKey<ResourceAttribute>(resource => "legacy." + resource.Name)`
reads the member's words at that key. Once registered, your attribute is read
the way you registered it and no other way, even if it happens to be a
`[Description]` underneath, so an old key never turns up as somebody's
description. Been keeping keys in plain `[Description]`s all along? Words
only assumed they held text:
`describe.FillKey<DescriptionAttribute>(description => description.Description)`
replaces that reading with yours. An enum with no attributes at all can take its keys from a
prefix: `describe.Keys<Brew>("enums.brew")` reads `Brew.Latte` at
"enums.brew.Latte". Not your enum to decorate, or its keys don't follow its
names? Hand `Keys` a function instead:
`describe.Keys<HttpStatusCode>(code => $"http.{(int)code}")` reads
`HttpStatusCode.NotFound` at "http.404", and a `null` leaves a member to its
name.

Hand an enum to a template and it describes itself there too: `{0}` reads
its words, and the format after the colon is Describe's letters, so
`Words.Known.Format("order.summary", brew)` with `{0}: {0:T}` gives the
member's words and its tooltip, in the dictionary's language. The letters
are Describe's, not Enum's: `{0:D}` is still the number, but `{0:d}` is the
description and `{0:X}` is no slot. Anything implementing `IDescribable`
formats the same way. Words describes through a custom formatter, so one of
your own, handed to `Format` through its provider, sees the enum first and
returns `null` to leave it described; and the describer is yours too, outside
a template: `string.Format(Words.ToDescribe, "{0}: {0:T}", brew)` describes in
`Words.Known`.

Use the container `LazyWords` to preload a key for services that statically
initialise before the dictionary has been loaded. The words will resolve
once the Value is accessed the first time.

Use the formatter `Words.Known.Format` as you would `String.Format`, but
you can also use `Words.Known.FormatByName` to access properties as
named parameters.

Counting things? `count == 1 ? "file" : "files"` is English's rule, hard-coded,
and Maltese has five opinions about it. Give the key a form for each count its
language tells apart, the category after the language, and let the count pick:

``` INI
[file]
value=file
value#other=files
value-mt=fajl
value-mt#few=fajls

[files.count]
value={0} {0#file}
```

`Words.Known.Format("files.count", 2)` reads "2 files", and "2 fajls" in
Maltese, which is back to "20 fajl" by twenty. `{0#file}` splices in whichever
form of `file` the count picks, without printing the count, and
`Words.Known["file", n]` hands you the form on its own. The rules are Unicode
CLDR's current ones (`PluralRules`), so French counts zero as singular and a
million as `many`. Five opinions, one form written: a form a translation lacks
falls to its `other`, then to its own plain value, never to another language's.
And a few categories usually read like another, so they may be left out:
Maltese's `two` reads its `few`, since only a handful of its words keep a dual
(`PluralRules.Optional` lists them). Code that names a category, as
`Words.FormKey` takes one, writes `PluralRules.Few` rather than `"few"`, so a
typo doesn't compile.

Sometimes you want the plural and have no number to hand, for a heading, say.
A reference can ask for a form by name: `{>file#other}` reads "files", and
falls back exactly as a count in that category would, so a language that writes
`file` one word and no forms, as Filipino would (`value-fil=file`), reads that
word. `{>file#one}` is the plain word. One rule keeps
this honest: a key's words never refer to each other, so `value#other={>file}s`
under `[file]` renders `# ∞ #s` rather than gluing an "s" onto whichever
language the plain word came from. Write the plural out.

An argument is substituted into the value and then rendered as markdown along
with it, so an argument can carry markdown of its own — a dynamic
`[link](appcmd:open?id=42)`, say. That is by design and deliberately not
escaped: treat format arguments as author-trusted, and don't build them from
untrusted input you wouldn't want rendered (and, for the terminal renderer,
raw control characters are stripped from every value whatever their source —
see [ConsoleWords](https://github.com/pzahra/words/blob/main/Localization-Core/ConsoleWords.cs)).

## Teach your agents

The package carries an agent skill — a `SKILL.md` that teaches coding agents
(Claude Code and friends) the `words.ini` format, the lookup API, the markdown
dialect, and the XAML integrations. Opt in from any project that references
Words (directly or transitively):

``` xml
<PropertyGroup>
	<WordsAgentSkill>true</WordsAgentSkill>
</PropertyGroup>
```

The next build copies it to `.claude/skills/pattech-words/SKILL.md` at the top
of your repository, where agents discover it on their own. Until you set it one
way or the other, a build mentions it once a repository, in the output an
agent's tools read, and again after a clean once ten minutes have passed since
it last showed; `false` keeps the peace. Point
`WordsAgentSkillDir` somewhere else if your agent reads skills from a different
folder. Commit the file; it is the package's, kept up to the package at each
build, so an edit of your own would not last.

The skill tells an agent two more things worth telling it yourself: to edit
words files with `words`, the command line that ships with each
[Wordsmith release](https://github.com/pzahra/words/releases), rather than by
hand, and to turn on PTL004, the analyzer's rule for how keys are named.

## Words on the console

Use the Words extension to put Words in the terminal:

``` csharp
Console.WriteWordsLine("main.title");
Console.WriteWordsLine("main.greeting", userName);
```

Markdown comes along for the ride: bold, italic and `` `code` `` become ANSI
styling, links become genuinely clickable OSC 8 hyperlinks (underlined and blue
in the traditional manner), `m^2^` becomes `m²`, and images bow out gracefully
as their alt text, marked `[🖼️!alt]`. When output is redirected to a pipe or
file, the escape codes stay home and you get plain text with links spelled
out as `text (url)`.

The `Console.WriteWords` extension needs .NET 10 (it hangs static members off
`Console` itself); on .NET 8, use `ConsoleMarkdownParser` directly:

``` csharp
var parser = new ConsoleMarkdownParser(useAnsi: !Console.IsOutputRedirected);
Console.WriteLine(parser.ToInline(Words.Known["main.title"]));
```

## The rest of the suite

- **[PatTech.Localization.WPF](https://www.nuget.org/packages/PatTech.Localization.WPF)** — Words in the XAML: the `{l:Words key}` markup extension, markdown inlines, converters and image schemes.
- **[PatTech.Localization.Avalonia](https://www.nuget.org/packages/PatTech.Localization.Avalonia)** — the same, for Avalonia's AXAML.
- **[PatTech.Localization.Analyzer](https://www.nuget.org/packages/PatTech.Localization.Analyzer)** — the `[Localized]` and `[WordsKey]` attributes and their rules: PTL001 flags a localized seam handed a raw string, PTL002 checks every key the code names (`Words.Known["key"]`, `Format`, `[Words("key")]`) against the words files given to the build as `AdditionalFiles` (`words.ini`, or any name ending in `-words.ini`), PTL003 checks the keys those files name themselves, `{>key}`, `{$constant}` and `{0#word}`, and PTL004, off until you ask, holds the keys' own names to a few conventions. Core already depends on it, so you have it.
- **Wordsmith** — the desktop editor for `words.ini` files, published on [GitHub Releases](https://github.com/pzahra/words/releases).
- **words** — the command line that ships beside it, for scripts, build steps and coding agents on Windows, Linux and macOS: it changes one field of a `words.ini` and leaves every other byte where it was. The agent skill above tells agents to reach for it.
