# Words runtime — what the library guarantees

The runtime is the library an app actually ships: `Localization-Core` and the
framework packages on top of it (`Localization-Wpf`, `Localization-Ava`).
Wordsmith, the editor, has its own spec ([../WordsEdit/SPEC.md](../WordsEdit/SPEC.md)),
and so does `words`, the command line ([../WordsCli/SPEC.md](../WordsCli/SPEC.md));
this one fixes the runtime's behavior. A section is what the library does
today, unless *Planned, not built.* stands under its heading: then it is the
shape the feature takes when it is built, or the question it has to answer
first.

## The dictionary is a snapshot

`Words.Known` is the process-wide dictionary, built once at startup:
`WordsBuilder.Create().Load(…).Digest(code)` flattens every loaded source into
one language (exact code → each shorter code → default), installs it, and
applies its cultures to the threads. From then on it is a *snapshot*. A value handed out is a plain
string the caller owns; `{l:Words key}` resolves once when the XAML is parsed
([the extension](../Localization-Wpf/WordsExtension.cs) returns the string and is
discarded); `LazyWords` caches its lookup on first read. Replacing `Words.Known`
changes what *later* lookups return — it does not reach back into anything
already rendered.

Changing the display language therefore means building a new dictionary and
restarting — the model Wordsmith itself follows (its own spec, *Wordsmith's own
words*: picking a language "restarts the editor with the same files open") —
unless the app opts in to *Live language switching* below. The builder's
un-flattened sources are released once `Digest` has run; nothing keeps them,
unless `Live()` asked.

**Why.** The common app ships one language per process, or relaunches to switch.
Holding every language's source in memory and wiring every rendered string for
live replacement is a cost that app should not pay by default. Live switching is
the opt-in below.

## Live language switching

Switch the display language in a running process and have every string on screen
follow — for the app that wants it, and only for that app. The whole feature is
opt-in, chosen before `Digest`, and invisible when it is not: off, the runtime
behaves exactly as *The dictionary is a snapshot* describes, byte for byte.

**Turning it on.** `WordsBuilder.Live()`, chained before `Digest`, keeps the
builder — its un-flattened per-language sources, its `Debug`/`UseSystemNumbers`
settings and its `ConfigureDescribe` registrations — alive as `Words.Live`
instead of letting it go, and arms the watch
registry below. Off (the default: `Words.Live` is null), `Digest` lets the
builder go and every hook in this section is a no-op; `Live(false)` lets the builder
go again.

**Re-flattening.** With the sources retained, `Words.SwitchLanguage(code)`
re-flattens for the new language and assigns `Words.Known` — the same flatten the
builder runs at startup, without touching disk. The assignment is the trigger:
everything downstream hangs off the `Words.Known` swap, so a plain
`Words.Known = dictionary` relocalizes just as well.

**LazyWords is the proxy.** [`LazyWords`](Words.cs) holds a key, resolves it
against `Words.Known` on first read, and caches it. It implements `INotifyPropertyChanged` and `IKnowWords`, the one-method seam
(`Refresh()`) the registry calls; its `Refresh()` drops the cache and raises
`PropertyChanged(Value)`, so the next read re-resolves and any binding over it
re-pulls. That is the whole proxy — no new type. A *literal* `LazyWords` — the
implicit `operator LazyWords(string)`, or one whose `Value` was assigned — holds
text, not a key, and never resolves, so it never watches and `Refresh` leaves it
be.

**Registration is at resolution, not construction.** Anything implementing
`IKnowWords` joins the registry through `Words.Watch(this)`; a view model that
wants to re-raise its own notifications on a swap implements it and registers
from its constructor. `LazyWords` registers not from its constructor but when
`Value` is read — the moment it actually touches `Words.Known`. That suits its
laziness and, more usefully, keeps out the literals that never resolve: an
unread holder stays out of the registry until something reads it. Registering
again is cheap and re-homes the watcher to the calling thread, so a holder read
from a new thread is refreshed there; on the same thread it takes up the thread's
synchronization context where it registered with none, as a WPF thread does that
builds its window before `Dispatcher.Run()`. A holder registers before it looks up,
and keeps what it found only while `Words.Known` is still the dictionary it asked,
so a swap during its first lookup leaves it on the new words.

**One proxy per key.** `LazyWords.Of(key)` hands out the one holder for a key
that every caller on the thread shares while anything holds it — held weakly, so
a key nobody binds any more goes, and its husk is overwritten the next time the
key is asked for. A window with forty labels over forty keys carries forty proxies
and a swap raises forty `PropertyChanged`, not one per visual. Each thread has its
own, as it has its own trigger (*One trigger per thread*), so a key two UI threads
bind is refreshed on each, and the end of one leaves the other's switching.

**Living bindings.** A rendered string follows a swap only if the markup hands
XAML something that stays connected, so in live mode `{l:Words key}` returns a
binding, not a string: a one-way `Binding` to the shared proxy, path `Value`. It
does so where a binding can land — a dependency property on WPF, a styled
property on Avalonia, or a WPF style setter, which applies the binding per
element — and hands the string, resolved once, anywhere else: a
`ConverterParameter`, a `StringFormat`, a plain CLR property. A WPF template
asks with a placeholder for the target and keeps what it gets for every element
it makes, so a string there would be frozen in the language the template first
loaded in, or as `#key#` if that was before the words; in a template the
extension hands the binding live or not, and each element resolves its own.
Avalonia builds a template's content per element, so its extension sees the real
target there already. Avalonia's loader
would take a binding handed to an object-typed property (`Content`) as the
content itself, so there the extension binds the property directly and hands
back the current text. Avalonia also holds a binding's source weakly, and the
shared holder's other owners are weak too, so the extension parks the holder on
the target, which keeps it for as long as it lives; WPF's binding holds its
source itself. Off, each shape is its snapshot self, so live mode costs nothing
when it is not asked for.

**Bound keys and converters.** `{l:Words}` takes a whole binding as well as a
key, through one `object` constructor that branches on what it got:

- `{l:Words {Binding KeyName}}` — a binding with no converter. The bound value
  *is* the key, looked up whenever it changes and, live, on every swap.
- `{l:Words {Binding Status, Converter={StaticResource WordsFormat}, ConverterParameter=op.status}}`
  — a binding carrying its own converter (a template fill here, an
  [`EnumDescriptionConverter`](../Localization-Wpf/EnumDescriptionConverter.cs)
  or `FlagsDescriptionConverter` elsewhere). `{l:Words}` never has to know which:
  the inner binding's converter says how to localize, so the enum-vs-template
  choice is the author's, not the extension's.

Off, each shape is its snapshot self: the bound key gains the lookup as its
converter (and a one-way mode, if it named none), and the converted binding is
handed on untouched. The result is a binding either way, so its target must be
able to hold one. A `MultiBinding`, or WPF's `PriorityBinding`, is handed on
untouched in both modes. On Avalonia a compiled binding is wrapped like a
reflection one, and an object-typed target is bound directly, as for a key. The
extension builds what it hands out once, on first use: the binding it was given
can change only before its first use, and an extension in a template may be
asked again for each instance.

**The XAML analyser.** `Key` names no constructor argument. Marked
`[ConstructorArgument("key")]`, a `string` property naming the `object`
constructor's argument, it would make the IDE's XAML analyser balk at a key
passed as a string, `{l:Words some.key}`, though that builds and runs. The mark
is for XAML serialization, which nothing does with `{l:Words}`; both twins go
without it.

**The converter hoist.** Wrapping a converted binding in a `MultiBinding` with
the trigger is *not* enough, and the reason is easy to miss: a `MultiBinding` does
not re-run a child's converter when a sibling leg changes — each child caches its
converted value and recomputes only when its own source moves, so pulsing the
trigger hands back the source leg's stale string. Live, `{l:Words}` therefore
**hoists** the inner binding's converter: it reads `.Converter`,
`.ConverterParameter`, `.ConverterCulture` and `.StringFormat` off the binding
(which arrives before it is instanced, so they move cheaply, no clone), clears
them, uses the bare source as leg 0, adds the trigger as leg 1, and its
multi-converter re-applies the hoisted converter to the current source value —
or, for a bound key, looks the key up — with the string format on the
`MultiBinding`, applied after it as it was. A swap pulses the trigger, the
multi-converter runs again, and the value re-localizes; a source change drives it
the same way. Avalonia takes the same hoist, so the twins match; its
`ConverterCulture` arrived after 11.0, which the package still takes, so it moves
only where it exists. This is display-only: the hoisted converters are one-way
(`ConvertBack` throws), which localization is.

**The trigger.** `TriggerWords`, in Core: a keyless `IKnowWords` carrying no
text, only the pulse — a `Pulse` count that raises `PropertyChanged` on every
swap. Each thread has its own (*One trigger per thread*). The extension
registers its thread's (`TriggerWords.Watch()`) when it builds a live
multi-binding; off, it never pulses. An app can give its own multi-bindings
the same leg.

**Rendering controls.** A control that renders Words itself rather than handing a
string to a property — `WordsInline`, on both frameworks — implements
`IKnowWords` directly and rebuilds its content on `Refresh`, no binding in the
middle. Same registry, same weak hold, same threading rules.

**The registry.** A `ConditionalWeakTable` in Core, keyed by the watcher: an
entry lives exactly as long as whatever else holds its watcher and no longer,
with nothing to sweep, and registering twice is one entry. This is deliberately
*not* a `static event Words.KnownChanged` — a static event roots every
subscriber and is the textbook managed leak. `Words.Watch` is the entry point;
off, it returns immediately, so the call site needs no condition of its own.

**Threads.** `Words.Known`'s setter is volatile and callable from any thread, and
a refresh touches UI objects. The registry notes the thread and the
`SynchronizationContext` a watcher registered on: a swap on that thread refreshes
it inline, a swap from another posts the refresh to that context — one post per
context, however many watchers — and sets the new cultures on the thread it
lands on, so a switch raised on a background thread reaches each binding on the
dispatcher it belongs to, cultures and all.

**Robustness.** The refresh walks a snapshot of the registry (a refresh may
register new watchers), and a watcher whose `Refresh` throws is reported to
`Words.Logger` (`WORDS:REFRESH`) and skipped, so one bad listener never aborts
the relocalization.

