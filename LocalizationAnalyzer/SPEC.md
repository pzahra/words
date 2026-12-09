# Words analyzer and Rider plugin — what they check and offer

The analyzer is the `PatTech.Localization.Analyzer` package: four Roslyn rules, PTL001 on
`[Localized]`, PTL002 on `[WordsKey]`, PTL003 on the keys a words file names and PTL004,
which a project turns on, on how its keys are named, and the small assembly that defines
both attributes. The Rider plugin, WordsXaml (under `../WordsXaml/`), offers the same keys as
completion and tooltips in the editor, in XAML and in C#, and squiggles an unknown key
where the compiler cannot look; it ships on the analyzer's release track. Neither
references the runtime: each copies the runtime's reading of a `words.ini`, and the
runtime's spec ([../Localization-Core/SPEC.md](../Localization-Core/SPEC.md)), its *Key
names* and *Plural forms* above all, is the grammar both follow. Wordsmith, which writes
the files, has its own ([../WordsEdit/SPEC.md](../WordsEdit/SPEC.md)), as does `words`, the
command line ([../WordsCli/SPEC.md](../WordsCli/SPEC.md)). A section is what the two do
today, unless *Planned, not built.* stands under its heading: then it is the shape the
change takes when it is built.

## Where the words come from

**The analyzer's files.** PTL002 and PTL003 check keys against the words files a project
hands its compilation as AdditionalFiles: any named `words.ini`, or whose name ends in
`-words.ini`, case aside (`(^|.+-)words\.ini`, on the name alone). So `words.ini`,
`framework-words.ini` and `sample-words.ini` all count, and `passwords.ini` does not.
`*words.ini` stands for these names from here on.

```xml
<AdditionalFiles Include="Assets\framework-words.ini;..\Sample-Shared\sample-words.ini" />
```

The convention is to name every words file so; a file named otherwise is never read. Wordsmith, LocalizedSample and the samples hand theirs over this way. The keys of
every file go into one set, read once per compilation. With no such file, or none that
declares a key, the rules register nothing and stay silent, so a project that keeps its
words elsewhere never sees a false positive.

**Read as the runtime reads.** The analyzer cannot reference Core, so `WordsIniReader`
copies `WordsParser`'s patterns as written there, and `WordsIniKeys` ports its key-name
check: UAX #31's identifier characters in the runtime's profile, in NFC, a code point at a
time. The characters' categories are those of the .NET the analyzer runs in, and Visual
Studio's .NET Framework may not know letters newer than its Unicode, where `dotnet build`
does. The names and the plural forms the files write are kept for the compilation; the
values a runtime renders, each with its place in its file, PTL003 reads where it reports
(*PTL003*, *Faster lookups, tracing and reading*).

- A header is `[name]` at the start of its line, the name as written, untrimmed:
  `  [indented]` is no header, and `[ spaced ]` names ` spaced `. Text after the `]` is
  ignored.
- `[.child]` appends to the last full header; a dot-header never becomes the base. The
  resolved name must pass the key-name grammar (`WordsParser.IsKeyName`, the runtime's
  *Key names*). A block that fails is no key, and nor are the `[.child]` headers under it.
  A constant, `[$unit]`, has no children, since `$unit.child` is no name, and a `[.x]`
  before any full header resolves to `.x`, which is none either.
- `[]` is a header that names no key, and it leaves no base: a `[.child]` under it
  resolves to `.child`, not to the key above's child.
