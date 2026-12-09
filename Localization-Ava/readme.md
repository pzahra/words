# Words for Avalonia

Use the Words extension to put Words in the AXAML.

## Take the package for your Avalonia

- **Avalonia 11**: `PatTech.Localization.Avalonia`.
- **Avalonia 12**: `PatTech.Localization.Avalonia12`.

They are one source tree, with the same assembly, namespaces and XAML namespace,
so moving an app from one Avalonia to the other is a package swap. Reference one
or the other, never both.

Avalonia 12 compiles bindings by default, so a bound key, `{l:Words {Binding KeyName}}`,
needs what any compiled binding needs: an `x:DataType` on the view, or a
`{ReflectionBinding}` instead:

``` xml
<UserControl x:DataType="vm:StatusViewModel" ...>
	<TextBlock Text="{l:Words {Binding KeyName}}"/>
	<!-- or, where the view names no type -->
	<TextBlock Text="{l:Words {ReflectionBinding KeyName}}"/>
```

## Include Words

``` csharp
public override void Initialize() {
	Words.Builder()
		// Use as many of these as you need.
		.LoadResource("avares://My-Project/Assets/words.ini")
		// Select the language; Digest installs it as Words.Known.
		.Digest("en");
	AvaloniaXamlLoader.Load(this);
}
```

`Digest` also sets the thread cultures to the language, so numbers and dates in
format parameters follow your words; chain `.UseSystemNumbers()` before it to
keep the system's regional format instead, words unchanged. `WordsConverter`
formats with the culture the binding hands it — `CurrentCulture` unless a
`ConverterCulture` says otherwise — like any Avalonia converter.

## Handle Hyperlinks

Markdown links render underlined, in your theme's `WordsLinkBrush` (blue in the
traditional manner if you have none), carry pointer-placed tooltips from their
`"title"`, and route every click through one global handler — custom schemes
make handy in-app commands:

``` csharp
public override void OnFrameworkInitializationCompleted() {
	Hyperlink.RegisterGlobalNavigateHandler(uri => {
		if (uri.Scheme is "appcmd") {
			// Handle application command hyperlinks.
		}
		else if (uri.Scheme is "http" or "https" or "mailto") {
			// Only hand the shell schemes you trust to open externally: a rendered
			// value is display text, so never shell-open an arbitrary scheme (file:
			// and friends would run local things). An unlisted scheme is ignored.
			Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
		}
	});

	// ...
```

## Use Words in AXAML

One namespace gives you everything (`pattech.words`, the older name, still works):

``` xml
	xmlns:l="https://github.com/pzahra/words"
	Title="{l:Words main.title}">

	<TextBlock>
      <l:WordsInline Key="main.sample-markdown"/>
    </TextBlock>
```

- `{l:Words key}` — a markup extension that resolves to the localized string.
- `{l:Words {Binding KeyName}}` — the same over a binding, compiled or not: the
  bound value is the key, looked up again whenever it changes.
- `{l:Words {Binding Status, Converter={StaticResource WordsFormat}, ConverterParameter=op.status}}`
  — a binding with a converter of its own, which says how to localize. It is
  handed on as it is; live (below), it converts again on a language switch.
- `<l:WordsInline Key="key"/>` — an inline that renders the value, markdown
  and all, inside a `TextBlock` or other flow content.

`WordsInline` also fills format placeholders. Bind its `Params` property when
there is an object or an array to hand to Format: an array fills positional
`{0}` tags, any other object fills `{Name}` tags read off its public fields
and properties. Or populate the content with bindings and let the AXAML build
that array instead — a stack of `Binding`s, or one `MultiBinding` — evaluated
live, so the inline follows its sources. A constant among them is a `Binding`
with a `Source` and no path; a lone child sets `Params` as it is, so a bound
array or a named object works as it would set directly. Either way the inlines
re-render whenever `Key` or the arguments change.

``` xml
	<TextBlock>
      <l:WordsInline Key="main.unread">
        <Binding Path="Unread"/>
      </l:WordsInline>
    </TextBlock>
```

### Changing language: relaunch, or go live