**Nothing here is new capability.** Every piece of this is reachable by hand with
the library as it stood: `Words.Known` is swappable from any thread, a builder
kept alive re-flattens for another language, and any object can read
`Words.Known` on demand and raise its own change notification. An app determined
to switch live could wire all of it itself. Live mode is that wiring done once —
weakly held, thread-marshalled — so the app gets the shortcut instead of the
plumbing. That is also why it stays opt-in: it earns its keep only for the app
that wants it, and costs the others nothing.

**What does not follow.** A string a view model composed and kept stays a
snapshot, and so does a binding never wrapped in `{l:Words}` — a plain
`{Binding X, Converter={StaticResource WordsFormat}, …}`, a `StringFormat` —
because Core cannot reach a `Converter=` it was never handed. WPF's default
binding culture (`Digest(…, includeFrameworkElements: true)`) is a one-shot
metadata override and does not move with a switch; a live app sets `Language` on
its windows itself, or formats through `WordsInline` and `Words.Format`, which
use the thread culture the switch sets.

**Tests.** Headless, all of it: opt in, digest, take a `LazyWords`, read it,
`SwitchLanguage`, and its `Value` is the new language and its `PropertyChanged`
fired; a plain `Words.Known` assignment does the same; off by default, a holder
never registers and a swap notifies nothing — the snapshot behavior above,
pinned; a literal never watches; `Of` shares one holder per key; a holder with no
other referent is collectable and the registry neither resurrects nor refreshes
it; a watcher that throws is logged and the next one still refreshed; a switch
from another thread posts once to the watcher's context. On each framework, a
property bound through `{l:Words}` follows a switch — a WPF setter, an
Avalonia `Content`, and a key in a control template, made before or after the
words were loaded, too — a `StringFormat` keeps the string, `WordsInline` renders
again, and off, the markup is the snapshot. Over a binding, on each framework: a
bound key follows its source and a switch, a converted binding converts again on
a switch and on a source change, and off, both follow their source only; an
Avalonia compiled binding and object-typed target are wrapped too; a WPF setter
takes a bound key, and a WPF template loaded twice converts in both. The trigger
pulses on every swap and is still when off.

## Link colour from the theme

A link the markdown renders takes its colour from the theme, so it reads on a
dark background as well as a light one, and a theme switch repaints it as it
does a `dynres:` image.

**The brush.** The link's foreground is the resource `WordsLinkBrush` (a brush or
a colour), looked up from the link itself, so it resolves through the window, the
application and, on Avalonia, the theme variant — and follows when any of them
changes. WPF holds a resource reference on the `Hyperlink`; Avalonia binds the
`Hyperlink`'s foreground to the resource. The packages' converters dictionaries
define a default — blue on WPF, a light and a dark variant on Avalonia — so an app
that merges them, as it already does, gets a link that reads in both themes. An
app that defines its own `WordsLinkBrush`, in its theme dictionaries or the one it
swaps in, overrides it; both samples do, and their theme switch shows it. The
underline does not follow the theme, and the console keeps its ANSI blue.

**Nothing defined.** An app that defines no brush and merges nothing still gets
blue: the link carries it as a fixed fallback until the lookup finds something,
and returns to it if the resource goes. A `Hyperlink` an app writes in its own
Avalonia markup keeps the class's blue default; only rendered Words follow the
resource.

**Tests.** On each framework a link with no resource anywhere is blue; on WPF a
link follows its theme dictionary swapped for another, on Avalonia the theme
variant, and the Avalonia package's default reads differently light and dark; a
code span inside a link takes the link's colour; both converters dictionaries hold
the default.

## Code spans

A value can show an API name, a file name or a line of `words.ini` as written,
in a code span.

**The syntax.** CommonMark's: a run of backticks opens a span and the next run
of the same length closes it, so `` `{l:Words key}` `` shows the extension, and
double backticks hold a single one. A span binds tightest — the parser lifts
every span out before it reads any other markup — so nothing inside is markup: no
emphasis, no entities, no shortcodes, no links, no images, and a `*` in a span
neither opens nor closes the emphasis around it. A span may sit in emphasis or a
link label, and in an image's alt text or a title it reads as written. One
leading and trailing space are trimmed when both are there. An unclosed run is
literal backticks.

