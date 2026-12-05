using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace PatTech.Localization.Wpf {
	/// <summary>
	///     Renders Words markdown as WPF <see cref="Inline"/> content: basic formatting
	///     (bold, italic, sub/superscript), hyperlinks, and images.
	/// </summary>
	/// <remarks>
	///     Image URIs are resolved through the <see cref="ImageSchemes"/> registry. Out of
	///     the box that covers <c>staticres:</c> and <c>dynres:</c> (a resource by
	///     <c>x:Key</c>, found from where the image lands in the tree — static once,
	///     dynamic live), <c>pack:</c> (WPF pack URIs), <c>resx:</c> (a <c>Resources</c>
	///     class found in loaded assemblies), and <c>assets:</c> (files under the
	///     application's <c>Assets</c> folder); register your own
	///     <see cref="IImageSchemeResolver"/> to teach it more. The query string may carry
	///     <c>width</c>, <c>height</c>, <c>background</c>, and <c>foreground</c> options,
	///     applied uniformly whatever the scheme. Anything that fails to resolve degrades
	///     to the image's alt text.
	/// </remarks>
	/// <param name="baseFontSize">Font size the output is destined for; sets the sub/superscript size (80% of it) and the default height of geometry icons.</param>
	/// <param name="logger">An interface for passing on logging instructions to the caller.</param>
	public class MarkdownParser(float baseFontSize = MarkdownParser.DefaultBaseFontSize, ITakeException? logger = null) : MarkdownParser<Inline>(logger), IMarkdownParser {
		/// <summary>The font size assumed when none is given: a typical body text.</summary>
		internal const float DefaultBaseFontSize = 13;

		private static MarkdownParser _Default = new(logger: ITakeException.Global);
		/// <summary>
		///     The shared parser used by <see cref="WordsInline"/> and
		///     <see cref="MarkdownConverter"/>. It gripes through
		///     <see cref="ITakeException.Global"/>, i.e. wherever <see cref="Words.Logger"/>
		///     points when the gripe happens. Register custom image schemes on it at
		///     startup (<c>MarkdownParser.Default.ImageSchemes["md"] = …</c>), or replace
		///     it wholesale to change the base font size or logger.
		/// </summary>
		/// <exception cref="ArgumentNullException">The value assigned is <see langword="null"/>.</exception>
		public static MarkdownParser Default {
			get => _Default;
			set => _Default = value ?? throw new ArgumentNullException(nameof(value));
		}

		/// <summary>
		///     The image scheme registry: maps a URI scheme (case-insensitive, no colon) to
		///     the resolver that produces its visual. Pre-loaded with the built-in schemes;
		///     add, replace or remove entries to taste. The registry is per-instance, so a
		///     specially-schooled parser doesn't leak its vocabulary into others.
		/// </summary>
		public Dictionary<string, IImageSchemeResolver> ImageSchemes { get; } = new(StringComparer.OrdinalIgnoreCase) {
			["staticres"] = new StaticResImageResolver(),
			["dynres"] = new DynResImageResolver(),
			["pack"] = new PackImageResolver(),
			["resx"] = new ResxImageResolver(),
			["assets"] = new AssetsImageResolver(),
		};

		/// <summary>Creates a plain <see cref="System.Windows.Documents.Run"/> for unformatted text.</summary>
		protected override Inline Run(string text) => new Run { Text = text };
		/// <summary>
		///     A code span: a <see cref="System.Windows.Documents.Run"/> in a monospace font on
		///     a subtle background, from the resources <c>WordsCodeFont</c> and
		///     <c>WordsCodeBackground</c> where they are defined, and followed when they change.
		/// </summary>
		protected override Inline Code(string text) {
			var run = new Run { Text = text };
			ThemeResources.ApplyCode(run);
			return run;
		}
		/// <summary>Groups multiple inlines into a single <see cref="System.Windows.Documents.Span"/>.</summary>
		protected override Inline Span(IEnumerable<Inline> inlines) {
			var span = new Span();
			span.Inlines.AddRange(inlines);
			return span;
		}

		/// <summary>
		///     Wraps <paramref name="content"/> in a <see cref="System.Windows.Documents.Hyperlink"/>
		///     pointing at <paramref name="target"/>, underlined, in the colour of the resource
		///     <c>WordsLinkBrush</c> where it is defined — followed when it changes — and blue
		///     in the traditional manner where it is not.
		/// </summary>
		protected override Inline Hyperlink(Inline content, Uri target, string? tooltip) {
			content.TextDecorations = TextDecorations.Underline;
			// qualified: the namespace's own Hyperlink (the navigate-handler helper) shadows the using
			var link = new System.Windows.Documents.Hyperlink {
				Inlines = { content },
				NavigateUri = target,
				ToolTip = tooltip,
			};
			ThemeResources.ApplyLink(link);
			return link;
		}

		/// <summary>
		///     Resolves an image URI through the <see cref="ImageSchemes"/> registry, then
		///     applies the <c>width</c>/<c>height</c> options (raster images default to
		///     their actual size; geometry, having none, defaults to the base font
		///     size), wraps in a <see cref="Border"/> when a
		///     <c>background</c> was asked for, and attaches the tooltip. Unknown schemes,
		///     resolvers that come back empty-handed, and resolver exceptions all fall back
		///     to a <see cref="System.Windows.Documents.Run"/> holding <paramref name="altText"/>,
		///     reporting the failed source to the logger as <c>IMG:RES</c>.
		/// </summary>
		protected override Inline Image(Uri source, string? altText, string? tooltip) {
			try {
				if (ImageSchemes.TryGetValue(source.Scheme ?? string.Empty, out var resolver)) {
					// the query options, plus the rendering context a resolver can't know
					var options = ImageOptions.Parse(ref source) with { BaseFontSize = baseFontSize, AltText = altText };
					if (resolver.Resolve(source, options) is { } visual) {
						ImageSizing.Apply(visual, options);
						FrameworkElement outer = visual;
						if (options.Background is { } background) {
							var border = new Border { Child = visual };
							background.ApplyTo(border, Border.BackgroundProperty);
							outer = border;
						}
						if (!string.IsNullOrEmpty(tooltip)) {
							ToolTipService.SetToolTip(outer, tooltip);
						}
						return new InlineUIContainer(outer);
					}
				}
				logger.Warn("IMG:RES:" + source);
			}
			catch (Exception ex) when (ex is not InvalidCastException) {
				// a broken image must not take the paragraph down with it — but a
				// resource of the wrong type is a programming error, and throws
				logger.Error(ex, "IMG:RES:" + source);
			}

			return new Run { Text = AltPlaceholder(altText) };
		}

		/// <summary>Makes the content bold.</summary>
		protected override void Embolden(ref Inline content) => content.FontWeight = FontWeights.Bold;
		/// <summary>Makes the content italic.</summary>
		protected override void Italicize(ref Inline content) => content.FontStyle = FontStyles.Italic;
		/// <summary>Drops the content to subscript at 80% of the base font size.</summary>
		protected override void Subscript(ref Inline content) {
			content.BaselineAlignment = BaselineAlignment.Subscript;
			content.FontSize = baseFontSize * 0.8f;
			content = Span([content]);
		}
		/// <summary>Raises the content to superscript at 80% of the base font size.</summary>
		protected override void Superscript(ref Inline content) {
			content.BaselineAlignment = BaselineAlignment.Superscript;
			content.FontSize = baseFontSize * 0.8f;
			content = Span([content]);
		}
	}

	/// <summary>
	/// A markdown parser that produces WPF <see cref="Inline"/> content.
	/// </summary>
	internal interface IMarkdownParser : IMarkdownParser<Inline> { }
}