Out of the box `{l:Words}` resolves once, when the AXAML loads, and `WordsInline`
re-renders only when its `Key` or `Params` change; neither watches `Words.Known`.
Save the choice and relaunch the process, with `--lang=xx` on the command line
or from a settings file as Wordsmith does, and let the new process load in the
new language.

Or opt in: `.Live()` on the builder before `Digest` keeps the sources, and
`Words.SwitchLanguage("de")` re-flattens and installs the new language in place.
Live, `{l:Words}` hands a styled property a binding to a shared `LazyWords`
instead of a string — an object-typed one such as `Content` too — so the text
follows the switch. A bound key is looked up again, and a converted binding
wrapped in `{l:Words}` converts again: its converter moves up to a
`MultiBinding` beside `TriggerWords`, the process's pulse, since a `MultiBinding`
never re-runs a child's own converter. `WordsInline` renders again. Everything
is held weakly and refreshed on the UI thread it lives on. What does not follow:
strings a view model composed and kept (implement `IKnowWords` and call
`Words.Watch(this)` to re-raise them) and a converted binding not wrapped in
`{l:Words}`.

## Put pictures in your Words

Markdown images work in any rendered value, with the URI scheme deciding where
the picture comes from:

``` ini
[main.save-hint]
value=Press ![save icon](staticres:SaveIconGeometry?height=16&foreground=DarkGreen) to save.
```

Out of the box the parser speaks `avares:` (embedded assets), `assets:` (files
under the application's `Assets` folder. It's a convenience, not a security
boundary: the path is lexically clamped to that folder — `../` and rooted paths
resolve to nothing — and the scheme only ever loads images, so a symlink someone
planted inside `Assets` is out of scope), and `staticres:` and `dynres:` (a
resource by `x:Key`, found from where the image lands in the tree — the window
or user control it is in, then the application — the way `{StaticResource}` and
`{DynamicResource}` are; `dynres:` stays live, so a theme variant change
re-renders it). A resource renders as a fresh visual every time: an `IImage` in
an `Image`, a `Geometry` in a filled `Path`, a `DataTemplate` as newly built
content — which is how you reuse a control, since one instance can't live under
two parents. Any other resource type throws, as it would anywhere else in
Avalonia. Query options `width`, `height`, `background`, and
`foreground` apply whatever the scheme; the query carries display options, not
asset identity, so resolvers always receive the URI with it already split off.
`background` and `foreground` take a color, or a brush resource spelled the way
the image schemes are — `staticres:key` or `dynres:key`, found from where the
image lands, and `dynres:` follows a theme variant change (a `Color` resource is
wrapped in a brush; any other type throws; a missing key leaves the default
standing — black fill, no border — rather than going transparent).
Raster images render at their natural size unless `width` or `height` says
otherwise; geometry, having no natural size, defaults to the font height.
Anything that fails to resolve degrades to its alt text as `[🖼️!alt]`, because
a missing icon should never eat your sentence.

Teach it new schemes by registering an `IImageSchemeResolver` on the shared
parser at startup — say, Material Design icons:

``` csharp
class PackIconResolver : IImageSchemeResolver {
	public Control? Resolve(Uri source, ImageOptions options) {
		if (!Enum.TryParse<PackIconKind>(source.AbsolutePath.TrimStart('/'), out var kind)) {
			return null;
		}
		var icon = new PackIcon { Kind = kind };
		// a color, or a resource key the framework looks up, static or dynamic
		options.Foreground?.ApplyTo(icon, TemplatedControl.ForegroundProperty);
		return icon;
	}
}

// at startup:
MarkdownParser.Default.ImageSchemes["md"] = new PackIconResolver();
// and now `![save](md:ContentSave)` gives you Words with icons in them.
```

## Show markdown you already have

Markdown that is a string already, a page you put together or help text from
somewhere else, goes into a `TextBlock` of your own:

``` xml
<TextBlock TextWrapping="Wrap" l:Markdown.Text="{Binding Page}"/>
```

The `TextBlock` keeps its wrapping, trimming, font and style, and its links go
to the same navigate handler as every other Words link. It renders what it's
given, so for words that follow a live language switch, `WordsInline` is still
the one.

## Convert Words