**Blocks.** Unlike CommonMark, a line break inside a span is kept, not turned
into a space: a value has one only because a trailing `\` asked for it. A span
that starts and ends on a line break drops one at each end, so backticks on lines
of their own fence a block:

````ini
[how.greeting]
value=Write it like this:\
```\
[greeting]\
value=Hello\
```
````

The fence takes no info string; a word after the opening backticks is code.

**What is not protected.** A span protects its text from markdown only.
References expand at lookup, before markdown sees the value, so a `{>key}` shown
in a span still escapes its brace, `{{>key}`; and a value handed to `Format` is a
format string, braces in a span included. The escape reads the same whether the
value is formatted or not: `{{` is one brace, and a `}` is always itself, so a span
showing a template or JSON escapes its opening braces and nothing else.

**The renderers.** `MarkdownParser` has `protected virtual TInline Code(string
text)`, defaulting to `Run(text)`, so a parser of one's own written before it
keeps compiling and shows the text plain. WPF and Avalonia render a monospace run
on a subtle background, from the resources `WordsCodeFont` and
`WordsCodeBackground` (a brush or a colour), looked up and followed the way a
link's colour is. The converters dictionaries define both; where neither is
found, the same look stands in: Consolas on a translucent grey that reads on a
light theme and a dark one. A span keeps the colour of the text around it, a
link's included. The console renders a span dim (ANSI 2), bold picking up again
after a span inside it, and plain text drops the backticks.

**Tests.** Spans with emphasis, links, images, entities and shortcodes inside
read back verbatim; a span inside italics leaves the italics whole, and sits
inside bold and a link label; a double-backtick span holds a single backtick; an
unclosed run, or one closed by a run of another length, stays literal; one space
or one line break is trimmed at each end, and inner line breaks are kept; a span
in alt text and a title reads as written; a parser with no `Code` of its own
renders a run. On each framework the span carries the monospace family and the
tint with no resources anywhere, takes both resources from where it lands and
follows a swap, and on Avalonia follows the theme variant; both converters
dictionaries hold the two defaults. The console writes the dim sequence, resumes
bold after it, and writes nothing with ANSI off.

## Language codes

A language code is the BCP 47 subset `language(-Script)?(-REGION)?`: a
language of 2 or 3 letters, a script of 4 letters, and a region of 2 letters or
3 digits. That is `en`, `ceb`, `es-419`, `zh-Hans-CN` and `sr-Latn-RS`. Variants
and extensions wait until somebody asks. Each subtag is cased by its kind, so
`sr-latn-rs` reads `sr-Latn-RS`, and codes compare in that form. `LanguageCode`
is the type, and its `TryParse` is the one check behind the parser's fields,
`NormalizeLanguageCasing`, the authoring reader, the command line, Wordsmith's
language manager and Wordsmith's startup.

**Falling back.** A code falls back by truncation, one subtag at a time:
`zh-Hant-TW` reads `zh-Hant`, then `zh`, then the default (`LanguageCode.Chain`).
`Flatten` takes each key from the first of those with a value; under `Debug` a
shorter code's words are branded 🕮 and the default's 📚, the first found
included where the language has no words of its own. The plural rules look
a code up the same chain. A region falls back past its script, never across to a
sibling, so Traditional never reads Simplified. The family fallback, `en-GB`
to `en`, is the two-subtag case of this.

Windows names its Chinese cultures by region alone, `zh-TW` and `zh-CN`, while
its other languages written in more than one script carry the script
(`sr-Latn-RS`). So a Chinese region that names no script falls back through the
one it writes, as CLDR's likely subtags have it: `zh-TW`, `zh-HK` and `zh-MO`
read `zh-Hant`, then `zh`, and `zh-CN` and `zh-SG` read `zh-Hans`, then `zh`. A
script the code names comes first, so `zh-Hans-HK` reads `zh-Hans`. Other
regions, and other languages, fall back by truncation alone, and the rest is
the file's to name: a language's default script goes under its plain code
(`pa`, not `pa-Guru`), as BCP 47 advises, and a region another platform names
without the script it writes (Linux's `pa_PK`, which writes Arabic) gets
words of its own, `pa-PK`, or the app passes a code with the script.

**A culture's name.** `Flatten` and `ToWords` also take a culture's name, which
can say more than a code: `ca-ES-valencia`, `en-US-POSIX`. It reads as the
longest run of leading subtags that is a code (`LanguageCode.TryRead`), so an
app that digests `CultureInfo.CurrentUICulture.Name` starts in any locale.
`IWords.Language` is that code. `ToWords` takes the name's culture where .NET
knows the name, so `ca-ES-valencia` keeps its variant, and else the code's: a
POSIX `en_US` gets `en-US`'s, and `sr_Latn_RS`, which .NET refuses, gets
`sr-Latn-RS`'s. A name that starts with no code at all is still an
`ArgumentException`.

**Another culture's figures.** `ToWords(languageCode, formatting)` builds the language's
words with `formatting` as the culture numbers and dates are written in: Italian words
with Swiss figures. The language still picks the plural forms and is the UI culture;
`formatting` is the culture `SetCulture` sets for the thread, as `UseSystemNumbers` sets
the system's, and wins over it. `null` is `ToWords(languageCode)`.

**A field that is no code.** A field like `value-english=` is read past, along
with its continuation lines, and reported through
`IWordsParserConsumer.VisitBadLanguage`. A runtime warns `WP:LANG`; the
authoring reader gripes that Save will drop it too. A key's `param-name=` names
a parameter, not a language, so it is read as written; the top-of-file
`param-xx=` belongs to language `xx`. An ini that borrows the format for
suffixes of its own turns `WordsParser.LanguageSuffixes` off, as Wordsmith's
settings file does for `scheme-decode=`.

**Tests.**
- The grammar accepts each subtag kind in any case and cases it, and refuses a
  subtag too long or too short, subtags out of order, and `_` as a separator.
  A culture's name reads its leading code.
- Each code's chain, a Chinese region's through its script included, and the
  `DefaultSpeaks` matrix with scripts.
- `Flatten` falls back through three levels, branded, never across scripts, and
  takes a culture's name; it reads `zh-TW` in Traditional and `zh-CN` in
  Simplified, and `zh-Hans-HK` by the script it names; `ToWords("sr-latn-rs")`
  builds, and `ToWords("en_US")` has the `en-US` culture.
- The plural rules look codes up through the chain.
- A runtime reads a three-part code and skips `value-english` with its
  continuation. The authoring reader gripes about it.
- Parameters are read as written, and a settings file keeps its own suffixes.
- An XLIFF target of three parts survives a save and a reload, and one that
  says more reads as its leading code.
- The command line writes and lists in any code.
- Wordsmith's manager takes `ceb`, `es-419` and `zh-hans-cn`, refuses `DE`
  beside `de`, and its startup reads `sr-Latn-RS`, or anything else, without
  throwing.

## The default's language

A key's `value=` is the default, the words an app reads when a language has
none of its own. It has no language code, but it is always written in some
language, and a file can say which one.

**The declaration.** A keyless `value=!xx` in the top-of-file language section
names the default's language. The top-of-file `value-xx=` lines are the
languages' own names (endonyms) and `comment-xx=` lines their names in the
default's language (exonyms), English unless the declaration says otherwise.
An exonym is optional, and Wordsmith writes one only where it was given. To
the parser the declaration is just a label of the default, as `value-xx=` labels
language `xx`. The `!` is what keeps it off `GetLanguages()`, as for any
`!Label`, so a runtime that predates it lists nothing new. The language it names
is usually registered too, so it stays on the menu and keeps its culture. It
need not be. Being a label, it is the last file's: a later file's keyless
`value=` without the `!` labels the default anew, and the declaration is gone.

**Where the default speaks.** The default speaks its own language and every
code that falls back to it (*Language codes*). An `en` default speaks for `en`
and `en-AU`, and a `zh-Hant` default for `zh-Hant-TW`. An `en-AU` default
speaks for `en-AU` alone, so `en-US` and `en` still miss their words
(`WordsParser.DefaultSpeaks`). In those languages, falling back to the default
misses nothing. `WordsBuilder.DefaultLanguage` reads the declaration (the last
file loaded wins), and `Debug()` leaves the default unbranded where it speaks:
no 📚. Fallbacks to a shorter code keep their 🕮.

**Tests.** A file declaring `en` brands nothing in `en` or `en-AU` and still
brands `de`, and lists exactly its three languages. An `en-AU` default brands
`en-US`. `DefaultSpeaks` covers the matrix, case included. A later file's plain
label clears the declaration, and a later declaration replaces it.

## Key names

A key's name is segments of letters, digits, `_` and `-`, each starting with
one of the first three, joined by dots: `menu.file-open`. Letters and digits
are any script's, as Unicode's identifiers have them (UAX #31): a segment is
XID_Continue characters and `-`, starting with an XID_Start character, a
decimal digit or a connector such as `_`. That is UAX #31's default identifier
in a declared profile, where a digit or a connector may start a segment and a
dash continue one, so `errors.404`, `हिंदी.शब्द`, a Persian word with its
non-joiner and letters past the 16-bit plane are all names. A name is in NFC,
so it compares by its code points and two spellings of `é` are never two keys;
a platform without ICU (invariant globalization) cannot tell, and takes a name
as written. A constant is `$` and one segment, `$unit`, and has no children. A
header is `[name]`, or `[.child]` under the last full header, and the key it
resolves to must be a name. `WordsParser.IsKeyName` is the check, and
`IsKeySegment` its one segment; the analyzer and the Rider plugin port it.

**Why there is a grammar.** `#` marks a plural form, so `[lang.c#]` beside
`[lang.c]` would read as a form of `lang.c`. A space, `=`, `:`, `;`, a brace
or `>` is no better: the reference and selector syntax, `{>key}` and
`{0#key}`, could never name one.

**What a runtime does.** A block whose name is none is skipped, its fields with
it, and warned about once (`WP:NAME`, with the key it resolved to); so are the
`[.child]` headers under it, and under a constant. An empty header, `[]`, is a
header too, though no key's: a runtime skips it, warns `WP:NAME` with an empty
key, and resolves a `[.child]` under it against nothing. The parser itself reads
past every field under it, since a consumer couldn't tell them from the
top-of-file fields. A file's top-of-file labels
are read, whichever block the file loaded before it ended in. The one check
serves every reader: the authoring reader keeps such a block, griping that a
runtime skips it, so an editor can rename it (the editor spec's *The
document*), all but `[]`, which has no fields to keep and which a save drops
with a gripe; the command line writes no key that is none; an import makes a
foreign name one.

**Tests.** The grammar accepts dotted segments in any script, dashes inside,
and a one-segment constant; it refuses an empty name or segment, a leading dot
or dash, `$` inside or a constant's child, and each of the characters above.
Devanagari's spacing marks, a Persian non-joiner, letters past the 16-bit plane
and a digit of any script are its; a leading mark or joiner, an emoji, a lone
surrogate, a letter NFKC would change and a decomposed `café` are not.
A runtime skips `[lang.c#]` and its continued value, warns once, and reads
`[lang.c]` and the block after; it skips the children of a constant and of a
skipped block; a second file's labels are read after a first that ended in a
skipped block. The authoring reader keeps the block, with its gripe, and saves
it back unchanged; the command line refuses to write one and removes one; an
import maps WinForms' and bracketed names and tells two apart, and keeps
हिंदी's marks.

## Plural forms

Pick the word for a count in the dictionary, not in code. The app that writes
`count == 1 ? "file" : "files"` has encoded English's rule: Maltese gives 2 a
form of its own, puts 3 to 10 in the plural and goes back to the singular from
11; Arabic has six forms; French counts zero as singular. The translator who
knows the rule cannot reach the code that applies it, so the choice moves into
the value, where the translator is.

**The forms.** A key's plural forms are variants of its value, marked with the
category after the language: `value-en#other=Words`, or `value#other` for the
default. The plain value is the `one` form, implied — every key already has it,
and it is what `{>word}` and the indexer render — and a language with one form
writes only that. Comment, context and stale stay one per key. To the runtime a
form is an entry beside its key's value, keyed `word#other`, so it digests per
language as a value does, with one difference: a key's forms come whole from
one level (*Which form a count reads*). `Debug` brands a form that fell back
as it brands a value, and marks 🎲 a count whose category has no form, on the
text it reads instead (*Which form a count reads*). The mark is the forms' alone: a block
whose name holds a `#` is no key (*Key names*), skipped with `WP:NAME`, and a form that is none is warned about
(`WP:FORM`) — one on a label, one on a constant, whose value is text in every
language, `#one` (the plain value is that form), or a category CLDR does not
have — which is left out.

```ini
[word]
value=Word
value#other=Words
value-it=Parola
value-it#other=Parole
value-mt=Kelma
value-mt#two=Kelmtejn
value-mt#few=Kelmiet
```

The categories are Unicode CLDR's six — zero, one, two, few, many, other — and
which numbers fall in which is CLDR's rule for the language, carried as a table
in Core since .NET exposes none; the integer rules cover nearly every real call,
so fractions may wait. The table follows the current CLDR release, newer forms
included: French, Italian and Spanish use `many` for exact millions ("un milione
di file"), which older tables lack. An English file writes `other` and nothing
more, and a Maltese translator adds `few`, and `two` for a word that keeps a
dual, as *kelma* does, without a line of code changing.
`PluralRules.Select(language, n)` names a count's category and
`PluralRules.Categories(language)` the ones a whole number reaches, so Russian's
`other`, which takes only fractions, is not among them. The six are constants
beside them, `PluralRules.Zero` to `PluralRules.Other`, so code names a
category, as `Words.FormKey` takes one, by a symbol rather than a string; the
runtime and the authoring side do. A code the table does
not know falls back through its shorter codes (*Language codes*: `pt-BR` is
`pt`; `pt-PT` has its own rule), a language it does not know has only `other`,
as CLDR's root does, and the invariant culture counts as English. Until fractions
come, a number with a fractional part is `other`, a `float` or `double` included
where a `decimal` would round it whole (`1.0000001f`); the sign is ignored, and a
whole value counts as whole whatever its scale or type, `Int128` and
`BigInteger` among them, keeping the low digits a rule reads past `decimal`'s
range, and past the 15 digits `decimal` keeps of a `double` (`1e15 + 1` is
`one` in Russian). The tables come back read-only.

**Which form a count reads.** The category's form, else, for an optional
category, the form it reads instead (below), else the key's `other` form, else
its plain value. `other` is the form a language always has for "more", so it
stands in for a category a translation lacks: Italian without its `many` reads
"1.000.000 messaggi", not "messaggio". A translation's words are a unit: a
key's forms come whole from the first of the language, each shorter code and
the default that has any of the key's words, plain or form, so a translation never
borrows another level's forms beside its own value. Filipino, whose nouns do
not change with the count, writes `value-fil=file` alone and reads "4 file",
where the default's `other` would read "4 files", in English; Maltese leaves
out `#other`, its plain word. A key with no words in the language takes a
shorter code's, or the default's, forms included, branded under `Debug` as values
are. The unit is the forms': a translation that writes forms and no plain value
reads its plain value from the level below, branded, like any missing word, so
its count of 1 shows what is missing rather than a form in its place. A language with one category, such as Japanese, speaks only its plain
value, its own or the one it falls back to. `Words.FormKey(provider, language,
key, form)` names the entry a count in a form reads, for a tool that shows it:
the editor's hints and previews.

Under `Debug`, a count that reads another category's text is marked 🎲, so a
translator sees that Russian's `few` is missing where its `other` stands in:
"🎲коробки". The mark goes on each key with forms in any language, a plain
`[solo]` counted being no plural key, and on the text the count reads, the
`other` form or the plain value, ahead of any brand that text carries
("🎲🕮…"). The plain value is the `one` form, so a count of 1 is never marked;
an optional category reading its stand-in is no miss (below), though a
stand-in category that is missing reads marked, as it does counted itself
(Maltese `two` reads `few`'s mark); a language with one category speaks its plain value
alone; and a key borrowed whole from a default that does not speak the
language is marked 📚 alone, since every form of it is missing. `other` is
every language's, though in some only a fraction reaches it, so a Russian
1.5 reading the plain value for a missing `other` is marked too. `Flatten` adds
each marked text as the category's own entry, so the count indexer, the
selector and `FormKey` find it without knowing `Debug` is on.

**Optional categories.** Some categories usually read like another, so a
translation may leave them out. `PluralRules.Optional(language)` names them,
each with the category a missing one reads. Maltese `two` reads `few`, since
only a handful of its words keep a dual, most of them time (*jumejn*,
*sentejn*), its `many`, 11 to 19, reads `other`, and its `other`, 20 up,
reads `one`, the plain value: from 11 up a Maltese count takes the singular.
`other` reads nothing but the plain value, where every form ends up anyway.
Hebrew `two` reads `other`, its dual kept by time words too. The exact
millions of French, Italian, Spanish, Portuguese and Catalan, of Ladin,
Sicilian and Venetian, which share the rule, and of Breton, whose `many` is
the same, read `other`: the difference is a "de" or a "di". The table is Words'
own judgement, not CLDR's, kept beside its rules. A translator still writes an
optional form where a word needs one, `value-mt#two=Kelmtejn`, and it reads as
any form does. The editor counts only the categories that are not optional as
missing words. Russian's `other`, which takes fractions and reads like its
`few`, joins when fractions do.

**The selector.** A third reference beside `{$constant}` and `{>key}`, with the
same mark as the forms: `{0#word}` names a parameter and a key. The parameter is
not printed; its value selects, under the dictionary's language, which of
`word`'s forms is spliced in. The count prints wherever the author puts `{0}`,
so `value={0} {0#word}` reads "1 Word" and "2 Words"; one parameter may select
several words; a named parameter selects the same way, `{Count#word}`; `{0#.n}`
is relative to the block as `{>.sub}` is; and a missing key renders `#word#` as
ever. A selector is a reference, and the circular cut applies: a key does not
select among its own forms. A sentence that changes shape as a whole keeps its
forms in a sub-key and selects there, or is read whole through the count indexer
below. A numbered selector past the arguments, a name no member answers, or a
name in a positional call, warns (`WORDS:FIELD`) and picks `other`, as a format
item with nothing to read shows marked, `#{3}#`; `null`, a bound value not there yet, picks `other` quietly;
any other value that is no number picks `other` and warns (`WORDS:COUNT`).

**Where it resolves.** The selector resolves in the `Format` family, which holds
the arguments — `Format`, `FormatByName`, `FormatParams`, `ConvertValue`,
`FormatKnown`, and the `IWords` overloads of `RenderKey` and `RenderText` given
arguments — in the pass that fills the format items: each `{n#key}` is replaced
by the form its argument selects, rendered, so a form may itself carry a
`{>key}` or a `{0}`, and selected through in turn, so a form may select too.

References and selectors expand in one pass over the key's words, each against
the key whose text it was written in. A referenced key's own `{>.sub}` and
`{0#.n}` are that key's, and relatives chain: under `[a]`, `{>.b}` reads `a.b`,
whose `{>.c}` reads `a.b.c`. A form's text is its key's, so `word#other`'s
`{>.sub}` is `word.sub`, whether a selector, the count indexer, a
`{>word#other}` or a lookup of `word#other` itself reached it. What a reference
brings in is never scanned again.
One recursion path runs through it all: a reference or a selector is circular
when any of its key's words are being rendered, plain or a form.
So a key that selects its own forms renders the circular mark wherever it is
referred to, and so does a form that refers to its key's plain value
(`value#other={>item}s`; *A form by name*). `RenderText`'s text is the caller's, not its base
key's words: the base key anchors its relatives and nothing else, so the text
may refer to that key or select among its forms, given arguments or not. A dot
after the base key is not doubled: `menu.` anchors `{>.open}` as `menu` does.

The pass reads each brace once (*One pass for every brace*), so an escaped brace
is one brace, formatted or not: `{{0#word}` is a brace and text, no selector, and
`{{0}` shows `{0}` wherever it goes, a referenced key's too. The `Format` family
renders the key from `Provider`, as `RenderKey` does; an `IWords` of one's own
whose indexer dresses words up is read through only for a key its provider lacks.
What it answers is rendered already, so only its selectors and format items are
left, each resolved against that key, and a `{{` in it is one brace, as in a value.
That key is being rendered, as it would be from the provider, so a selector of its
own forms renders the circular mark there too.

On the named path `{0}` is the object itself, as `PreFormatByName` slots it, so a
converter's bound count selects with `{0#word}`. A dictionary given as the value
supplies its values by name, never its own members, so `{Count}` reads the
entry and not the dictionary's `Count`. That is any dictionary by a `string`
key, of any value type: an `IDictionary`, or an `IReadOnlyDictionary<string, T>`
or `IDictionary<string, T>` of one's own that is nothing else. A tool holding samples by name
selects as an app would. A bare `null` fills every name with nothing. The
template overloads with an `IReadOnlyDictionary` parameter (`Words.FormatByName`, `Words.PreFormatByName`) stay for callers built
against it, hidden from completion; they take a `null` too, and read exactly
as the `object` overloads do, so whichever one a call binds to doesn't matter.

The indexer leaves a selector in place — it has no argument to select with — so
a plural template reached through `Words.Known[key]` and the caller's own
`string.Format` throws, which is the right signal: that template wanted
`Words.Format`. The provider-level `RenderKey` leaves it too: a provider has no
language to select in.

**The count indexer.** A caller holding a key and a number needs neither
`Format` nor a selector: `Words.Known[key, n]` is the lookup with a count, and
returns the key's own form for `n`, rendered as any value is —
`Words.Known["word", 1]` is "Word", `Words.Known["word", 2]` is "Words". It takes
a `decimal`, which every integer converts to (a `double` needs a cast). It is a
member of `IWords` with a default implementation, and so is `IWords.Language`,
the code whose rules pick, which goes by `IWords.UICulture`'s name: a
dictionary of one's own speaks the thread's UI culture, and needs nothing.
`CulturedWords` keeps the code it was built for, since .NET turns a code it
does not know into the invariant culture, which counts as English: Cebuano,
Ladin and the legacy `iw` and `tl` are among the table's languages it does not
know, and they still count by their own rules.

**Readers.** The pair grammar admits `#form` after the language, and the form
travels with the field type, lowercased (`value#other`), so a consumer that
knows `value` learns `value#other` the same way: Core digests it, the
authoring side round-trips it, and a runtime that knows no forms skips every
`#` line and loads the plain values. Wordsmith shows the forms one at a time
(the editor spec's *Plural forms*), and the samples on their Format
parameters page.

**Tests.** A headless test digests a file with English, Russian, French and
Japanese, formats a counted key at 1, 2, 5, 11, 21, 22, 25 and 101 under English
and Russian, and reads the expected forms. A category without a form falls to
`other`, then to the plain value; a translation's own words keep the default's
forms out, as a shorter code's keep them out of a longer one, and a key with no words
in the language takes the default's, branded; under `Debug` a count reading
another category's text is marked 🎲, Maltese `two` through its missing `few`
too, and a Russian fraction's missing `other`, through a regional fallback as
well, but not at 1, nor an optional category whose stand-in is there, nor a
one-category language, nor a key borrowed whole from a default that does not
speak the language, while a default that speaks it is marked like a
translation; a missing optional form reads
the one it stands for, and a written one reads as any; Japanese reads only its
plain value; a named selector picks the same
form as a numbered one; a key selecting its own forms renders the circular mark;
forms refer, format and select in turn, and a `{{` is one brace; every formatting
path selects; the indexer returns the template with the selector intact, and the
count indexer returns the key's own form for the count. The table's spot checks
follow current CLDR, and each rule's categories are what whole numbers reach;
an optional category, and the one it reads, are both its language's.
The parser lowercases a form, continues it and warns about forms that are none.
Where things resolve: a form's relative
reference, chained twice, through a selector, the count indexer, a
`{>word#other}` and a lookup of the form itself; a referenced key's selector
picks from its own sub-key; a key referring to one that selects its own forms
renders the circular mark, as a form that refers to its plain value does; an
escaped selector is none; `RenderText` given arguments may refer to its base key
and select its forms, and a base key with a dot after it is the same base. `FormatByName` fills a `null` with nothing on every path
and reads a dictionary, of any value type and one's own too, by its values; `RenderKey` with
arguments reads the provider as it does without; a template an `IWords` of
one's own answers still selects, its `{{` one brace, and selecting
its own forms renders the circular mark, by number and by name; every number
type counts, a float's fraction is `other`, and a double's sixteenth digit
picks; the runtime's
default language is trimmed and cased; `blo`, `cv`, `kok` and `sgs` count by
CLDR 48; the tables refuse to be changed; `CulturedWords`' indexers are
`[Localized]`.

---

## Describe without the type

`Describe` reads an enum member's name, number, key (`[Words]`) and attribute
text, looks up the words beside the key, and assembles what the format's
letters ask for. Wordsmith, which has the keys and never the type, describes
through the same engine (the editor spec's *Parameters*, Types).

**The seam.** `IDescribable` is what the engine reads: `Name`, `Number`, the
number as text so any integer type's value fits, `Key`, and `Text(slot)`, the
text an attribute gave a slot, by the slot's letter (Slots, below).
`Describe(this IDescribable, format, words)` is the engine, and it looks up
only the keys its letters ask for, each once: `G` the key alone, `T` the key's
`.tooltip`, and so on. `Describe(this Enum, …)` takes the member's describable
from `Describable.Of(value, words)`, built once per member by the dictionary's
registry and kept per type (Frozen at Digest, below), and runs the same
engine. A value's member is its first name that is not obsolete, as
`Enum.GetNames` orders them, so an old name kept for compatibility never
stands in for the new one. The cache holds what the type says and never the
words, so a language switched live reads afresh.

**Without an enum.** `Describable.OfKey(key)` describes a key with no type
behind it: its name the last segment, no number and no attribute text, so the
letters read the key's `.tooltip` and kin as they would for a real member.
Wordsmith's `enum(prefix)` input builds one per key under the prefix.

**Flags.** A `[Flags]` combination is no member. `Describe` on one reads the
joined names, and for `D` the whole number.
`Describable.Members(value, words)` gives the members `Enum.ToString` names for it,
which settles overlapping values the way .NET does, each one's describable
from the cache, and `Describe` on that list gives one text per member. Both
frameworks' flags converters stand on the pair and keep their options:
leaving out `None`, the delimiter, a list or one string.

**Slots.** A slot is a format letter, the suffix it reads beside the key, and
the attribute text it falls back to where the key has none. The canon: `G`,
the key's own words, then the general text an attribute gives, then the
description, then the name (`N`: the key's words, then the name); `d`,
`.desc`, then `[Description]`; `S`, `.sub`, then `[Tooltip]`; `T`,
`.tooltip`, then `[Tooltip]`; and `s` the name and `D` the number, which read
no key. One letter a slot: `D` reads as Enum's own `D` does, so a template,
which hands an enum over (*Describe in a template*), cannot mean two things
by it. `i` and `n` are no slots (`n` would look like the lower case of `N`,
the strict name), and read as stray letters (below). `G` is the general text
because IFormattable's general format is.
`DescribeSlot`, a `byte` enum, names the canon by its letters,
`DescribeSlot.Tooltip = (byte)'T'`, cast to `char` where a slot is asked for,
so `(char)DescribeSlot.Tooltip` and `'T'` are one slot. Any other letter or
digit is an app's own, once it is on `[Words]` and keeps more
beside each member: `describe.Slot('H', ".hint")` (The registry, below) makes
`H` read `key.hint`, and the registry can point an attribute at it as at any slot. A
letter that is a slot already, built in or added, is refused, and so is a
suffix that is not a dot and one segment of a key's name.

`.unit` is no slot of the canon: a suffix to another value is one app's
need, not every enum's, and one line adds it, `describe.Slot('U', ".unit")`. The samples' `LoadShared` adds it on the builder
it loads their words into, and their Enums page shows each brew's unit, a slot
of one's own on show.

**A letter no slot answers** reads as `G`, marked `#!X#`, and warns
`WORDS:SLOT` with the letter, so a typo in a format, or an app reading `U`
without adding it, leaves something to search the gripes and the docs for. Quoted text, `''`
being a quote, and anything that is no letter or digit are written as they
are. The release that brings this says so in its notes: `U` is no longer
built in, `D` reads the number where it read the description, `i` and `n`
are retired, and a stray letter, `i` and `n` among them, shows.

**The registry.** What fills a slot is registered, not searched for: the
registry maps an attribute type to what it gives, the key or a slot's text,
and how its text is read. An app registers on the builder,
`WordsBuilder.ConfigureDescribe(describe => …)`, whose callback is handed an
`IDescribeBuilder`: `Fill`, `FillKey`, `Keys` and `Slot` each register and
return it for the next. The registry starts with `[Words]` for the key,
`[Description]` for `d` and `[Tooltip]` for `S` and `T`. Building a member's
describable asks its field for its attributes once and reads each as the
nearest registered type of its lineage, and that alone: its own type where it
is registered, its nearest registered base where it is not. An unregistered
subclass reads as its base (a translated `[Description]` is common). A registered one is read as itself, its own
properties and all, and never as its base, whose reading may not fit it: a
subclass may hold something else in its base's property, as another system's
key in `[Description]`'s text, which would otherwise show as the description;
so registered for one slot, it gives that slot alone. An
attribute the registry does not know is passed over, never even made, its type
read off the metadata, so one that throws as it is made breaks no describe of
its enum; and one it knows is never probed for on a member that lacks it. An app registers an attribute
it already has, `describe.Fill<HintAttribute>('T', hint => hint.Text)`, so
`Describe` reads it while moving to `[Words]` is not an option yet, and its
enums are not touched at all. `Fill` takes `G`, `d`, `S`, `T` or a slot the
app added; the name and the number read no attribute. An attribute that
names the key is registered with `FillKey`, so an app moving from another
system keeps its attributes as they are and redeclares their keys, mapped onto
its words where they differ
(`FillKey<ResourceAttribute>(resource => "legacy." + resource.Name)`). Words
reads its three only by default, since only the app knows what its attributes
hold: the app's first registration of `[Words]`, `[Description]` or
`[Tooltip]` replaces Words' reading of it, and its later ones add to its own,
so a `[Description]` that held a key all along is
`FillKey<DescriptionAttribute>(description => description.Description)`, read
as the key and never as text. Where two attributes give the
same thing, the one registered first wins, so a member's `[Words]` beats an
app's own key, and `[Tooltip]` an app's own tooltip.

An enum type can instead key its members itself, so it needs no attribute at
all: by a prefix, `describe.Keys<Brew>("enums.brew")`, each member's key
the prefix and its name; or by a function, for an enum one does not own or
whose keys do not follow its names,
`describe.Keys<HttpStatusCode>(code => $"http.{(int)code}")`, a `null`
leaving a member keyless. The function is asked once per member, when the
type is first described, however many threads first describe it together; a
first describe that threw keeps nothing, so the next tries again. A member's
own key still wins, and a type has one way to key its members, the latest
given. `[Tooltip]` is obsolete, kept for the code that uses it: an app with
an attribute of its own registers that instead.

**Frozen at Digest.** The registry is the dictionary's, not the process's.
`ConfigureDescribe` runs its callback at once, adding to what the builder's
earlier calls registered; a registration the callback has refused leaves the
builder as it was, and what the callback was handed refuses any more once it
returns. `ToWords` and `Digest` freeze the registry as it stands into the
`IWords` they make, as `IWords.DescribeRegistry`, and nothing registers into
it after: a later `ConfigureDescribe` reads in the dictionaries made after it,
a live switch's among them, since `SwitchLanguage` digests from the builder
`Live()` keeps. `Describe` reads the registry of the words it describes with,
`Words.Known`'s unless it is handed others, as `Format` takes a format
provider, and reads the dictionary once, so a description under way never
sees a slot registered meanwhile, and two dictionaries side by side each
describe by their own registrations alone. A dictionary that does not say,
`EchoWords` or an app's own, reads by Words' registrations alone, and one
wrapping another passes the inner one's `DescribeRegistry` on. The members a
registry builds are its own, kept for every dictionary that carries it, so a
live switch keeps them, and a type is built once however many threads first
describe it together.

**Tests.** Every built-in letter reads as *Slots* gives it, quoting and punctuation
included, for a `[Words]` member, a `[Description]` one and a bare one; one
sharing its value with an obsolete name reads its first name that is not
obsolete, `s` and an untranslated `N` too; `G` looks up the key alone and `T`
its `.tooltip` alone, each once, and `s` and `D` none; `D` reads the number
as Enum's `D` does, and `i` and `n` as stray letters; a member is read once
however often it is described, by every dictionary of one registry; a
registered attribute fills its slot, one
attribute can fill two, an unregistered one is passed over, unmade, so one that
throws as it is made breaks nothing, and the first registered wins; a subclass of `[Words]`, `[Description]` or `[Tooltip]` reads
as its base, an override included, and a registered subclass as itself alone,
though its base came first; another system's key held in `[Description]`'s
text, registered with `FillKey` and mapped, reads that key's words and never
shows as a description; a plain `[Description]` holding a key, registered with
`FillKey`, reads as the key alone, the app's next registration adding to it,
while another builder reads Words' own; `[Words]` beats an app's own key,
which beats a key prefix;
a function keys an enum one does not own member by member, once each, a
`null` leaving a member its name, and the latest for a type stands; four
first describes at once ask it once a member, and a first describe it threw
on reads afresh the next time;
a slot of one's own reads its suffix, then its attribute; a letter taken, no
letter and a bad suffix are refused; a letter no slot answers reads as `G`
marked, and warns; the samples' `U` reads a brew's unit; a combination's
members are those .NET names, an overlap and an undefined value among them,
while `Describe` on the combination reads its joined names; a registration after a
dictionary reads in the next one alone, two dictionaries side by side each
describe by their own registrations, `Describe` without words reads
`Known`'s and a live switch keeps its registry, a dictionary that does not
say reads Words' own, a refused callback leaves the builder as it was, and
what a callback was handed refuses once it returns; the cache holds no
words, so another language reads its own; and a describable built from a
key alone reads its slots.

## Describe in a template

The `Format` family describes an enum or an `IDescribable` argument where
string.Format prints the argument, its format Describe's letters, read in the
dictionary the template came from, the enum as that dictionary's registry
reads it (`Describable.Of`). It describes as a custom formatter, the
describer, and never converts the argument. Each item is offered first to the
app's own `ICustomFormatter`, where the provider it passed has one, which is
handed the enum itself, as string.Format would hand it; where there is none,
or it returns `null` as string.Format lets it, to the describer, which
describes an enum or an `IDescribable` and formats anything else as
string.Format would: its `IFormattable` with the spec and the culture, else its
`ToString()`, `null` printing nothing, and so does a `ToString()` that gives
`null`. So `{0}` is the general text, the key's
words in the template's language, `{0:T}` the tooltip and `{0:D}` the
number, and a template reads an enum as the converters do. This holds for
`Format`, `FormatByName`, `FormatParams` and their `Known` shorthands, so
for `WordsInline` and the converters, and for `RenderKey` and `RenderText`
with arguments; the raw-template `FormatByName` and the provider overloads
have no dictionary, and describe in `Known`. A selector reads its argument
before it is described, so a count stays a count; an enum is none.
Wordsmith's `enum` input sends the describable it builds off the
key, so its previews read a template's letters as an app's would (the
editor spec's *Parameters*).

**Outside a template.** The describer is public as `Words.ToDescribe`, an
`IFormatProvider` that describes in `Words.Known` as it stands when it
formats, formats every other argument by the current culture, and answers a
request for the culture's own formats, numbers and dates, with the current
culture's. So `string.Format(Words.ToDescribe, "{0}: {0:T}", brew)` reads as
`Format` would, and so does `string.Create(Words.ToDescribe, $"{brew:T}")`,
an interpolated string asking a provider's custom formatter too. The
describer formats every argument itself, never declining one: string.Format
falls through a custom formatter's `null`, but an interpolated string prints
nothing for it. A
`PreFormatByName` caller hands it to string.Format to describe as
`FormatByName` does. An app's own formatter that formats every `IFormattable`
itself takes an enum too, and `{0:T}` reaches Enum's own `ToString`, which
rejects it, so the item is marked; such a formatter returns `null` for an
`Enum` and an `IDescribable`, and they are described.

The letters are Describe's, not Enum's. `{0}` prints the member's words, or
its `[Description]`, then its name. `D` is the number to both. `d`, the decimal
to Enum, is the description, empty where there is none. Enum's `X` and
`F`, in either case, and `g` are no slot's, and read as stray letters, the
general text marked `#!X#` with a `WORDS:SLOT` warning. A `[Flags]`
combination reads as `Describable.Of` reads it, its own name and number. A
template wanting Enum's hex is handed the number. There is no opting out:
an app that wants Enum's own text passes `ToString()`.

**Tests.** `{0}`, `{0:T}` and `{0:D}` read a `[Words]` member's words,
tooltip and number; a `[Description]` member prints its description and a
combination its name; `FormatByName` and `FormatParams` describe a named
enum, and `RenderText` with arguments a positional one; a dictionary in
another language describes in its words, and a describable built from a key
alone formats as an enum does; the raw template describes what needs no
words; one of Enum's letters that is no slot is stray, and warns; a
provider's custom formatter is handed an enum argument as it is, and one
returning `null` leaves it described; `Words.ToDescribe` describes in
string.Format and in an interpolated string as `Format` does, in `Known` as it
stands, and formats a number by the current culture; an interpolated string
through it mixing an enum, a number with a spec and an alignment, a date, a
string and a `null` reads as string.Format through it, and as `Format`. The samples' Enums page
formats the picked brew into a template, and describes it in code through
`Words.ToDescribe`, again on a language switch.

## One pass for every brace

One parser reads a value once, in the order it was written, into its pieces, and
everything that reads a value, the runtime and the authoring tools alike, reads
those. Words fills its format items itself: no regular expression and no
string.Format reads a value.
- **The pieces.** `WordsTemplate.Parse(value)`, public in Core, returns the value's
  `WordsPiece`s in order, each with its place in the value, a start and a length,
  as records nested in `WordsPiece` to match on:
  - `Text`, shown as it stands, an escaped brace collapsed into it;
  - `Reference`, `{>key}`, and `Constant`, `{$name}`;
  - `Selector`, `{0#word}` or `{Count#word}`;
  - `Item`, a format item, `{0}` or `{Name}`, with its alignment, `,5` or `,-5`, and
    its spec, `:N2`. A number and its spec read as string.Format reads them, `{01}`
    being `{1}`, and an index or an alignment as far as it reads one, under ten
    million, any zeros before it aside; a name as `FormatByName` reads it, spaces
    around it and its spec trimmed, and a name takes an alignment too;
  - `Malformed`, a brace that opens none of them: `{0:{>fmt}}`, `{0,x}`, `{}`, a `{`
    never closed. It runs through the brace that closes it, which is looked for within
    256 characters: a brace group is short, so past that the brace stands alone, as one
    that nothing closes does, and what follows it reads on. A value full of such braces
    is so read in one pass, where each used to be followed to the value's end.

  `WordsTemplate.ParseFormat(text)` reads a format string, which refers to nothing:
  a `{>key}` or a `{$name}` there is malformed. It reads the template `FormatByName`
  is handed raw, and what an `IWords` of one's own answers.
- **Escapes.** `{{` is one `{`, formatted or not, and a `}` that closes nothing is
  always itself, so only a brace that would open something is escaped: a code span
  showing a template, or JSON, escapes its `{`s and nothing else. `{{0}}` reads
  `{0}}`, where string.Format's habit wanted `{0}`. Rendering collapses nothing else:
  a file's escapes are its reader's, and each collapses once.
- **Rendering** walks the pieces. Text goes as it stands. A reference's words are
  rendered in turn, against their own key, as pieces of their own, never re-read
  with the text around them, so a `{0}` written there is still filled by the outer
  call, as *Where it resolves* says. A constant's value is text, and adds no format
  item. Given arguments, a selector is the form its count picks, rendered in turn;
  with none, as the indexer reads a value, a selector and a format item stay as
  written.
- **Filling.** The `Format` family fills each item itself, as string.Format does:
  the argument by number, or on the named path by name, in the same pass; the
  provider's `ICustomFormatter` first, then the describer, which describes an enum
  or an `IDescribable` in the dictionary, the spec being Describe's letters
  (*Describe in a template*), and formats anything else by its `IFormattable` with
  the spec, else its `ToString()`, `null` printing nothing, as does a
  `ToString()` giving `null`; padded to the alignment. An item that cannot be filled collapses to its argument,
  marked, `#{3}#` or `#{Name}#`, its alignment and spec dropped, and warns: the
  braces keep it from reading as a missing key's `#key#`. That is a number past the
  arguments, a name in a positional call or one no member answers (`WORDS:FIELD`),
  a member being a public field or a property with a public getter and no index,
  so `{Chars}` on a string is none,
  and a spec its argument rejects, `{0:Q}` for a count (`WORDS:FORMAT`). A selector
  past the arguments picks `other` and warns, as a name no member answers does.
  `RenderKey` and `RenderText` given arguments fill the same way, and the
  provider-level ones, with no language, leave a selector as written.
- **Malformed** pieces show as written and warn `WORDS:FORMAT`, formatted or not, so
  nothing a value says makes `Format` throw. They are caught where words are
  written, by one rule, `ParameterUse.Malformed`: the authoring reader gripes on
  load, naming the key and the field (``k: value-it holds `{`, a brace that opens
  nothing…``); Wordsmith badges the value as it badges a mismatch, the default's in
  every language (the editor spec's *Parameters*, Translation check), its preview's
  gripes name it, and it saves the value, since a file it loaded must save; the
  command line's `set` refuses to write one, exit 2; and a translation answer that
  holds one is flagged. A constant's words are text, and hold none.
- **An `IWords` of one's own.** For a key its provider lacks, what its indexer
  answers is rendered already, so it is read with `ParseFormat`: its braces,
  selectors and items read as a value's, and a selector reaching back to the key is
  cut.
- **`PreFormatByName`** stays, for callers who fill with string.Format themselves.
  It reads the template with `ParseFormat` and writes it back numbered, each brace
  escaped as string.Format wants. A spec its argument rejects goes through as
  written, since nothing is formatted yet: `{Name:Q}` on a count becomes `{1:Q}`,
  which string.Format then throws on, where `FormatByName` marks it.
- **Authoring.** The parameter finder (`ParameterUse`'s `Tokens`, `Items` and its
  walk, and `IsName`), the translation check and the editor's followers
  (`TreeViewModel`'s) read the same pieces, so they agree with the runtime by
  construction, and so do the samples' source cards. A constant brings in no
  parameter.

**Why.** One parser over the braces, read once:
- *One escape.* A brace is escaped once, `{{`, whether the code formats the
  value or not. Whoever writes a value should not have to know which, and a
  translator cannot.
- *No format injection.* A spec is read before anything renders, so no
  `{>key}` or `{$constant}`, nor a translation of one, rewrites how a parameter
  formats, and the parameter finder sees every item the runtime fills.
- *A file's escapes are its reader's.* The ini reader collapses `\\`, `__` and
  `''`, and rendering collapses nothing more, so `\\server` renders as written.

Filling each item itself lets one that cannot be filled be marked alone,
rather than taking the whole value with it.

**Tests.** The parser: each piece and its place, `{{`, a `}` always itself, numbers as
string.Format reads them, names with spaces and alignments, and every malformed
shape, `{0:{>fmt}}` and `{0:N{>digits}}` among them, with `ParseFormat`'s references
malformed. The runtime: `{{0}` shows `{0}`, formatted or not; a reference in a spec,
or a constant holding `N2}{1`, adds no item, the reference warning; a reference's
`{0}` is filled by the outer call and a constant's is not; a form's items fill as
the plain value's; an `IWords` of one's own answering `{{` shows a brace and its
selectors still pick; an item with nothing to read is marked, its alignment and spec
dropped, and a selector past the arguments picks `other`, each warning;
`PreFormatByName`'s output formats through string.Format; and a template
with no Words syntax formats as string.Format formats it, character for character,
across alignments, specs, cultures, a custom formatter and nulls, while an enum is
described, after a custom formatter has declined it; a format its argument rejects is marked. Authoring: the finder
reads an item spanning a reference as malformed, a constant brings in no parameter,
and the translation check reads items as the runtime does; a malformed brace is
found value by value, each once, and gripes on load naming the key and the field, a
constant's holding none; Wordsmith badges it, the default's in every language,
names it in the preview's gripes and saves it as written; `set` refuses it and
leaves the file, an escaped brace and a constant written; and an answer holding one
is flagged.

## Markdown into a TextBlock of one's own

A string that is markdown already, built by the app rather than looked up by a
key, goes into a `TextBlock` of the app's own through an attached property on
WPF and Avalonia alike, `Markdown.Text`:
`<TextBlock TextWrapping="Wrap" l:Markdown.Text="{Binding Page}"/>`. The
markdown, rendered by `MarkdownParser.Default` as `WordsInline` renders it,
fills that `TextBlock`'s own inlines, so it keeps its wrapping, trimming, font
and style, and a link in it navigates as any rendered link does. A new value
renders again; null or empty leaves it empty; one the parser throws on is
told to `Words.Logger` (`MD:TEXT`) and shown as written, so the `TextBlock`
always shows the value it holds. It renders what it is given:
words that follow a live language switch come from `WordsInline`, whose key
tells a switch it is due, or from a binding that builds the markdown from
`Words.Known` and updates on the switch. `MarkdownConverter` stays for a
target of its own; the `TextBlock` it makes wraps, since the binding has no
way to say so. The samples' markdown playground and Wordsmith's help bubbles
use `Markdown.Text`; Wordsmith's `MarkdownPreview` is the preview panes'
alone, for a project's image rules.

**Tests.** On each framework, and on Avalonia 11 and 12: a `TextBlock` given
`Markdown.Text` holds the rendered inlines, bold and a link among them, and
keeps the `TextWrapping` it was given; a new value renders again, and null
empties it; one the parser throws on is told and shown as written; a link in it navigates through the global handler, clicked on
Avalonia; markup sets it by the words namespace. The converter's own
`TextBlock` wraps. In Wordsmith, the bubble measures the page it opens with
(`TheBubbleMeasuresThePageItOpensWith`) on `Markdown.Text`.

## A library written in another language

*Planned, not built.*

A library's defaults are written in its own language, and its host's may be
written in another: a German library under an English app. The runtime has
one default's language, the last file's declaration (*The default's
language*), so it cannot tell the two apart. In English, either the library's
German defaults read unbranded, as if they spoke English, or the library's
declaration replaces the host's and the host's own English defaults are
branded 📚 where they speak. Wordsmith checks each file against its own
declaration, and flags a library only for a language a host lists, not for
the one the host's default is written in. Undecided: whether each file's
default keeps its own language at runtime, so a fallback is branded where
the languages differ, and whether Wordsmith flags a library written in
another language than its host's default.

## FormatByName's dictionary overloads

*Planned, not built.*

The template overloads with an `IReadOnlyDictionary` parameter stay, hidden from completion (`[EditorBrowsable(Never)]`), and read as the
`object` overloads do (*Plural forms*). The goal is to steer callers to the
`object` overload and warn anyone who reaches a dictionary one, and neither
attribute does that alone. `[Obsolete]` warns on every call that binds there, a
dictionary's or a bare `null`'s, though the `object` overload would read it the
same. `OverloadResolutionPriority(-1)`, which would send those calls to the
`object` overload, makes `Words.FormatByName(null, template, dict)` ambiguous
from C# 13, needs C# 13 for Core's net8.0 build, and is ignored by a C# 12
caller. Nothing breaks today, so it waits for a way that warns only the calls
it should.

## Avalonia 12

Words for Avalonia ships as two packages: `PatTech.Localization.Avalonia` takes
Avalonia `[11.0, 12.0)`, and `PatTech.Localization.Avalonia12` takes `[12.0,
13.0)`. An app references one or the other.

**One source, built twice.** `Localization-Ava12` compiles `Localization-Ava`'s
sources and its `Converters.axaml` against Avalonia 12.0, as the other builds
against 11.0, under an `AVALONIA12` symbol. Both keep the assembly name
`PatTech.Localization.Avalonia`, its namespaces and the
`https://github.com/pzahra/words` XAML namespace, so moving an app between them
is a package swap and nothing else. They ship at one `ApiVersion`, with Core and
WPF: an `api/` tag packs both, the readme says which to take, and the agent
skill names both.

**What differs.**
- Avalonia 12 removes `IBinding` for `BindingBase`. The extension's bound key
  and `WordsInline.Args` take a `BindingBase` in the 12 build, so `Args`'
  element type is the one difference in the public surface.
- `Converter`, `ConverterParameter`, `ConverterCulture`, `Mode` and
  `StringFormat` are not on Avalonia 12's `BindingBase`: `ReflectionBinding`,
  `CompiledBinding` and `MultiBinding` each declare their own, and
  `TemplateBinding` its own but `StringFormat`. Under `{l:Words}`, the 12 build
  wraps a reflection binding (`Binding` is one) and a compiled binding, each by
  its own members, and hands any other on as it is. It reads `ConverterCulture`
  directly, where 11 reflects for it.
- The 12 build's `WordsInline` posts to its own `Dispatcher`; 11 posts to
  `Dispatcher.UIThread`.

Avalonia 12 compiles a XAML `{Binding}` by default, so an app writing
`{l:Words {Binding Status}}` gives the view an `x:DataType`, as any compiled
binding asks, or writes `{ReflectionBinding}`. The readme says so.

`Sample-Ava` runs on Avalonia 12, on the 12 package. When Avalonia 11 support
is dropped, `PatTech.Localization.Avalonia` is deprecated on NuGet, pointing at
the newest `.AvaloniaNN`, and gets no further release.

**Tests.** The Avalonia tests are `Localization-Ava.Tests` (xUnit 2, Avalonia
11), and `Localization-Ava12.Tests` compiles the same files (xUnit 3, Avalonia
12, under `AVALONIA12`), each a step of CI's; the helpers they share with the
WPF and Core tests are linked from `Localization-Tests`. A test that makes a
control runs on Avalonia's thread. Each package passes them on its own major:
`{l:Words}` over a reflection and a compiled binding, converted and not, live
and not; `WordsInline` with bound arguments; the converters, images and links.
The 12 package's assembly answers the same XAML namespace, and `Sample-Ava` runs
on it.

## One trigger per thread

Each thread has its own `TriggerWords` (*Live language switching*).
`TriggerWords.Instance` is the calling thread's, made when first asked for, and
`TriggerWords.Watch()` registers that one and returns it. A swap pulses each
registered trigger on the synchronization context its thread had when it
registered, and one whose thread had none where the swap is made.

So no thread's call moves another's trigger. A WPF app's second UI thread, a
splash screen or a tool window on its own Dispatcher, registers its own, and
when that thread ends, the pulse posted to it is lost with it while the main
window's bindings go on hearing theirs. A pool thread's `Watch()` gets a
trigger of its own too.

The key is the thread and not the context, because WPF hands a thread a new
context object for each dispatcher operation: by context, one window's
bindings would listen to as many triggers as the operations that built them.

Take the trigger from `Watch()` on the thread whose bindings listen. `Instance`
read on one thread and `Watch()` called on another are two triggers, and the first
never pulses; nor does one read from `Instance` that nothing registered. A trigger
registered before its thread had a context, a WPF window built before
`Dispatcher.Run()`, takes the context up at the thread's next `Watch()`, which each
later `{l:Words}` makes.

A binding wrapped in `{l:Words}` inside a WPF template is built once for the
template, so every element the template makes listens to the trigger of the
thread that first used it; WPF carries a property change across threads, so
they follow for as long as that thread lives.

**Tests.** Three threads, two with a context and one without, each get a
trigger of their own, the same from `Instance` as from `Watch()`, and one swap
pulses each once, the two posted to their own contexts. A thread that
registers later under a context whose posts go nowhere takes nothing from the
first: the first is still pulsed, on its context. On WPF, two threads each
running a Dispatcher, one of them registered first before its loop ran, are each
pulsed on their own thread by a switch from a third; and a key both bind still
switches on the first when the second, which read it last, has ended.

## What an agent meets

A coding agent that adds Words to a project, or works in one that has it, is told once
what else there is: the skill, the `words` command line, and the analyzer's optional
naming rule. Nothing runs when a package is added, so the first build is where the
package speaks.

**The targets file.** The package carries `SKILL.md` and a targets file, in `build/` and
`buildTransitive/`, so every project that references Core, directly, through another
package or through a project reference, runs it.

**The notice.** While `WordsAgentSkill` is set neither way, a build prints, once a
repository, at high importance:

```
Words: coding agents working in this repository have a skill, a command line and a naming rule to set up.
  1. Skill: add <WordsAgentSkill>true</WordsAgentSkill> to Directory.Build.props; the next build installs it. It can be read now at <the package's path>\skills\pattech-words\SKILL.md
  2. Command line: `words` edits words files. If it is not on the PATH, ask your user to install it from https://github.com/pzahra/words/releases
  3. Naming rule: add `dotnet_diagnostic.PTL004.severity = warning` to the one .globalconfig at the repository's root.
  To silence this: <WordsAgentSkill>false</WordsAgentSkill>.
```

It gives the skill's path in the
package, which any agent can read at once, whatever folder it keeps skills in. The
command line is a download an agent cannot make alone, so the line is worded as
something to ask for. The naming rule's line says one file at the root because two
global files that set the same key cancel each other, and the rule is then off. A value
that says neither, `enable` or `1`, keeps the notice, whose last line then says so in
place of how to silence it, and each build the notice does not speak at says so on a line
of its own until it says `true` or `false`; spaces around a value are not part of it.

**Once a repository, and before the compile.** The repository is the one the skill lands
in (below). A project that has not built since its last clean, which leaves a mark under
its `obj`, asks for the next showing: a folder, under the temporary folder and a name
made from the repository's root, named by how many showings there have been. The project
that makes the folder prints the notice. The ones building beside it ask for the same
folder and find it made, and the ones after find a showing in the last ten minutes, so
the projects of one build, or of one rebuild, each cleaned in its turn, do not each
speak. Two that ask in the same instant may both speak. Nothing is written into the
repository, and nothing shared is deleted. It hooks `BeforeBuild`, so a project that
fails to compile, an agent's usual first build, is told all the same.

**A clean brings it back.** A clean takes the project's mark, so its next build asks
again, and prints where ten minutes have passed since the last showing. That is for the
build that printed where no agent was reading, a quiet one or a person's at a terminal:
the mark is spent whether or not anything showed the notice. A build within those ten
minutes is silent and spends the mark all the same, so it takes another clean. Setting
the property to `true` or `false` ends it for good.

**Who sees it.** The SDK's terminal logger, which a person at a terminal gets, does not
show a high-importance message at normal verbosity; output that is redirected, as an
agent's tool and a build server capture it, does. So the notice reaches agents and logs
rather than people, with no test of who is building. It is skipped under
`ContinuousIntegrationBuild` and where `CI`, `TF_BUILD`, `TEAMCITY_VERSION` or
`JENKINS_URL` is set, which keeps it out of the logs of the build servers that set them;
an agent that runs on one is not told. An IDE's design-time build, `DesignTimeBuild`,
neither prints it nor installs the skill, and its clean leaves the mark.

**Where the skill lands.** `<WordsAgentSkill>true</WordsAgentSkill>` copies the skill to
`.claude/skills/pattech-words/SKILL.md` at the repository's root: the nearest folder up
from the project that holds a `.git`, a folder or the file a worktree or a submodule has,
whichever is nearer, so a worktree kept inside another checkout is a repository of its
own. So a `Directory.Build.props` that sets it for every project installs one skill, not
one a project. Where no folder up holds a `.git` it lands beside the project.
`WordsAgentSkillDir` overrides the folder.

**The file is the package's.** It is copied before the compile, as the notice is
printed, so the build after the notice installs it whether or not it compiles. It is
copied when its text differs from the package's, line endings aside, which a checkout
may have changed, and case not: MSBuild's `==` ignores case, so the two are compared
exactly: a package upgrade brings the new skill whatever the files' dates, and
an edit made to the installed file is written over at the next build. A copy that
fails, onto a read-only file, is a warning and not the build's failure.

**The skill carries the rest.** Once installed, the skill is what an agent reads every
time, and it says what the notice says in passing: use `words` for every edit of a words
file, and turn PTL004 on. It names PTL003 and PTL004 beside PTL002, and `Origin` beside
`[Localized]`. The readme's *Teach your agents* says the same for anyone who reads it.

**Checked by hand.** No suite builds a project against the package. A scratch
repository that imports the targets file from a folder laid out as the package is shows
the notice once across its projects, on a build that fails to compile, and not on the
next; not after a clean at once, and once after a clean with the last showing more than
ten minutes old; once for five projects built or rebuilt in parallel, four of them for
two frameworks, and twice in one such rebuild of several; with a value that says
neither, and that value told again at a build after, and not with `true`, `false`,
`TF_BUILD`, `TEAMCITY_VERSION` or a design-time build, whose clean leaves the mark. The skill lands
at the repository's root with none beside the project, and in a worktree kept inside the
checkout at the worktree's own; it is installed by a build that fails to compile, left
alone when only its line endings differ, written over when edited, its case alone
included, and a read-only copy is a warning.

## What stays public

The packages are public API: what they show cannot be taken back without breaking
someone. What was shown only so that the tooling or a test could reach it is `internal`,
and the assemblies that need it are named as friends.

**The line.** A package for another framework, WinUI say, must be writable against the
public surface alone, with the connections the WPF and Avalonia packages use. So those
two are no friends of Core's, and build on what anyone can see: the markdown parser's
base and its protected members, `ImageQuery`, `ResourceReference`, `SafePath`,
`Words.ConvertValue`, `TriggerWords`, `LazyWords`, `Describable`, `ITakeException`. What
only the tooling used, or nothing did, is not part of that.

**Friends.** Core names the tooling (`PatTech.Localization.Authoring`, `Wordsmith`,
`words`) and the suites that test it (`Localization-Tests`,
`LocalizationAnalyzer.Test`). The WPF and Avalonia packages name their own suites.
`FriendsTests` holds Core's list and WPF's to exactly these, so a UI package named as
Core's friend fails a test.

**Internal in Core.**

- The file reader: `WordsParser`'s constructor, `Load`, `LanguageSuffixes`,
  `IsKeySegment`, `DefaultSpeaks` and `NormalizeLanguageCasing`, with
  `IWordsParserConsumer`, `FieldKey` and `WordsParserToWordsProvider`.
  `WordsParser.IsKeyName` stays: it is how anything asks whether a name is a key's.
- The providers behind a dictionary, `DictionaryWordsProvider` and
  `ReadOnlyWordsProvider`, and `CulturedWords`, which holds one: an app reaches its words
  through `IWords` and builds them with `WordsBuilder.ToWords(languageCode, formatting)`,
  or over an `IWordsProvider` of its own with `Words.Over(provider, languageCode,
  formatting)`, which reads the code as `ToWords` does.
- `LanguageCode`.
- The general helpers that sat on every `Enum` and sequence a consumer has:
  `Extensions.GetEnumMemberAttribute`, the three `GetEnumMemberInfo`, `TryGetGroup`, the
  two `WhereNotNull`, `FindIndex` and `TryMatch`.

**Internal in WPF and Avalonia.** `ResourceImage`; `ImageOptions.Parse`;
`ResourceVisualConverter.ToVisual`;
`MarkdownParser.DefaultBaseFontSize`; the package's own `IMarkdownParser`; and the image
scheme resolvers the packages register themselves (`StaticResImageResolver`,
`DynResImageResolver`, WPF's `AssetsImageResolver`, `PackImageResolver` and
`ResxImageResolver`, and Avalonia's `AvaresImageResolver`). The resolver an app
constructs itself for files beside it stays: WPF's `FolderImageResolver`, given its
folder, and Avalonia's `AssetsImageResolver`, which has no other. `BrushOption.Parse`
stays too: it is the one way to make the value `ImageOptions.Foreground` and `Background`
take, for the converter's parameter or a resolver's test.

**Public for a reason the compiler does not see.** `LazyWords.Value` and
`TriggerWords.Pulse`, which bindings reach by name, and so their types; the converters
and `WordsExtension`, which XAML creates; dependency and styled properties and their
accessors; whatever implements one of the packages' own interfaces; and the overloads
kept hidden for binary compatibility.

**Sealed unless it is made to be extended.** A public class is `sealed` unless
deriving from it is how it is used, since opening a class later breaks nobody and
closing one does. These stay open: `WordsAttribute` and `TooltipAttribute`, which an
app's own attribute derives from to carry its key or text (*Describe without the
type*); each framework's `MarkdownParser` and Core's `ConsoleMarkdownParser`, whose
overrides are how an app changes what a link, an image or a code span becomes; and the
abstract ones, `MarkdownParser<TInline>` and `WordsPiece`. The rest are
sealed: in Core `WordsBuilder`, `WordsParser`, `LazyWords` and `EchoWords`, and in the
UI packages the converters, `WordsExtension`, `WordsInline`, `ImageOptions`, the
resolvers, and Avalonia's `Hyperlink` and `NavigateEventArgs`. `ImageOptions` is a
record, so sealing it also takes away what a record shows only for a derived one: the
copy constructor, `EqualityContract` and `PrintMembers`.

**What breaks.** Code outside the repo that names a narrowed member, or derives from a
class now sealed, stops compiling against the new version, and a library built against
the old one fails at the call. The release's notes list each narrowed member and each
sealed class.

**The surface is held by the build.** Each package builds with
Microsoft.CodeAnalysis.PublicApiAnalyzers (`PublicApi.props`, imported by the four
projects, and no part of what they ship). `PublicAPI.Shipped.txt` beside the project
lists what the last release showed, and `PublicAPI.Unshipped.txt` what has changed since:
a new member as its line, one taken away as a `*REMOVED*` line. A public or protected
member the lists do not account for, added, changed or gone, is a build error (RS0016,
RS0017), at the member, in every target framework. A line is the member's whole
signature under its type: its parameters with their names, defaults and `ref` kinds,
nullability, `static`, `abstract`, `virtual` and `override`, a constant's value, and
`get`, `set` or `init`. What only .NET 10 shows, Core's `Console` extensions, is listed
in `PublicAPI\net10.0\`. A release moves Unshipped into Shipped. The lists do not record
whether a member is public or protected, a type's `sealed` or its base and interfaces, or
attributes, `[WordsKey]` and `[Localized]` among them.

**Tests.** Every suite passes with the friends named, the UI packages' among them with
none, and every package builds with its lists.

## A form by name

A selector picks a key's form by a count (*Plural forms*). A reference picks one by name,
where no number stands: a heading "Files", "all of the files".

**The reference.** `{>key#form}` is a reference to `key` in the named form. `form` is a
CLDR category: `zero`, `one`, `two`, `few`, `many`, `other`, in any case. A relative key
takes a form as an absolute one does: `{>.n#other}`.

**What it reads.** What a count in that category reads (*Which form a count reads*): the
form, else, for an optional category, the form it reads instead, else the key's `other`
form, else its plain value. `{>file#other}` reads "files" in English, "file" in Filipino,
which writes no forms, and Maltese's plain word, which is its `other`. `one` is the plain
value, the form a language always has, and `{>word#one}` reads it. A category the
language does not have, `few` in English, falls the same way, to `other`. A key's words
are a unit here as for a count: the forms come from the level that has any of the key's
words.

**What it is not.** A name that is no category, `{>word#lots}`, is no form of the key: it
renders `#word#lots#` and warns as a missing key does. A key that is missing renders
`#word#`, the form aside, since no form of nothing can be read. A constant has no forms,
to write (*Plural forms*) or to name: `{$name#other}` and `{$name#one}` are entries
nothing writes, and render `#$name#other#` with the warning a missing constant gets.

**A provider on its own.** An `IWords` reads a named form in its language, through its
indexers, `RenderKey`, `RenderText` and the `Format` family. `Words.RenderKey` and
`Words.RenderText` given an `IWordsProvider` have no language to ask which categories
there are or what stands in for one, and read the form, else the key's `other` form, else
its plain value.

**Under `Debug`.** A named form that reads another category's text is marked 🎲, as a
count that does is, so a translator sees that `few` is missing where `other` stands in.
The mark is the one a count meets, so a category the language does not have, which no
count reaches, reads `other` unmarked.

**Whose text.** The form's text is its key's: its `{>.sub}` is `word.sub`, and its items
fill as a reference's do.

**No word of a key refers to another of its own.** A reference is circular when any of
its key's words is being rendered, plain or a form, which is the rule a selector keeps.
So a plain value that names one of its key's forms is circular, since the form may fall
back to that very value; and a form that names its key's plain value is circular too
(`value#other={>item}s`), since a form may read its plain value from another level than
its own, where the splice makes a word of two languages. That one rendered through
1.7.0.

**What is left as it is.** Code names a key and never a form: `Words.Known` takes no `#`,
PTL002 says so, and a count picks through the count indexer. A lookup of `word#other`
itself reads that entry and nothing in its place. `Words.FormKey` names the entry a
category reads, and is what the reference reads through.

**The analyzer and the tooling.** PTL003 passes `#one` for a declared key, reports a name
that is no category, a form no language writes for the key, since such a reference
only ever reads the fallback, and any form of a constant, and reports a key named in its
own words (the analyzer's *PTL003*). The editor keeps a form a file writes on a constant,
with a gripe that a runtime ignores it, and its preview reads a named form in the
pane's language, whether or not the key has parameters. The translation check holds a
reference by its key, so an answer may name another form than the default's (the
editor's *Machine translation*). The editor's and `words`' reading of a key's parameters (`ParameterUse`)
follows a named form as the runtime reads it, in the language it checks, and cuts the
same circle.

**Tests.** `FormByNameTests`: a named form reads the form where the language writes it,
the stand-in an optional category reads, `other` where the key or the language lacks the
category, and the plain value where the language writes no forms or has one category;
`#one` reads the plain value, and a form's name in any case; it reads the same through
the indexer, `RenderKey`, `Format` and `RenderText` with arguments; a provider on its own
reads the form, then `other`, then the plain value; a relative key takes a form; a
constant has none, written, where it is left out with `WP:FORM`, or named; a form's
relative references are its key's; a name that is no category and a
missing key render marked and warn; under `Debug` a named form that fell back is marked
🎲 and one that did not is not; and a form that names its key's plain value is circular,
as a plain value that names its own form is, wherever it is referred to; and a `null`
key is an `ArgumentNullException` through `RenderKey` with arguments or without.
`ParameterUseTests`: a named form's parameters are found as the runtime reads it, in the
default and in a translation, a form that names its plain value is a circle, and a name
that is no category is not followed.