- A field, `field-lang#form=text` or with `:`, whose text ends in a continuation (a
  trailing `\` or `_`) runs on through the next line, whatever that line says, so a
  continued line is never a header. The test pairs each `\` or `_` with the character
  after it, so a doubled `\\` or `__` is an escape and continues nothing. Every field
  runs on so, kept or read past: `comment=`, a language that is no code.
- `;` lines, indented or not, are comments, and any other line is skipped.

A header is enough: a block counts as a key whether or not it holds a value.

**The plugin's index.** `WordsIndexService` walks the folder of every project in the
solution, everything under it included (build output too), for files named `*words.ini`
by the analyzer's rule (`WordsIniParser.IsWordsFile`),
parses each with `WordsIniParser` (*The plugin's reader*) and builds one `WordsIndex`: an
entry per key, compared exactly, case and all. Unlike the analyzer the plugin keeps
values, for the tooltip: a key's `value=` per language (`Values`, the default under `""`)
and its plural forms per language (`Forms`). A key declared in several files is one
entry, its values merged per language and per form with the later file winning, as a
later `Load` wins in the runtime; it keeps the first declaration's file and line. "Later"
is the order the files are enumerated in. The index is rebuilt from scratch when the
solution loads and on every change the solution reports.

**Why.** The analyzer runs inside the compiler, on netstandard2.0 with no package of its
own to lean on, and the plugin inside Rider's backend; neither can load Core. Copying the
runtime's patterns keeps "a key the code may name" and "a key the app will find" the
same: a block the runtime skips with `WP:NAME` must not satisfy the analyzer, and a line
the runtime reads as a continuation must not declare a key. Both copies say so beside
their patterns: keep them in step. The analyzer's tests, which may reference Core where
the analyzer may not, hold its copies against the runtime's own.

**Tests.** `WordsKeyAnalyzerTests` reads a header whose name is none as no key, its child
too, with `[x#y]`, an untrimmed `[ spaced ]` and an indented header among them; `[]`
leaves no base for a child; a `[.early]` before any full header is no key; a constant has
no children; the line after a continued field is no header, whether the field is a
value, a comment or a language's, ends in `\` or `_`, or runs over two lines, while `\\`
and `__` continue nothing; and with no
`*words.ini` the rule is silent. `RuntimeParityTests` holds the analyzer's ports against
Core: a key's name is one to both or to neither; a file's kept values and forms are the
runtime's, joined and unescaped alike, under each line break, a field written twice and
one the file ends in the middle of among them; and a value's braces name
the same keys at the same places, over a corpus and over 50,000 values strung from the
grammar's tokens by a fixed seed. `WordsIndexTests` merges a key from two files per
language and form, the later file winning and the first file kept.

## PTL001: `[Localized]`

`[Localized]` marks a parameter, property, field or return value as wanting localized
text. PTL001 ("Expecting localized value", category `PatTech.Localization`, a warning, on
by default) is reported at each expression handed to a marked parameter, property or
field that is not localized itself, and at each value a plainly marked member hands back
that is not (*Origins*).

**Where it looks.** Wherever a marked target is handed a value, read off the compiler's
operations, where each argument is bound to its parameter already. The arguments that bind
to a marked parameter of a method, a constructor or an indexer: positional, named, each
argument a `params` parameter gathers, and an extension method's receiver, which is its
first argument. A constructor is one called by `new T(…)`, by a target-typed `new(…)` or by
an attribute's `[Caption("…")]`; an indexer is read through `?[…]` too. An `out` parameter
is passed by, since it receives rather than gives. Simple, `+=` and `??=` assignments to a
marked property or field, in a statement, an object initializer, a `with` or an
attribute's `Name = value`, and, inside a method, to its own marked parameter, by value,
`ref` or `out`: it holds localized text for the whole of its method. A record's
property and every constructor parameter of its name and type are one member, so a mark
on any of them, `record R([Localized] string Title)` or `[property: Localized]`, is a mark
on all (*The targets*). What a
marked field, property or parameter is declared with: an initializer, and a parameter's
default, checked where it is written and not at the calls that leave the argument out. A
local function's and a lambda's own attributes, and their parameters' defaults, are no
operation the compiler hands a rule; they are read off the syntax and checked the same.
What handing a marked `ref` or `out` parameter on as an argument means is in *Origins*.
Generated code is skipped.

**Arrays and collections.** An array or a collection handed to a marked target, written as
`new[] { … }`, `{ … }` or `[ … ]`, is its elements, each checked on its own wherever the
array stands: at the top of the value, in an arm of a `?:` or a switch, or held by a
traced local. A spread is passed by. One with no elements holds no text and passes:
`new string[0]`, `[]`, `Array.Empty<string>()`. So does a collection made with no
arguments, `new List<string>()`, and one made so with braces is the elements in them; a
collection made from arguments is judged whole. An element of a marked array is one of
its texts: reading it reads the array, and an assignment to it is checked as one to the
array's field or property.

**The messages** name the target: ``Parameter `message` in method `WriteLocal` expects a
localized value``, ``Parameter `title` of `Banner`'s constructor expects a localized
value``, ``Parameter `label` of `Tips`'s indexer expects a localized value``,
``Property `ViewModel.Message` expects a localized value``, or the same for a field. An
assignment to a method's own parameter names the parameter and its method as an argument
does, a local function's by its own name.

**What a marked member hands back.** A method marked `[return: Localized]`, a marked
property's getter and a marked `out` parameter are held to the rule as well, unless the
member says it makes its own text, `Origin = true`. *Origins* has the whole of it, and
whose mark a member with none of its own answers to.

**What counts as localized.** An expression that reads a marked member — a name, a member
access, or an indexer marked as Core's are — or calls a method marked
`[return: Localized]`, an extension method by its definition; looked at through
parentheses, `await`, a cast, `as` and `!`, the arm under a cast, an `as` or a `!` reported
on its own as under parentheses. A `?.` is what is read after it, in each of its forms:
`x?.Title`, `x?[key]`, `x?.A?.Title`, `x?.Get()`. `await task.ConfigureAwait(false)` is the
task awaited. `null`, `default`, `""` and `string.Empty` are no text, not text
left unlocalized, so a marked member may be handed any of them and nothing is reported;
the framework's other empties, a static `Empty` under `System`, are the same. A `?:` is
localized when both its arms are, a switch expression when every arm is, and `a ?? b`
when both its sides are; each offending arm or side is reported on its own, so the one
bad branch lights up and not the statement. A `throw` in an arm's or a side's place hands
on nothing and is passed by. An assignment used as a value, `Show(s = text)` or the inner
one of `a.Title = b.Title = text`, is the value assigned, and `a ??= b` used as one is
`a ?? b`. A local
carries no attribute, so it is traced: its initializer and what every `=`, `+=` and `??=`
assigns it must all be localized, and so must the parameter of each `out` argument that fills it. A
marked `out` hands out localized text as a marked return does, so
`if (TryGet(out var text)) Show(text);` passes, and a `foreach` variable is one of its
collection's texts, localized when the collection is. A pattern's variable is the value
it matched, where the pattern is the whole match: `if (title is { } text)`, an arm
`{ Length: > 0 } text => text`. An array or a collection a local holds is also what fills
it after: an element assigned, `lines[0] = text`, and a one-argument `Add`, through a
`!` as well, `lines!.Add(text)`. Within one
value a local is judged once, however many paths reach it. They are looked for in the block that
declares the local, or, where no block does, in the expression body, the lambda or the
top-level statements it lives in. A local with none of them in sight is not localized,
and a local that is not is reported at each use.
Anything else is not localized: a literal, an interpolation, a concatenation, an unmarked
member, a name that does not resolve.

**What is not looked at.** A deconstruction or a tuple assignment,
`(a.Title, b.Title) = ("x", "y")`, neither its marked targets nor a traced local it
fills. The receiver of a C# 14 extension block's member, which is no argument, where the
classic `this` parameter's is. The parameter of an operator or a conversion, and a marked
one's or a marked delegate's result where it is not called by name: `a + b`, `maker()`,
where `maker.Invoke()` is read. An attribute
on a declaration of two fields or events is one attribute on each, and is reported for
each, at the same place; a build shows it once.

**Why.** Localized text and a raw string are both `string`, so the type system cannot keep
them apart; the attribute says which seam wants which. The tracing exists so that
`var s = Words.Known["key"]; Show(s);` is not a false positive. It is conservative: one
raw assignment anywhere in the block makes the local suspect, wherever it sits.

**Tests.** `LocalizationAnalyzerUnitTest` warns at a literal handed
to a marked parameter, naming the parameter and the method, and at a literal assigned to
a marked property and to a marked field, and at one assigned through a marked `ref` or
`out` parameter, naming its method, a local function's too; passes a
`[return: Localized]` call, a marked property, and a marked field assigned to another;
and flags only the literal arm of a `?:`; passes `null` and `default`, `default(string)`,
a cast null, `null!`, `""` and `string.Empty`, assigned to a marked property and field, passed to a marked
parameter, as an arm of a `?:` and of a switch, and held by a traced local; and flags a
literal under a cast or a `!`, and only the arm of a `?:` under one. `LocalVariableTrackingTests` passes a local holding a localized value, and one
reassigned to another, and flags a local holding an unmarked value or reassigned to one.
`LocalizedReachTests` warns at a literal and at an unmarked call
handed to a marked constructor parameter, through a target-typed `new` too, naming the
parameter and the type; at a literal handed to a marked indexer, through `?[…]` too; at an
attribute's positional argument and its `Name = value`, passing `""` and `null`; at a
marked field's and property's initializer and a marked parameter's default, a call that
leaves the argument out reporting nothing; at an object initializer's and a `with`'s
assignment; at each raw element of a `params` list, a `new[]`, a collection expression and
a marked array field's initializer, passing a spread and an array of marked calls; at
the raw element of an array in an arm of a `?:` and of one a local holds, passing an
array a local holds, `new string[0]`, `new string[3]`, `Array.Empty<string>()`, `[]`, a
`new List<string>()` and a target-typed one, and flagging a list's raw element in its
braces and a list made from arguments whole; at an assignment to a marked array's
element, a read of one passing; at a local function's and a lambda's attributes, their
parameters' attributes and their marked defaults, a lambda named `lambda`; at what a
method assigns to its marked `out` parameter, a literal and an unmarked call, passing a
marked call, `null` and the parameter handed on; at a local a marked `out` fills, passing
it, declared in the argument or before, and in an expression body, and flagging one an
unmarked `out` fills, one reassigned a literal after, and one filled by both; at a local
of the top-level statements reassigned a literal; and at
a literal an extension method's marked receiver is called on. `LocalizedReadingTests` passes a marked member read
through `?.` in each form, a marked indexer and a marked array's element among them, and
flags an unmarked one whole; passes `a ?? b` of two localized sides, a chain of three and
one a local holds, and flags the raw side alone, either side, both; passes a `throw` in
an arm of a `?:`, of a switch and after `??`, a marked `object` under `as`, an assignment
used as an argument and a chained assignment, and flags the literal beside a `throw`, the
unmarked operand of an `as`, and the literal of an assignment used as a value, once for
each target a chained one fills; checks `??=` to a marked property, passing it as a
value of two localized sides, and flags a local that `??=` or `+=` fills with a literal;
reports a raw local at each of its uses, two in one call among them; reads a record's
marked parameter as its property's mark and `[property: Localized]` as its parameter's;
and flags a literal assigned to a method's own marked value parameter; passes a
configured `await` of a marked task and a pattern's variable over a marked value, in an
`is` and in a switch arm, flagging both over an unmarked one; flags a local's array and
list filled with a literal after they were made, passing ones filled with marked calls;
and judges a local reached by two paths once, thirty levels deep. Each test compiles its
own copy of the attribute.

## PTL002: `[WordsKey]`

`[WordsKey]` marks a parameter, property or field as taking a words key: the input side,
where `[Localized]` is the output. PTL002 ("Unknown words key", the same category, a
warning, on by default) checks the key a marked target is handed against the keys the
files declare (*Where the words come from*).

**The targets.** A parameter, property or field marked itself, or a parameter or property
marked through a member it overrides or implements, at any remove: a class's indexer that
implements `IWords`' is marked as that one is, without repeating the attribute. A record's
property and every constructor parameter of its name and type are one member, so a mark
on any of them, `record Item([WordsKey] string Key)` or `[property: WordsKey]`, is a mark
on all: whichever constructor carries it, and wherever up the record's bases the property
is declared. A static property is no part of it. A generic
method called as `Show<int>` implements as its definition, `Show<T>`. A public member
implements an interface's for the type that declares it, and for the type the call is
made on, which may implement the interface through a member it inherits: with
`Derived : Base, IKeyed`, `Base.Show` is marked when called on a `Derived` and not when
called on a `Base`. A field is marked by its own attribute only.

**The call shapes.** PTL002 reads the compiler's operations, where each argument is bound
to its parameter already, by name, by position or gathered into a `params` one. It checks
the arguments of an invocation, of a creation, `new T(…)` or a target-typed `new(…)`, of
an indexer (`words["key"]` and `words?["key"]`) and of an attribute's constructor; an
attribute's `Name = "key"` and a simple or `??=` assignment to a marked property or field,
in a statement, an object initializer or a `with`; and what a marked field, property or
parameter is declared with, `[WordsKey] string Key = "key";` and a parameter's default.
A local function's and a lambda's own attributes, and their parameters' defaults, are no
operation the compiler hands a rule; they are read off the syntax and checked the same.
The count indexer, `this[key, count]`, checks its key and not its count.

**Arms, arrays and defaults.** An arm of a `?:` or of a switch expression and a side of a
`??` are each a key, checked as written, the arm the compiler would fold away among them,
and so they are under a cast and where they are handed to a marked `object`.
Where the value is an array or a collection expression, each
element is a key: a `params` parameter's arguments as gathered, `new[] { "a", "b" }` and
`["a", "b"]` written out, and a marked `string[]`'s initializer. A spread, and an array
built elsewhere, is left alone. A parameter's default is checked once, where it is
written. A call that leaves the argument out is checked only when another assembly wrote
the default, and is reported on the call, the code this build can change. A base
constructor called without a `: base()` being written has no such code, and is passed by.
So are a deconstruction's targets, and a collection expression into a type whose `Add`
takes a marked key, where `new KeyList { "key" }` is checked: the compiler shows the rule
no `Add` for it.

**A constant key.** A compile-time constant string — a literal, a `const`, constants
concatenated and folded — is checked exactly, and reported on the whole expression with
one of two messages:

- `'material.metals#other' is not a words key name: keys are dotted segments of any
  script's letters and digits, '_' and '-', in NFC, and a plural form is picked by a count,
  never named` when it fails the key-name grammar, as a `#`, a space, a doubled or leading
  dot, an emoji or a decomposed `é` does;
- `'nope.not.here' is not a known words key` when it is a name no file declares.

The first is wrong in every file, and no key added fixes it; the second is a typo or a
key not written yet. The fixes differ, so the messages do. `""` names nothing on purpose,
as an inline or a markup extension takes it to mean no key, and is never reported.

**Why `"key#form"` is no key.** Code names keys language-neutrally. Which plural forms a
key has is each language's business — English writes `#other`, Maltese `#two`, `#few`,
`#many` and `#other` — and a count picks among them: `Words.Known[key, n]`, or a `{0#key}`
selector (the runtime's *Plural forms*). A form named in code would read that form in
every language, which is English's rule hard-coded again, the very thing forms took out
of the code. So a `#` is reported as a name a key can never have, even where the file
holds the key and that form, and the message says why.

**A built key.** A string built at run time cannot be checked, but its fixed start can:
the constant left side of a concatenation, folded on into the right while the left stays
constant, or the text before an interpolation's first hole. If no key name could begin
so (`"material.metals#" + form`, `$"material..{form}"`) it is reported as no key name; if
no declared key begins so (`"bogus." + x`), as ``No words key starts with 'bogus.'``. A
fixed start some key shares is never reported, and a value with none
(`SomeRuntime() + ".suffix"`, a call) is left alone.

**What isn't a key.** A marked `object` parameter takes a key or something else:
`WordsExtension(object)` a key or a binding, `ConvertValue` whatever a converter was
handed. Only a string is checked there. A binding, a variable, `null` or `42` is silent,
and so is an array, which is that object and no array of keys,
while a literal, or a built string's fixed start, is checked as it is anywhere.

**Where the compiler cannot look.** `{l:Words key}` in XAML is compiled by the framework's
XAML compiler, which runs no analyzer, so PTL002 never sees it. In Rider the plugin's
squiggle covers it (*Keys in XAML*).

**Tests.** `WordsKeyAnalyzerTests` runs against an API of its own — a key-taking method,
constructor and property, indexers shaped like `IWords`', an interface with an
implementation that does not repeat the mark, an attribute — and one `helios-words.ini`.
Declared keys pass, `[.metals]` under `[material]` included, and an unmarked parameter
takes anything; an unknown key is reported on a method, a property and a constructor; a
plural form, a space, and the fixed starts `"material.metals#"` and `"material.."` are no
key names, while `"material." + form` passes; a call's result is ignored; a concatenation
or interpolation with a known start passes, one with an unknown start is reported, a
wholly dynamic one is ignored, and two constants fold into one exact key; an indexer's
key is checked plain, through `?[…]` and named, and an `int` indexer's is not; the count
indexer checks the key; an implementing, a generic and an inherited member are marked as
the interface member, the inherited one only on the type that implements; `""` is never
reported; an `object` key checks only strings; an attribute's constructor and named
arguments are checked; `हिंदी.शब्द` and `café` are keys and `हिंदी.नहीं` an unknown one,
while a decomposed `café`, an emoji and a leading combining mark are no key names.
`WordsKeyOperationTests` checks the shapes only operations show: a target-typed `new`; a
default, an indexer's too, reported once where it is written and not on the calls that
leave it out; a default another assembly writes, reported on the call and on the
creation; the elements of a `params` call, of an explicit array, of a collection
expression and of a marked array's initializer, a spread and a built array passed over
and a built element checked by its fixed start; a field's, a constant's and a
property's initializer, an object initializer and a `with`; a local function's and a
lambda's attributes, their type parameters' and parameters' attributes, and their marked
defaults; an array handed to a marked `object`, and to a `params object[]`, passed over
while the string beside it is checked; a parenthesized key reported parentheses and
all, a built one too; an arm of a `?:` and of a switch, a side of a `??`, a folded arm and
a built arm's fixed start, each checked on its own, and a `??=` to a marked property; and
a record's marked parameter read as its property's mark, in a `with` and an initializer,
and `[property: WordsKey]` as its parameter's, at a creation and at its default; an arm
handed to a marked `object` beside a number or a binding, and under a cast; a
parenthesized default on a local function and a lambda; and a record's member through a
second constructor, an inherited property and beside a static property of the name.

## The keys Words marks

Core, WPF and Avalonia carry `[WordsKey]` on every member that takes a key, so once an
app hands its words to the build, the analyzer checks every key it names through them:

- Core: `IWords`' indexers, the key alone and the key with a count, and `CulturedWords`'
  and `EchoWords`' indexers; `CulturedWords.GetValue`; both `RenderKey`s; `Format`,
  `FormatByName`, `FormatParams`, `FormatKnown` and `FormatKnownByName`; `ConvertValue`'s
  `object` parameter; `LazyWords`' constructor, `LazyWords.Of` and `LazyWords.Key`;
  `WordsAttribute`'s constructor and its `Key`; `ConsoleWords.WriteWords` and
  `WriteWordsLine`.
- WPF and Avalonia: `WordsExtension`'s `object` constructor and its `Key`;
  `WordsInline.Key`; `WordsConverter.Format`.

Some members take a string near a key and are deliberately left unmarked:

- `RenderText`'s `baseKey` is a context, not a key: it resolves the text's relative
  references, `{>.sub}` reading `baseKey.sub`, and need hold no value of its own.
- `EchoWords.GetValue` echoes whatever it is given as `#key#`, declared or not. Its
  indexer stays marked, so echoing an undeclared literal through it warns, by
  choice.
- `TryGetValue` and `ContainsKey`, on `IWords`, `CulturedWords` and `EchoWords`, and the
  `TryGetValue` extension ask whether a key is there, so a key that is not is an answer.
- `Words.FormKey` names the entry a count reads, for a tool that holds keys read from
  the files.

**Tests.** Nothing pins the marks themselves; the analyzer's tests mirror their shapes.
LocalizedSample builds with one PTL001 and one PTL002 on purpose, against its
`localized-words.ini`.

## Release tracking and the package

**The rules' record.** `AnalyzerReleases.Shipped.md` lists PTL001 under Release 1.0 and
PTL002 under Release 1.4.0, and PTL003 and PTL004 under Release 1.6.0, the second as
`Disabled`; `AnalyzerReleases.Unshipped.md` holds none. A new rule goes into Unshipped and moves under a release's heading
when that release is cut. The analyzer's build reads both files and warns when a rule the
code reports is missing from them, or one they list is reported by no analyzer; it reads
a rule from a descriptor written out with `new`, not from one a helper makes.

**The package.** `LocalizationAnalyzer.Package` packs `PatTech.Localization.Analyzer` at
`AnalyzerVersion` (`Versions.props`):

- `analyzers/dotnet/cs/LocalizationAnalyzer.dll`, both analyzers, for C# only;
- `lib/netstandard2.0/PatTech.Localization.dll`, compiled from `LocalizedAttribute.cs`
  and `WordsKeyAttribute.cs`: the attributes come as an assembly, not as source;
- the package readme, and the `install.ps1` and `uninstall.ps1` that add the analyzer
  to a `packages.config` project.

It declares no dependencies and is no development dependency. Core references it with
`PrivateAssets="none"`, so every app on Words gets the rules and both attributes without
asking, and a project that does not use Words can reference it alone.

**The hand-pinned consumers.** Core (and WPF and Avalonia through it), Wordsmith,
LocalizedSample, Sample-Wpf and Sample-Ava restore the package from nuget.org at a
version written into each project by hand, not at `AnalyzerVersion`, so `AnalyzerVersion`
can move ahead of nuget.org. A release that changes the analyzer goes in this order
(`.github/workflows/build.yml`, its header):

1. Bump `AnalyzerVersion`, commit, and tag `analyzer/X.Y.Z` on that commit. The workflow
   fails a tag whose number `Versions.props` does not carry, runs the test suites, then
   packs and pushes the analyzer alone to nuget.org, and releases the Rider plugin beside
   it (*Shipping the plugin*).
2. Once X.Y.Z is on nuget.org, bump the five pins to it in a commit of their own. Pushed
   before then, that commit breaks every restore.
3. Tag `api/` on that commit, so Core and its siblings depend on the new analyzer.

**The repo's own marks.** `Origin` is on the attribute from 1.6.0, and the pinned
projects could not write it before the package that carries it was out. So the commit
that moved the pins to 1.6.0 wrote these too:

- Core: `IWords`' two indexers are origins: every `IWords` makes its own text, so an
  implementation that repeats no mark, an app's own or a test's stand-in, is asked for
  none. `Describe`, both `RenderText`, `RenderKey` and `RenderCount` return a renderer's
  `ToString()`, and are origins. `Format` and `FormatByName` return `Filled(…)`: `Filled`
  is marked the origin and the two stay plain. `ConvertValue`'s two `#…#` returns and
  `EchoWords`' indexer go to one helper that makes the marker, an origin. `LazyWords.Value`
  returns its backing field, which is marked. `TryGetValue`'s `out` is an origin on both
  interfaces that declare it, `IWordsProvider` and `IWords`, which covers `WordsProvider`'s,
  filled from its dictionary, and Authoring's, which assigns it. `RenderText`'s `baseKey`, in both overloads, is
  marked `[WordsKey(Prefix = true)]` (*A key's base*).
- Wordsmith: `BrowseFilter` returns a join of labels, an origin. `GripesViewModel.Title`
  overrides a marked `Title` and returns an unmarked field, which is marked, its
  constructor's parameter with it.
- LocalizedSample: its two stand-ins, a method and a getter that return literals, are
  origins, which keeps the sample at one PTL001 on purpose.

**The VSIX.** `LocalizationAnalyzer.Vsix` is a debug harness, not a product. As the startup
project in Visual Studio, F5 opens an experimental instance (`/rootsuffix Roslyn`) with
the analyzer loaded, and breakpoints in it bind. It deploys only when built inside Visual
Studio, so `dotnet build` passes it by, and it ships nowhere.

**Tests.** `tests.yml` runs the analyzer's suite, and every publish waits on it.

## The Rider plugin

WordsXaml is a backend-only Rider plugin: a Gradle project (the IntelliJ Platform Gradle
Plugin) around a ReSharper-backend assembly, with no Kotlin frontend and no rdgen
protocol. `plugin.xml` declares the id `ai.evosonic.wordsxaml` and the name "Words XAML",
and depends on `com.intellij.modules.rider` alone; Rider's backend loads `WordsXaml.dll`
and `WordsXaml.Core.dll` from the plugin's `dotnet/` folder.

**Two assemblies.** `WordsXaml.Core`, on netstandard2.0, holds everything that can be
tested without the SDK: the parser, the index, the tooltip's body, and where a key sits
in markup or in a literal. `WordsXaml`, on net8.0, is thin glue over it, compiled against
`JetBrains.ReSharper.SDK` 2025.3.4.1.

**Requirements.** Rider 2025.3 or later: `sinceBuild` is 253 and there is no
`untilBuild`, so a newer Rider installs the plugin without a rebuild. The backend still
binds to one SDK's API; if a Rider update breaks it, the fix is to bump the SDK and
`riderSdkVersion` together, not to cap the build. `runIde` launches a sandbox Rider of
`riderSdkVersion`, 2025.3.4, which must match the SDK the backend compiles against.

**Why Rider, and not Roslyn.** Roslyn sees C# only and never runs inside a XAML file.
XAML editing in Rider is the ReSharper engine's, so completion, tooltips and squiggles in
markup can only come from a plugin to that engine. Once there, it serves C# too.

**Checked by hand.** A build proves the wiring compiles, not that a list pops up or a
tooltip shows. A change to the glue is checked by hand in a live Rider, `runIde`'s
sandbox.

## Keys in XAML

**Where a key is.** `MarkupKeys` reads the key from the extension's text, so the three
spellings agree however the XAML PSI shapes them:

```
{l:Words main.title}         positional: the constructor's [WordsKey] object key
{l:Words Key=main.title}     named: the [WordsKey] Key property
{l:Words 'main.title'}       quoted, in either quote
```

The prefix is whatever the file maps the namespace to, or none, and `WordsExtension` is
the same extension. A named `Key=` wins over a positional argument, as the property is
set after the constructor runs. A nested extension is no key: `{l:Words {Binding Name}}`
binds its key at run time. `{l:Words}` names none, and `{l:Wordsmith x}` is no Words
extension. Where a key is due but not typed — after `{l:Words `, after `Key=`, between
`''` — it is the empty key, at that place, and an unterminated extension, as it is while
being typed, reads to the end of the text. Completion and the tooltip find the extension
around the caret in the document's text, looking back through the last few `{` and never
past a `<`, so a half-typed `{l:Words ma` need not parse; the squiggle reads each markup
node's text.

**Completion.** One level of the dotted tree at a time (`WordsIndex.CompleteSegments`). The
typed key up to its last `.` is the committed prefix (`CommittedPrefix`), matched case
aside, and the list is the next level under it: each branch once, ending in `.` and
showing how many keys it holds (`3 keys`), and each leaf key with its preview. Items are
sorted ordinally and inserted in the key's own casing. Accepting a branch opens the next
level, and Rider's matcher filters a level by what is typed after the last dot. The typed
prefix runs from the key's start to the caret, and an item replaces the whole key, so a
quote stays where it is.

**The tooltip.** Hover or Ctrl+Q on a known key shows (`WordsQuickDoc.Html`):

- the key, in bold;
- its preview: the default value, or else the first language's value, unescaped and
  joined as the runtime reads it, collapsed to one line, trimmed and cut at 100
  characters with an ellipsis; `{>key}` references and `[icon:x]` tokens show as written;
- the plural forms it has in any language, in CLDR's order (`forms: #few #other`);
- the name of the file that declares it.

An unknown or empty key gets nothing from the plugin. The provider runs at priority -10,
ahead of the declared-element providers, and claims only a caret on a key.

**The squiggle.** A key no file declares is marked `Unknown words key 'x'`: a warning by
default, its severity configurable under Code Notification (`WordsXaml.UnknownKey`). It
is silent on the empty key, and while the solution holds no keys at all, so a project
that keeps its words elsewhere is not covered in squiggles. It does not tell a malformed
name from a missing one.

**Why.** An unknown key renders `#key#` at run time, and nothing in the build says so for
markup (*Where the compiler cannot look*). The squiggle turns that silent miss into a
mark at the line, and completion keeps most of them from being typed.

## Keys in C#

**Where a key is.** A string literal bound to a `[WordsKey]` target, as PTL002 finds one:
an argument of a method, constructor, indexer or attribute, an attribute's `Key = "…"`,
an object initializer's member, or an assignment to a marked property or field. A
parameter or property is marked through any member it overrides or implements, at any
remove; a field by its own mark only. `LiteralKeys` takes the key from between the
quotes of a regular, verbatim (`@"…"`) or one-line raw (`"""…"""`) literal; an
interpolated, a UTF-8 (`u8`) or a multi-line raw literal holds no key, and an
unterminated one, as it is while being typed, runs to the end of its token. The caret
must be inside the quotes.

**What it offers.** The same completion and tooltip as in XAML. Rider does not pop
completion up inside a string of its own accord; Ctrl+Space asks for it.

**No squiggle.** PTL002 already reports an unknown key in C#, in every IDE and every
build of a project that hands its words to the compiler, and a second mark would only
double it.

**Tests.** `KeySiteTests` finds the key in each XAML spelling — positional, `Key=` spaced
or quoted, either quote, `WordsExtension`, no prefix, spaces around — and none in a
nested binding, `{l:Words}`, `{Binding …}`, `{l:Wordsmith …}` or plain text; a named key
over a positional one; the empty key where one is due; the key under a caret in a
half-typed or quoted extension, and none with the caret just past it, on the name, in a
binding or in another attribute; and a literal's content as its key in a regular,
verbatim, raw, unterminated or empty literal, and none in an interpolated, UTF-8 or char
literal. `WordsIndexTests` covers the committed prefix, one level of branches with
their counts, drilling in, leaves with previews, the key's own casing, the preview's
truncation, its verbatim tokens and its unescaping, an unknown key, a key with forms
alone, and the tooltip's HTML. The SDK
glue has no automated tests.

## The plugin's reader

`WordsIniParser` copies `WordsParser`'s patterns as `WordsIniKeys` does, so everything in
*Read as the runtime reads* holds for it: headers, `[.child]`, constants, `[]`,
continuations, comments. It keeps values as `WordsParserToWordsProvider` does, and
follows the runtime there too, where that surprises:

- A repeated `value=` for the same key and language overwrites the earlier one, as the
  runtime does (it warns `WB:KOVR`), and a continuation follows the line that won.
- A trailing `\` joins with a newline and a trailing `_` with nothing; `\\`, `__` and
  `''` are one character each and never continue. Since the test pairs each `\` or `_`
  with the character after it, `a_\` does not continue: `_\` is an escaped pair. An odd
  run, `\\\`, still does.
- A header or a field starts at the start of its line, so an indented one is neither. A
  header may have text, a comment say, after its `]`.
- A field separates with `=` or `:`, spaces allowed before it; the spaces after it are
  dropped and trailing ones kept.
- Only `value` fields are kept, under that exact name: `Value=` is no value field, and
  the labels before the first block, `comment=`, `context=` and `param-x=` are read past.
- A field whose language is no language code — `value-english=`, `value-en_GB=`, four
  parts — is read past, continuation and all. A code is cased by kind: `sr-latn-rs`
  reads `sr-Latn-RS`.
- A form, `value#other=` or `value-ru#few=`, is lowercased and kept as a form of the key,
  never as a language. `#one` (the plain value is that form) and a category CLDR does not
  have are read past with their continuations.
- A block named twice in a file is one key, its fields merged, at its first line.
- A `#` line is no comment to the runtime, and no header or field either, so it is
  skipped all the same. A continued line is text, never a header, a field or a comment.

**Tests.** `WordsIniParserTests` reads section keys, default and language values, `\` and
`_` continuations, and dot-sections hanging off the last full header, siblings included;
`[]` pours nothing into the key above; header lines are numbered from 1; a repeated value
overwrites, its continuation following; a header whose name is none is skipped with its
fields and children, a constant has no children, and a dot-header before any full header
is no key; headers are read at the line start, untrimmed, with a comment after one; a
block named twice is one key; continued lines are never headers, fields or comments;
doubled escapes unescape and do not continue, `a_\` included, and an odd run continues;
`;` lines, indented too, are comments and a `#` line is skipped; separators, spacing and
`Value=`; forms are cased, continued, and refused when `#one` or no CLDR category; codes
of three parts are cased by kind, and a field whose language is none is read past with
its continuation; and `IsKeyName` takes and refuses what the runtime's grammar does.

## Shipping the plugin

**Its number is the analyzer's.** The plugin ships on the analyzer's track: its version is
`AnalyzerVersion`, which `build.gradle.kts` reads from `Versions.props`, and `plugin.xml`
gets it at build time. One number for the two means "the plugin of analyzer 1.4.0" needs no
table, and the tag's version check covers both. A release that changes only the plugin
still bumps `AnalyzerVersion` and republishes the analyzer, unchanged, at the new number.

**The build.** `./gradlew buildPlugin -PbuildConfiguration=Release` builds the backend with
`dotnet build` and packs it into `build/distributions/WordsXaml-<version>.zip`: the two
assemblies and their `.pdb` files under `dotnet/`, and a stub jar carrying `plugin.xml`.
Without the property it builds Debug, `gradle.properties`' default for `runIde`, so a
debugger binds. Searchable options are not built: the plugin has no settings pages, and
building them launches a headless Rider.

**The release.** An `analyzer/X.Y.Z` tag runs `build.yml`'s `plugin` job once the test
suites pass. It builds the zip as above and attaches `WordsXaml-X.Y.Z.zip` to a GitHub
Release for the tag, titled "Analyzer X.Y.Z", its notes saying what the plugin does and how
to install it, above GitHub's list of the pull requests since the previous `analyzer/`
tag. The release is not marked Latest; that is Wordsmith's. A zip of any other number is
refused, and a re-run uploads over what an interrupted one left.

**Installing.** Rider 2025.3 or later installs the zip from **Settings → Plugins → ⚙ →
Install Plugin from Disk…**. It is not on the JetBrains Marketplace.

**Tests.** `WordsXaml.Tests`, the core's xUnit suite, runs in `tests.yml` beside the
analyzer's, and so gates the plugin's release as it does every publish. It is in `Words.slnx` with the core; the plugin assembly is not, since it
pulls in the SDK, and builds through `WordsXaml.slnx` or Gradle.

---

## PTL003: keys named inside the files

The files name keys too. A value's reference, `{>key}`, its constant, `{$name}`, and its
selector, `{0#word}`, each render `#key#` at run time when no file declares the key.
PTL003 ("Words key a words.ini value cannot read", the same category, a warning, on by default)
checks each against what the files declare (*Where the words come from*) and reports it
where the file writes it, from its `{` to its `}`.

**The values.** Those a runtime renders: a key's `value` and its plural forms, the
default's and each language's, read as the runtime holds them, continuation lines joined
and the file's escapes collapsed. Nothing else is looked into: a label at the top of the
file; a constant's value, which is text; `comment`, `context`, `param` and `stale`; a
field whose language is no code; a form that is no CLDR category, or `#one`; and every
field under a block that is no key, or under `[]`. A field the file ends in the middle
of, its last line a continuation, is a value all the same. A field a later line of the
same file writes again, for the same key, language and form, is replaced as the runtime
replaces it and is not checked. One that another file writes again is checked in both,
since the order files load in is the app's.

**The pieces.** `WordsIniTemplate` reads a value's braces as the runtime's
`WordsTemplate` reads them (the runtime's *One pass for every brace*). An escaped brace,
`{{`, opens nothing, and a brace that opens nothing takes what it holds with it, so the
`{>fmt}` in `{0:{>fmt}}` is not a reference here either.

**The check.** A relative key resolves against the key whose words hold it, `{>.sub}`
under `[app]` reading `app.sub`, and is reported by the name it resolves to.

- A selector names a key, which a header must declare.
- A reference or a constant names a key, or one form of it by name, as `{>word#other}`,
  the form in any case (the runtime's *A form by name*). Some language's `value#other`
  must write it, since the reference would only ever read what the form falls back to.
  `#one` is the plain value, which a declared key has, and a name that is no category,
  `{>word#lots}`, is reported. A constant has no forms, so `{$name#other}` and
  `{$name#one}` are reported whatever its block writes.
- A reference or a selector that names the key whose words hold it, plain or a form, with
  a form or without, is reported: no word of a key reads another of its own, and the
  runtime renders the circular mark there. A circle through another key is the runtime's
  to cut.
- A name no key can have, `{>a b}`, is reported as no key name.

The messages are `'app.missing' is not a known words key` and `'a b' is not a words key
name: keys are dotted segments of any script's letters and digits, '_' and '-', in NFC`,
PTL002's without its word on forms, since a reference may name one, and `'item' is named
in its own words`.

**A rule of its own.** A library's words may name keys its host's file declares, constants
above all, while its compilation sees its own file alone. It hands the host's file over
too, as Sample-Shared does with a sample's `framework-words.ini`, or turns PTL003 off and
keeps PTL002 on its code. A file handed to several projects is checked in each, so one
wrong reference in it is reported once by every project that builds.

**Tests.** `WordsIniReferenceTests`: a reference, a relative one, a constant, a selector
and a named form pass on what is declared, in the default and in a translation; an
unknown one is reported at its braces by the name it resolves to, a form no language
writes, a name that is no category, `#one` of an undeclared key and any form of a
constant among them, while
`#one` of a declared key and a form in capitals pass; a key named in its own words is
reported, by a reference from a form or from its plain value, with a form or without, by
a selector and by a full name that comes back to it, while its parent, its child and a
constant naming itself are not; a name that is none is reported as none; nothing a runtime
does not render is checked, an escaped brace and a malformed one included; a continued
value is read as the runtime joins it, a reference on a continuation line, after a
collapsed escape and split across a `_` continuation each reported where written; a key
another file declares is known; with PTL003 turned off PTL002 still reports; a file
named otherwise is not read, `passwords.ini`, `keywords.ini` and `app.words.ini` among
them, while `words.ini` and `App-WORDS.Ini` in a folder are; a value the file ends in
the middle of is checked, after `_`, after `\` and after `\` with a line break; and a
value a later line replaces is not, in the default, a language and a form, case aside,
and under the key's header written again.

## PTL004: a key's name by convention

The grammar lets a key be named many ways the runtime reads without complaint and a
person reads with one: `Main.Title`, `no_spell_checker`, `café.titre`, a name six
segments deep. PTL004 ("Words key name breaks a convention", category
`PatTech.Localization`, a warning) reports a declared key whose name breaks one of a few
conventions. None is a rule of the runtime's, so PTL004 is off until a project asks for
it.

**Turning it on.** The rule is not enabled by default. A project that wants it says so by
its ID, in one `.globalconfig` at its root:

```ini
is_global = true
dotnet_diagnostic.PTL004.severity = warning
```

A report in a words file has no source file, so no section of an `.editorconfig` sets its
severity. The global file does, and so do `WarningsAsErrors` and `WarningsNotAsErrors`,
either of which turns the rule on by naming it, and `NoWarn`, which wins. Two global
files that set the line cancel each other: the compiler says so and the rule stays off,
so it goes in one. While the rule is off, no header's place is read.

**Which conventions a file keeps.** All five, unless a section of an `.editorconfig` that
matches the words file says otherwise with `words_key_conventions`: any of `lowercase`,
`hyphens`, `plain`, `near-duplicates` and `depth`, comma-separated, or `none`. That is how
a file a project hands over and does not own is left alone, and how a project whose keys
are French keeps the rest:

```ini
[framework-words.ini]
words_key_conventions = none

[fr-words.ini]
words_key_conventions = lowercase, hyphens, near-duplicates, depth
```

**Where it reports.** In the words file, on the name between a header's brackets. A name
is judged segment by segment, as the reader resolves it, a `[.child]` against its base,
and a segment is told at the header that writes it: a `[Main]` is reported and its
`[.title]` is not. A segment that many headers write, the `Demo` of nine `[Demo.x]` with
no `[Demo]` among them, is told once in a file, at the first. A header draws at most one
report of a convention, however many of its segments break it. A header whose name is no
key name declares no key and is not looked at. A constant, `[$unit]`, follows the
conventions after its `$`.

**The conventions.**

- **Lowercase.** No segment has one of `A` to `Z`. Keys are compared case and all, so
  `Main.Title` beside a `main.title` in code is the commonest way to `#key#`, and one case
  for every name leaves nothing to remember. This takes `noSpellChecker` with it.
- **Hyphens join words.** A segment's words are joined by one `-` each, as
  `no-spell-checker`: it has no `_`, and no `-` that leads it, ends it or follows
  another.
- **Plain characters.** A segment is made of `a` to `z`, `0` to `9` and `-`. The grammar
  takes any identifier character, and a name outside these is hard to type where code
  names it and open to characters that look alike. An uppercase letter and a `_` answer
  to the two conventions above and are not reported here as well.
- **No near-duplicates.** No two segments under one parent differ only by case, or by `-`
  and `_`, in one file or across the compilation's files: `file.save-as` beside
  `file.save_as` is one name written two ways. Segments are compared lowercased, with `_`
  read as `-`. The report is at the spelling that is off the conventions and names the
  other; the spelling that keeps them is not reported, and where neither does each names
  the other. It stands in place of the case or underscore report the segment would draw.
  What hangs under two such parents is not told again: `Main.title` and `main.title`
  differ in their parents and not in themselves. The same name declared twice is one
  name: a later file may write a key again.
- **Five segments.** A name has at most five. A sixth says the tree probably needs
  restructuring. It is reported at each header whose name runs past five, the `[.f]` that
  takes `a.b.c.d.e` to six among them.

A segment may start with a digit (`errors.404`), and a key may stand alone in one segment
(`greeting`): neither is a convention here. Nor is a name's length.

**The messages** give the full name, a near-duplicate's the name up to the segment
written two ways, and say which convention and why:
``'Main.Title' has an uppercase letter; keys are compared case and all, and the
convention is lowercase``, ``'file.save_as' has a '_', or a '-' that joins no two words;
the convention is one '-' between words``, ``'café.titre' has a character outside a-z,
0-9 and '-'``, ``'file.save_as' differs from 'file.save-as' only by case or by '-' and
'_'``, and ``'a.b.c.d.e.f' has 6 segments; a name deeper than 5 probably needs
restructuring``.

**What it leaves alone.** The names code hands to a `[WordsKey]`: PTL002 already says when
one is not declared, and a declared one is judged where it is declared. A key's values,
which PTL003 reads. A words file that reaches no compilation, as Authoring's embedded
ones do not. The plugin and Wordsmith's own check of a new key's name, which could say
the same.

**Why.** Every key in this repo's eleven words files, some 520 names, already keeps all
five, at one to four segments. The conventions are what the files do, written down so a
file that drifts is told.

**Tests.** `WordsKeyConventionTests`: each convention is reported on the name of the
header that breaks it, a trailing and a doubled `-`, a camel-cased segment and a constant
after its `$` among them, a segment with a `_` and a letter outside the plain ones drawing
both of theirs, while a child of a bad base, a digit-led segment, a one-segment key and a
header that is no key name draw none; a segment three headers write is reported at the
first alone, a new bad segment under it at its own header, and a header that breaks two
conventions once for each; a name is reported at each header that runs past five
segments, a relative one's sixth and seventh among them, five passing; a near-duplicate
is reported at the spelling that is off, naming the other, in one file and across two,
in place of its case or underscore report, each of two off spellings naming the other,
while the children of two such parents and a name declared in two files draw none; a
file keeps the conventions its `.editorconfig` section names, `none` exempting it; the
rule reports nothing until a compilation turns it on; and the repo's own words files,
found from its root, keep every convention.

## Origins: where text becomes localized

A `[Localized]` mark on what a member hands back says one of two things: "I pass localized
text on" or "this is where text becomes localized". A named value on the attribute tells
them apart. The plain mark is a promise that is checked, and `Origin = true` is a member's
word that it makes its own.

**The mark.** `LocalizedAttribute` has `public bool Origin { get; set; }`:
`[return: Localized(Origin = true)]` on a method, `[Localized(Origin = true)]` on a property
or an indexer. It says the member makes its text localized by its own means: a lookup, a
renderer, a join of labels it vouches for. `Origin = false` is the plain mark.

**Whose mark.** A member that carries no mark of its own answers to the member it
overrides or implements, at any remove, plain or origin as that one is: a promise that is
checked cannot be shed by leaving the mark off. Its own mark comes first, a record's other
half's with it, then the nearest up the override chain, then an interface member's; where
two interface members disagree, the plain one holds. `Origin` on an interface or an
abstract member says that each implementation makes its own text, as every `IWords` does.
The reading holds for the whole rule: a read of such a member counts as localized, and
what it is handed is checked. It is PTL002's walk (*The targets*) by the type that declares
the member, without the type a call is made on; each member's answer is found once, by
its definition, so `List<string>.Add` is `List<T>.Add`, and kept while its compilation
lives. A getter answers to its own return's mark first, `{ [return: Localized] get; }`,
which marks what the property hands back, so a read of it counts too; then to its
property's mark; then to what its accessor overrides.

**A plain mark is checked.** Each value a method marked `[return: Localized]` returns must
be localized, as an argument to a marked parameter must: every `return` statement and
expression body, an `async` method's among them, a `yield return` as one element, an
array or a collection written out element by element, each offending arm of a `?:`, a
switch or a `??` on its own. A literal, an interpolation, a concatenation, an unmarked
call and an unmarked member are all reported; `null`, `default`, `""` and `string.Empty`
pass and a local is traced, as everywhere in the rule. A return inside a lambda or a local
function answers to that function's own mark, and a lambda with none to none: the
delegate it becomes is not looked at. A marked property's or indexer's getter is checked
the same way where it has a body; an auto-property has nothing to check.

**What is checked is text.** A return is checked where its value is a `string`, or an
array or a collection of strings written out, wherever in the value it stands: under a
cast, in an arm of a `?:` or a switch, on a side of a `??`. A value of any other type is
taken at the mark's word: an array of anything but strings,
a `Task<string>` made by hand, a query over marked members, an array held in a variable,
a control. The rule has no reading of what is inside those, and would only ever flag them.

**An origin is not checked.** Nothing a member marked `Origin = true` returns is looked at,
a constant included: the rule stops where the text is made. A call to it, or a read of it,
counts as localized exactly as a plainly marked member's does. On a property the value
speaks for the getter alone, and what is assigned to the property is checked as before.

**One or the other.** A member is an origin as a whole. One that makes text on some paths
and passes it on along others keeps its plain mark, and its check, by handing the making
to a helper marked an origin.

**Built text is made text.** A concatenation, an interpolation, `string.Format` and a
string's own methods (`Trim`, `ToUpper`) build a new text from what they are given, and
are not localized whatever went in, as at an argument. A plainly marked method that
returns one is reported. It is an origin and says so, or it builds the text where the
words can shape it, with `Words.Format`.

**An `out` parameter.** A marked `out` parameter hands text out as a return does, and may
be where it is made. `[Localized(Origin = true)] out string text` says so: nothing the
method assigns to it is checked, and it may be handed on to anything. A plain one is held
as a return is: each assignment to it, and each `out` or `ref` argument it is handed on
as, whose parameter must be marked. A marked `ref` handed on is held the same way,
whatever its `Origin` says. So a
method that fills its marked `out` from a dictionary's `TryGetValue` is an origin and says
so. At a call either kind fills a local with localized text. On any other parameter, and
on a field, `Origin` says nothing and is ignored, without a report: the mark holds as a
plain one.

**A property's own text.** Inside a marked property's accessors, `value` and `field` are
the property's text and count as localized, so `get => field;` passes, `title = value`
fills a marked backing field without a warning, and a lazy
`get => field ??= Words.Known[key];` passes. An assignment to `field` there is an
assignment to the property and is checked as one, so `set => field = "raw: " + value;` is
reported. A backing field declared by hand passes its getter when it is marked itself.
`value` is the setter's last parameter: an indexer's index is a key or a number and no
text of the property's. A mark written on the backing field, `[field: Localized]`, is the
field's own, and an assignment to `field` is then one to it.

**The messages**, both PTL001, name the way out: ``The return of method `Title` expects a
localized value, or a mark that says `Origin = true` `` and ``The getter of property
`ViewModel.Title` expects a localized value, or a mark that says `Origin = true` ``. A
raw assignment to a marked `out`, and a marked `out` handed to an unmarked one, are
reported as an argument is, by the parameter and its method.

**What an upgrade sees.** An app takes the analyzer through Core's pin, so these arrive
with an `api/` update and not with a choice of analyzer. On its first build after it, a
project sees PTL001 at each plainly marked method, getter and `out` that makes its own
text, until it says `Origin = true` there or returns something localized; at each
unmarked override or implementation of a marked member that returns raw text or is handed
it, since its property and its parameters are marked as the member's are, while a read of
it that was reported no longer is; and, from
the same release, at the places PTL001 newly looks (*Where it looks*). They are warnings.
Both readmes and the attribute's documentation describe the two marks. A project that
compiles its own copy of the attribute adds `Origin` to it before it can write the mark:
the rule reads the named value by its name. Nothing is reported for a referenced
assembly's members: returns are checked in the source being compiled, so an app on a Core
built before this sees none of Core's. The repo's own marks came with the pins (*Release
tracking and the package*).

**Tests.** `LocalizedOriginTests`: a plain method flags a literal, a `const`, an
interpolation, a concatenation, a `string.Format`, an unmarked call, the raw arm of a `?:`
and a marked local function's literal, and passes a marked call, a marked member, `""`,
`null`, a traced local, an unmarked method's literal and a lambda inside a marked method;
an origin passes a literal, a `const`, an interpolation and an unmarked call, a call to
it counts as localized, and `Origin = false` is the plain mark; a plain getter is flagged
in an expression body, a block and an indexer, an origin's getter and an auto-property
are not, and an assignment to an origin's property still is; an `async` method's return,
a `yield return`, a written array's element and a string returned as `object` are
checked, where a `Task<string>` made by hand and a query are not, and a `foreach` variable
over a marked array is localized; an unmarked implementation and an unmarked override
answer to the member's mark, plain and origin, at any remove, a mark of their own first
and the plain one of two interfaces' holding, a read of one counts as localized and an
implementation's parameter is checked; `value` and `field` pass inside a marked
property's accessors, a lazy `field ??=` among them, a raw assignment to `field` is
flagged and `value` in an unmarked property's setter is not localized; a plain `out` is
checked where it is assigned and where it is handed on, to a method's and to a
dictionary's, a `ref` too, an origin's in neither, and either fills a local; and `Origin`
on a value parameter or a field changes nothing; an indexer's index is no text in its
setter; `Origin` on a `ref` handed on is held as plain, and a mark on the backing field
is the field's; a written array is checked under an arm, a side and a cast, and one of
labels or of objects is not; a getter answers to its own return's mark, an origin
property over a marked accessor is not checked, and a property whose getter is marked
reads as localized; and of two interfaces' marks the plain one holds in either order; and a member a class
inherits from a base that knows nothing of the interface answers to no mark, where a class
that declares it does.
The older suites' stand-ins, a method and getters that return literals, are origins.

## Faster lookups, tracing and reading

Four costs grew faster than the code they were paid for. None bit the repo, whose largest
words file holds 396 values and whose methods are of ordinary size; each was a cliff a
large solution could walk off, and each is bounded now.

**A built key's prefix.** The compilation's keys are sorted once, in ordinal order, when
the first built key asks, and a prefix is sought among them by binary search: the keys
that start with it stand together, from the first key that is not before it, so that one
starts with it or none does. A scan of every key for every built key took about 8 s for
1,000 absent prefixes against 100,000 keys; 100,000 against 200,000 now take a second.

**A mark's lookup.** PTL002 walked the override and interface chain afresh at every
site. A member's answer is kept, by its definition, for as long as its compilation
lives: one answer with no receiver, and one for each type it is asked on behalf of,
since a member may implement a marked interface's for a type that inherits it, and
`Base.Show` is marked on such a `Derived` and not on a `Base`. PTL001 keeps its own
(*Origins*, Whose mark).

**A traced local.** Every use of a local rescanned the scope that declares it and asked
the semantic model again for each assignment in it, so a method cost its uses times its
assignments: one local reassigned and handed on 1,000 times in one method took a minute.
A scope is walked once, at the first local traced in it: its assignments, what fills an
array or a collection, and its `out` arguments are gathered by the local they fill, and
the semantic model is asked only where a name stands, since nothing else can be a local.
A local's verdict is kept with its scope, for the compilation, unless it was reached past
a cycle of assignments that had to be cut, where it may have taken a raw local on trust.
The facts are kept per compilation, not per tree: the IDE hands an unchanged tree to the
next compilation, and facts gathered in the last one name that one's locals.
Within one value a local is judged once however many paths reach it. The top-level
statements are a scope of their own, and the types under them no part of it.

**A words file's places.** A compilation keeps the keys and the forms its words files
declare, and nothing else of them. What a rule reports inside a file it reads there, in
its own action for that file, and lets go when the action ends: PTL003 the values a
runtime renders, each character with its place, and PTL004 the headers. Kept for the
compilation, the values of a 19 MB file of 100,000 keys held about 70 MB. An action runs
whether its rule is on or not, since the rules share an analyzer, so each is registered
only where its rule's effective severity is not suppressed, asked once at the
compilation's start. Where PTL003 is on a file is so read twice, once for its keys and
once for its values, and the files are read side by side.

**Cancelling.** `WordsIniReader.Read` looks at the cancellation token at each line, and
PTL003 between values, so a large file is not read to its end after the build has moved
on.

**A brace nothing closes.** A brace that opens nothing was followed to the end of its
value for the brace that closes it, in the runtime's parser and in the port alike, so one
value of 40,000 open braces took half a minute. Both look within 256 characters now and
leave the brace alone past that (the runtime's *One pass for every brace*), and stay in
step: the parity tests read the same pieces from both, either side of the reach among
them.

**Tests.** The rules' suites pin what is reported, and none of it changed.
`AnalyzerCostTests` holds a guard against each cliff, at a size that took minutes and
under a bound a slow machine keeps with room to spare: a prefix is found among sorted
keys exactly as a scan finds it, over 4,000 seeded prefixes, and 100,000 absent ones are
sought among 200,000 keys; one local reassigned and handed on 2,000 times in one method
is traced once; and a read of a file stops when it is cancelled. `RuntimeParityTests`
reads the corpus for keys alone and finds the keys and forms of a full read, keeping no
value. `LocalizedReadingTests` judges a local reached by two paths once, thirty levels
deep.

## A key's base

`RenderText`'s `baseKey` is no key: it is what the text's relative references are read
against, `{>.sub}` as `baseKey.sub`, and it need have no words of its own. A base that no
key lies under is as likely a typo as a built key's wrong start, so it has a mark of its
own.

**The mark.** `WordsKeyAttribute` has `public bool Prefix { get; set; }`, and
`[WordsKey(Prefix = true)]` says the target takes a key's base. A member that carries no
mark answers to the one it overrides or implements, as for the mark itself.

**The check.** A constant base must be a key name, and some declared key must be the base
itself or lie under it, `base` or `base.…`: so `material` passes where `material.metals`
is declared, with or without words of its own, and `materal`, `mat` and
`material.metals.gold` are reported, as ``No words key starts with 'mat.'``. A dot
after the base is the same base: `material.` is `material`, as the runtime joins it.
`""` and `null` name no base and pass. A base built at run time is checked by its fixed start, as
a built key is.

**Core's own.** `RenderText`'s `baseKey` is marked so in the commit that moves the pins,
with the other marks that wait for the package that carries them (*Release tracking and
the package*).

**Tests.** `WordsKeyOperationTests`: a base that is a key and one that only has keys
under it pass, as do `""`, an argument left out and a built base with a known start; a
misspelt base, one that only begins a key's first segment, one below every key, a base
that is no key name and a built one with an unknown start are reported, through an
implementation that does not repeat the mark and on a marked property; a base with a
dot after it passes as the base; the mark is found through a record's other half and a
receiver's interface as the mark itself is.

## The plugin's index

*Planned, not built.*

- An empty block, or one with plural forms alone, counts as a known key, since the index
  makes an entry at the header. The runtime holds no plain value for either, so its
  indexer renders `#key#`; a forms-only key still answers a count. The analyzer counts
  headers the same way.
- "Later wins" follows the order the files are enumerated in, not the order the app
  loads them, which the index cannot know.
- Every file is reparsed on every change. An `ICache` over the `*words.ini` source files
  would reparse only the one that changed and keep its results across sessions; the
  parser and the index stay as they are, and only `WordsIndexService` changes.
- Each entry records its header's file and line for go to definition, and nothing uses
  them yet.
- A headless test of the SDK glue (`JetBrains.ReSharper.TestFramework`) would check
  completion, the tooltip and the squiggle the way they are now checked by hand.