For values that only exist at runtime, there are converters:

- `WordsConverter` — formats a bound value into the Words template named by
  `ConverterParameter`.
- `MarkdownConverter` — turns any bound markdown string into rendered inlines
  (or a whole `TextBlock`, wrapping its lines, when the target wants a control;
  for a `TextBlock` you already have, `Markdown.Text` above).
- `EnumDescriptionConverter` — turns a `[Words]`-decorated enum value into its
  display text; the ConverterParameter picks the `Describe` format (tooltip,
  subtitle, description, a slot of the app's own…). A member with nothing for that format gives null, so a
  tooltip bound to it stays hidden.
- `FlagsDescriptionConverter` — the same for `[Flags]` combinations, as a list
  of descriptions or one delimited string (`AsArray="False"`). A flag with
  nothing for the format is left out.
- `ArrayMultiConverter` — gathers a `MultiBinding` into the array that
  `WordsInline.Params` wants; a `MultiBinding` child of `WordsInline` gets it
  without asking.
- `ResourceVisualConverter` — turns a resource value (`IImage`, `Geometry`,
  `DataTemplate`) into a fresh visual; what the `staticres:`/`dynres:` image
  schemes render through, should you want the same from a binding.

None of them need configuring, so the package ships them pre-instantiated in
`Converters.axaml` — merge it once:

``` xml
<Application.Resources>
	<ResourceDictionary>
		<ResourceDictionary.MergedDictionaries>
			<ResourceInclude Source="avares://PatTech.Localization.Avalonia/Converters.axaml"/>
		</ResourceDictionary.MergedDictionaries>
	</ResourceDictionary>
</Application.Resources>
```

and every view can say `{StaticResource WordsMarkdown}`, `WordsFormat`,
`WordsEnumDescription`, `WordsFlagsDescription` (joined text),
`WordsFlagsDescriptionList` (one description per flag), `WordsParamsArray`, or
`WordsResourceVisual`.

It also holds the look of rendered markdown: `WordsLinkBrush`, the colour of a
link, in a light and a dark variant, and `WordsCodeFont` and
`WordsCodeBackground` for a `` `code` `` span (brushes or colours). Define your
own under those keys — in your theme dictionaries, if light and dark want
different ones — and links and code spans follow, theme switches included. Merge
nothing and define nothing, and links still come out blue and code spans
monospace on a faint grey.

## See it all at once

The [Sample-Ava](https://github.com/pzahra/words/tree/main/Sample-Ava) project is the full tour, a page per topic:
markdown and code spans, references and constants, tooltipped and in-app
hyperlinks, every image scheme, format parameters, `[Words]` enums, live
switching and diagnostics. Each demonstration says what it uses, and its *How
it's made* shows the exact AXAML and `words.ini` behind it, cut from the real
files. A language dropdown switches the app in place, and a dark/light switch
repaints the links and shows a `dynres:` image following the theme while its
`staticres:` twin stays put. Sample-Wpf is its WPF twin.

## The rest of the suite

- **[PatTech.Localization.Core](https://www.nuget.org/packages/PatTech.Localization.Core)** — the engine: `words.ini` files, lookups by key, languages and fallbacks, `{0}`/`{Name}` parameters, `{>key}` references, a markdown dialect.
- **[PatTech.Localization.WPF](https://www.nuget.org/packages/PatTech.Localization.WPF)** — the same as this, for WPF's XAML.
- **[PatTech.Localization.Analyzer](https://www.nuget.org/packages/PatTech.Localization.Analyzer)** — the `[Localized]` and `[WordsKey]` attributes and their rules: PTL001 flags a localized seam handed a raw string, PTL002 checks every key the code names (`Words.Known["key"]`, `Format`, `[Words("key")]`) against the words files given to the build as `AdditionalFiles` (`words.ini`, or any name ending in `-words.ini`), PTL003 checks the keys those files name themselves, `{>key}`, `{$constant}` and `{0#word}`, and PTL004, off until you ask, holds the keys' own names to a few conventions. It arrives with Core.
- **Wordsmith** — the desktop editor for `words.ini` files, published on [GitHub Releases](https://github.com/pzahra/words/releases).
