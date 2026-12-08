# Words Analyzer

The Words police. It makes sure your Words are actually Words.

Mark a parameter, property or field with `[Localized]` and the analyzer
checks that whatever it is handed is localized too — a Words lookup, another
`[Localized]` member, or a call to a method marked `[return: Localized]`. It
looks wherever the handing happens: the arguments of a call, a constructor, an
indexer or an attribute, assignments, initializers and defaults. Hand it a raw
string literal and you get:

```
warning PTL001: Parameter `message` in method `WriteLocal` expects a localized value
```

``` csharp
using PatTech.Localization;

WriteLocal(Words.Known["main.greeting"]); // fine
WriteLocal("hello");                      // PTL001, straight to jail

static void WriteLocal([Localized] string message) { ... }
```

It looks through parentheses, `await`, casts, `!`, `?.`, `??`, conditionals, and switch
expressions, and flags only the arms that misbehave. `null`, `default`, `""` and
`string.Empty` go through untouched: no text at all isn't text you forgot to translate.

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

That's PTL001. Three more rules mind the keys: PTL002 checks each key the code
names against the words files, PTL003 checks the keys those files name
themselves, and PTL004, for a project that asks, checks how the keys are named.
The [package's readme](LocalizationAnalyzer.Package/readme.md) shows each one
off.

## What's in this folder

| Project | What it does |
|---|---|
| `LocalizationAnalyzer` | The Roslyn analyzers themselves (rules PTL001 to PTL004). |
| `LocalizationAnalyzer.Package` | Packs the analyzers and the `LocalizedAttribute` and `WordsKeyAttribute` into the `PatTech.Localization.Analyzer` NuGet package. |
| `LocalizationAnalyzer.Test` | MSTest suite that feeds the analyzer little programs and checks it complains at the right ones. |
| `LocalizationAnalyzer.Vsix` | Debug harness. F5 launches an experimental Visual Studio (`/rootsuffix Roslyn`) with the analyzer installed, breakpoints and all. It only deploys when built inside Visual Studio, so `dotnet build` stays happy. |

## Shipping it

```
dotnet pack LocalizationAnalyzer.Package -c Release
```

Push the resulting `PatTech.Localization.Analyzer` package to your feed.
`PatTech.Localization.Core` depends on it, so most consumers get the analyzer
(and `[Localized]`) for free just by using Words; anything else that wants
supervised strings can reference it directly as a normal `PackageReference`.

## Debugging it

Set `LocalizationAnalyzer.Vsix` as the startup project in Visual Studio and
hit F5. A second Visual Studio opens with the analyzer loaded; open any
project that uses `[Localized]` and your breakpoints in the analyzer will
hit as it types.

## The spec

What the rules check, exactly, and what the Rider plugin that ships beside the
analyzer offers, is in [SPEC.md](SPEC.md).
