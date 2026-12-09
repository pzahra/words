# Words Analyzer

The Words police. It makes sure your Words are actually Words.

This is the analyzer for [Words](https://www.nuget.org/packages/PatTech.Localization.Core),
the .NET localization library. Most people don't install it explicitly — Words
brings it along — but it stands alone for any project that wants its strings
supervised.

## What it does

Mark a parameter, property or field with `[Localized]` and the analyzer checks
that whatever it is handed is localized too: a Words lookup, another
`[Localized]` member, or a call to a method marked `[return: Localized]`. It
looks wherever the handing happens: the arguments of a call, a constructor, an
indexer or an attribute, assignments, initializers and defaults. Hand it a raw
string literal and the build tells you:

```
warning PTL001: Parameter `message` in method `WriteLocal` expects a localized value
```

``` csharp
using PatTech.Localization;

WriteLocal(Words.Known["main.greeting"]); // fine
WriteLocal("hello");                      // PTL001, straight to jail

static void WriteLocal([Localized] string message) { ... }
```

It sees through parentheses, `await`, casts, `!`, `?.`, `??`, conditionals, and switch
expressions, and flags only the arms that misbehave — so the one bad branch
lights up, not the whole statement. `null`, `default`, `""` and `string.Empty` go
through untouched: no text at all isn't text you forgot to translate.

An array is its elements, each one checked. And `[return: Localized]` is a promise
that is kept: what the method returns must be localized too, and so must what a
marked property's getter returns. What is checked is text, a `string` or strings
written out in an array or a collection; anything else returned, a `Task<string>`
made by hand, a query, an array held in a variable, is taken at the mark's word. A
member that makes its own text, a lookup or a renderer, says so and is taken at its
word:

``` csharp
[return: Localized(Origin = true)]
static string Missing(string key) => $"#{key}#";
```

The other side of the lookup is the key. Mark a parameter, property or field
with `[WordsKey]` and every constant string handed to it must be a key some
words file declares, or with `[WordsKey(Prefix = true)]` a base some declared
key is or lies under — Words 1.5.0 marks its own, so `Words.Known["main.greetng"]`
and `Words.FormatKnown("main.greetng", name)` are caught too. Add your ini as
an AdditionalFile and a typo gets you:

```
warning PTL002: 'main.greetng' is not a known words key
```

``` xml
<AdditionalFiles Include="Assets\words.ini" />
```

The files get the same once-over. A value that names a key, as a reference
(`{>main.greetng}`), a constant (`{$unit}`) or a plural selector (`{0#file}`), is
checked against what the files declare, and reported in the ini, at the brace:

```
words.ini(12,18): warning PTL003: 'main.greetng' is not a known words key
```

A reference may ask for a plural form by name, `{>file#other}`. PTL003 wants some
language to write that form for the key, and reports a key that is named in its own
words, `value#other={>file}s` under `[file]`, which the runtime renders as `# ∞ #`.

A library whose words lean on keys its host declares hands the host's file over
too, or switches PTL003 off with `<NoWarn>` and keeps PTL002.

A words file is one named `words.ini`, or whose name ends in `-words.ini`
(`app-words.ini`, not `passwords.ini`). Without one among the AdditionalFiles, PTL002
and PTL003 stay quiet.

There is a fourth rule for those who want their keys tidy. PTL004 holds a declared
key's name to five conventions: lowercase, one `-` between words, only `a` to `z`,
`0` to `9` and `-`, no two segments under one parent that differ only by case or by
`-` and `_`, and at
most five segments. It is off until you ask, in a `.globalconfig` at your root:

``` ini
is_global = true
dotnet_diagnostic.PTL004.severity = warning
```

```
words.ini(40,2): warning PTL004: 'Main.Title' has an uppercase letter; keys are compared case and all, and the convention is lowercase
```

A words file you don't own can sit it out, from an `.editorconfig`:

``` ini
[framework-words.ini]
words_key_conventions = none
```

## Getting it

You usually don't have to. `PatTech.Localization.Core` depends on this package,
so anything already using Words gets `[Localized]`, `[WordsKey]` and the rules
for free. To put the attributes on strings in a project that doesn't otherwise
use Words, reference it directly:

``` xml
<PackageReference Include="PatTech.Localization.Analyzer" Version="1.6.0" />
```

It adds the PTL001 to PTL004 analyzers and a small `PatTech.Localization.dll`
that defines `[Localized]` and `[WordsKey]`, and nothing else — no other package
dependencies come along.

## The rest of the suite

- **[PatTech.Localization.Core](https://www.nuget.org/packages/PatTech.Localization.Core)** — the engine: `words.ini` files, lookups by key, languages and fallbacks, `{0}`/`{Name}` parameters, `{>key}` references, a markdown dialect.
- **[PatTech.Localization.WPF](https://www.nuget.org/packages/PatTech.Localization.WPF)** — Words in the XAML: the `{l:Words key}` markup extension, markdown inlines, converters and image schemes.
- **[PatTech.Localization.Avalonia](https://www.nuget.org/packages/PatTech.Localization.Avalonia)** — the same, for Avalonia's AXAML.
- **Wordsmith** — the desktop editor for `words.ini` files, published on [GitHub Releases](https://github.com/pzahra/words/releases).
