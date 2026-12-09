using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using PathGeometry = Avalonia.Controls.Shapes.Path;

namespace PatTech.Localization.Avalonia;

/// <summary>
///     Resolves one image URI scheme to visual content for
///     <see cref="MarkdownParser"/>. Register implementations in
///     <see cref="MarkdownParser.ImageSchemes"/> to teach the parser new schemes —
///     for example <c>md:ContentSave</c> resolving to a Material Design icon.
/// </summary>
public interface IImageSchemeResolver {
	/// <summary>
	///     Produces the visual for <paramref name="source"/>, or <see langword="null"/>
	///     when there is nothing to show (the parser then falls back to the image's
	///     alt text). Apply <see cref="ImageOptions.Foreground"/> yourself where it
	///     makes sense (<see cref="BrushOption.ApplyTo"/> on the property to paint);
	///     sizing, the <see cref="ImageOptions.Background"/> border and the tooltip are
	///     applied uniformly by the parser afterwards. Exceptions are treated the same
	///     as <see langword="null"/>.
	/// </summary>
	/// <param name="source">The image URI, scheme and all — but query-less: the query is pre-parsed into <paramref name="options"/> (raw pairs in <see cref="ImageOptions.Query"/>).</param>
	/// <param name="options">The pre-parsed query options.</param>
	Control? Resolve(Uri source, ImageOptions options);
}

/// <summary>
///     The pre-parsed query options of an image URI, e.g.
///     <c>staticres:icon?height=16&amp;foreground=DarkRed</c>. The well-known options
///     get typed properties; everything else stays available in <see cref="Query"/>
///     for custom <see cref="IImageSchemeResolver"/>s with bespoke needs.
/// </summary>
public sealed record class ImageOptions {
	/// <summary>Requested width from <c>?width=</c>, or <see langword="null"/> for natural sizing.</summary>
	public double? Width { get; init; }
	/// <summary>Requested height from <c>?height=</c>, or <see langword="null"/> for the natural size (geometry, having none, defaults to the base font size).</summary>
	public double? Height { get; init; }
	/// <summary>From <c>?background=</c>: a color, or a brush resource as <c>staticres:key</c>/<c>dynres:key</c>; the parser wraps the visual in a <see cref="Border"/> painted with it.</summary>
	public BrushOption? Background { get; init; }
	/// <summary>From <c>?foreground=</c>: a color, or a brush resource as <c>staticres:key</c>/<c>dynres:key</c>; resolvers apply it to fillable content such as geometry via <see cref="BrushOption.ApplyTo"/>.</summary>
	public BrushOption? Foreground { get; init; }
	/// <summary>Every query option by name (case-insensitive), including the well-known ones above.</summary>
	public IReadOnlyDictionary<string, string> Query { get; init; } = ImageQuery.Empty.Options;

	/// <summary>
	///     Rendering context rather than a query option: the font size the parser is
	///     rendering for. Geometry, having no natural size, defaults its height to it.
	///     The parser fills it in; built by hand it is the parser's default.
	/// </summary>
	public double BaseFontSize { get; init; } = MarkdownParser.DefaultBaseFontSize;
	/// <summary>Rendering context: the image's alt text, shown when the source resolves to nothing. The parser fills it in.</summary>
	public string? AltText { get; init; }

	/// <summary>
	///     Parses a URI query string (with or without the leading <c>?</c>) into options.
	///     Unparseable numbers and unknown color names are ignored rather than thrown.
	/// </summary>
	/// <param name="query">The query portion of the image URI; <see langword="null"/> or empty gives default options.</param>
	internal static ImageOptions Parse(string? query) => From(ImageQuery.Parse(query));

	/// <summary>
	///     Parses the options off a whole image URI and rewrites
	///     <paramref name="source"/> to the query-less remainder: the query carries
	///     display options, not asset identity, so resolvers always receive a clean
	///     URI. The split is done by hand because <see cref="System.Uri"/> only
	///     recognizes a query in schemes it knows, and authority-style image schemes
	///     (<c>avares://…</c>) are anything but: left alone, the <c>?</c> stays
	///     glued to the asset path.
	/// </summary>
	/// <param name="source">The image URI; rewritten without its query portion.</param>
	internal static ImageOptions Parse(ref Uri source) => From(ImageQuery.Parse(ref source));

	// the framework's half of the parse: the raw brush values become brushes
	private static ImageOptions From(ImageQuery query) => new() {
		Width = query.Width,
		Height = query.Height,
		Background = BrushOption.Parse(query.Background),
		Foreground = BrushOption.Parse(query.Foreground),
		Query = query.Options,
	};
}

/// <summary>
///     A brush an image query asks for — <c>?foreground=</c> or <c>?background=</c>:
///     a literal color (<c>DarkRed</c>, <c>#80FF0000</c>), or a resource by
///     <c>x:Key</c> as <c>staticres:key</c> or <c>dynres:key</c>, found from where the
///     image lands in the tree the way the image schemes of the same name are.
///     <see cref="ApplyTo"/> is how it reaches a control: it sets the literal, or
///     wires the framework's own resource lookup — static keeps the first brush found,
///     dynamic follows every swap, a theme variant change included.
/// </summary>
/// <remarks>
///     A <see cref="Color"/> resource is accepted and wrapped in a brush; any other
///     resource type throws, as a wrong-typed resource would anywhere else in Avalonia.
///     A key that resolves to nothing leaves the control's own value standing (a black
///     fill, no border) — a static one gripes <c>IMG:RES</c> once — so a typo never
///     makes an icon transparent.
/// </remarks>
public sealed class BrushOption {
	private BrushOption(IBrush? brush, string? resourceKey, bool isDynamic) {
		Brush = brush;
		ResourceKey = resourceKey;
		IsDynamic = isDynamic;
	}

	/// <summary>The literal brush, immutable; <see langword="null"/> when a resource was asked for.</summary>
	public IBrush? Brush { get; }
	/// <summary>The resource key to look up; <see langword="null"/> for a literal.</summary>
	public string? ResourceKey { get; }
	/// <summary><see langword="true"/> for <c>dynres:</c>, a reference that follows later changes; <see langword="false"/> for a literal or <c>staticres:</c>.</summary>
	public bool IsDynamic { get; }

	/// <summary>
	///     Parses one query value: <c>staticres:key</c>/<c>dynres:key</c> name a
	///     resource, anything else is tried as a color. An unknown color name, or a
	///     prefix with no key after it, parses to <see langword="null"/> — ignored, not
	///     thrown, as if never asked for.
	/// </summary>
	/// <param name="value">The raw <c>?foreground=</c> or <c>?background=</c> value.</param>
	public static BrushOption? Parse(string? value) {
		if (string.IsNullOrWhiteSpace(value)) return null;
		if (ResourceReference.TryParse(value, out var reference)) return new BrushOption(null, reference.Key, reference.IsDynamic);
		try {
			// immutable brushes are thread-free and cheaper to render
			return new BrushOption(new ImmutableSolidColorBrush(Color.Parse(value)), null, isDynamic: false);
		}
		catch {
			// unknown color: pretend it was never asked for
			return null;
		}
	}

	/// <summary>
	///     Puts this brush on <paramref name="control"/>'s <paramref name="property"/>:
	///     a literal is set outright; a resource is looked up from the control's place
	///     in the tree once it has one — live for <c>dynres:</c>, once for
	///     <c>staticres:</c>.
	/// </summary>
	/// <param name="control">The control to paint.</param>
	/// <param name="property">Its brush property, e.g. <see cref="Shape.FillProperty"/> or <see cref="Border.BackgroundProperty"/>.</param>
	/// <exception cref="ArgumentNullException"><paramref name="control"/> or <paramref name="property"/> is <see langword="null"/>.</exception>
	public void ApplyTo(Control control, StyledProperty<IBrush?> property) {
		ArgumentNullException.ThrowIfNull(control);
		ArgumentNullException.ThrowIfNull(property);
		if (Brush is not null) {
			control.SetValue(property, Brush);
			return;
		}
		var key = ResourceKey!;
		if (IsDynamic) {
			// the framework's own live reference — what {DynamicResource} binds to — with
			// the control's own value standing in while the key resolves to nothing
			var fallback = control.GetValue(property);
			control.Bind(property, control.GetResourceObservable(key, value
				=> value is null or UnsetValueType ? fallback : ToBrush(value, key)));
		}
		else if (((ILogical)control).IsAttachedToLogicalTree) {
			ResolveOnce(control, property, key);
		}
		else {
			// static: one lookup from where the control lands — what {StaticResource} does
			EventHandler<LogicalTreeAttachmentEventArgs>? attached = null;
			attached = (_, _) => {
				control.AttachedToLogicalTree -= attached;
				ResolveOnce(control, property, key);
			};
			control.AttachedToLogicalTree += attached;
		}
	}

	private static void ResolveOnce(Control control, StyledProperty<IBrush?> property, string key) {
		// for the theme variant in effect: a ThemeDictionaries entry is invisible to
		// the theme-less overload
		if (control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is not null) {
			control.SetValue(property, ToBrush(value, key));
		}
		else {
			// in the tree, and nothing: the key is wrong, so say so — once
			ITakeException.Global.Warn($"IMG:RES:staticres:{key}");
		}
	}

	private static IBrush ToBrush(object value, string key) => value switch {
		IBrush brush => brush,
		Color color => new ImmutableSolidColorBrush(color),
		_ => throw new InvalidCastException($"Resource '{key}': a {value.GetType().Name} is not a brush; expected an IBrush or a Color"),
	};
}

/// <summary>
///     Resolves <c>avares:</c> URIs (Avalonia embedded assets) through the
///     <see cref="AssetLoader"/>. A missing asset resolves to nothing, which the
///     parser renders as the alt text.
/// </summary>
internal class AvaresImageResolver : IImageSchemeResolver {
	/// <inheritdoc/>
	public Control? Resolve(Uri source, ImageOptions options) {
		if (!AssetLoader.Exists(source)) return null;
		using var stream = AssetLoader.Open(source);
		return new Image {
			Source = new Bitmap(stream),
			Stretch = Stretch.Uniform,
		};
	}
}

/// <summary>
///     Resolves <c>assets:path</c> from files under the <c>Assets</c> folder next to
///     the application — and only that folder: the path is canonicalized and clamped,
///     so <c>../</c> trickery, rooted paths and UNC shares resolve to nothing.
///     Environment variables are never expanded; a <c>%</c> is just a filename
///     character. A missing (or clamped) file resolves to nothing, which the parser
///     renders as the alt text.
/// </summary>
public sealed class AssetsImageResolver : IImageSchemeResolver {
	/// <inheritdoc/>
	public Control? Resolve(Uri source, ImageOptions options) {
		var filePath = ResolveAssetPath(source);
		if (filePath is null || !File.Exists(filePath)) return null;

		return new Image {
			Source = new Bitmap(filePath),
			Stretch = Stretch.Uniform,
		};
	}

	/// <summary>
	///     Canonicalizes the URI's path under the <c>Assets</c> root and returns it,
	///     or <see langword="null"/> if it would land anywhere else.
	/// </summary>
	internal static string? ResolveAssetPath(Uri source)
		=> SafePath.Under(System.IO.Path.Combine(AppContext.BaseDirectory ?? Environment.CurrentDirectory, "Assets"), source);
}

/// <summary>
///     Resolves <c>staticres:key</c> the way <c>{StaticResource key}</c> does: the
///     resource is looked up from where the image lands in the tree — the window or
///     user control it is in, then the application — and the first value found is
///     kept. It renders through <see cref="ResourceVisualConverter"/> as a fresh visual
///     each time (an <see cref="IImage"/> in an <see cref="Image"/>, a
///     <see cref="Geometry"/> in a filled <see cref="PathGeometry"/>, an
///     <see cref="IDataTemplate"/> as newly built content), so one key renders safely in
///     as many places as you like. Any other resource type throws, as it would
///     anywhere else in Avalonia; a missing key renders the alt text.
/// </summary>
internal class StaticResImageResolver : IImageSchemeResolver {
	/// <inheritdoc/>
	public Control? Resolve(Uri source, ImageOptions options)
		=> new ResourceImage(ResourceKey(source), options, isDynamic: false);

	/// <summary>The <c>x:Key</c> named by a <c>scheme:key</c> URI.</summary>
	internal static string ResourceKey(Uri source) => ImageQuery.PathOf(source);
}

/// <summary>
///     Resolves <c>dynres:key</c> the way <c>{DynamicResource key}</c> does: the same
///     lookup and the same visuals as <see cref="StaticResImageResolver"/>, but the
///     reference stays live — swap the resource (a theme variant change, say) and the
///     image re-renders.
/// </summary>
internal class DynResImageResolver : IImageSchemeResolver {
	/// <inheritdoc/>
	public Control? Resolve(Uri source, ImageOptions options)
		=> new ResourceImage(StaticResImageResolver.ResourceKey(source), options, isDynamic: true);
}

/// <summary>
///     Applies an image's requested size — or its natural default — to the visual
///     that renders it. Shared by the parser, for visuals a resolver hands back on
///     the spot, and by <see cref="ResourceImage"/>, for a resource that resolves
///     later, once the host is in the tree.
/// </summary>
internal static class ImageSizing {
	public static void Apply(Control control, ImageOptions options) {
		var width = ImageQuery.CleanDimension(options.Width);
		var height = ImageQuery.CleanDimension(options.Height);
		if (width is double w) control.Width = w;
		if (height is double h) control.Height = h;
		if (width is null && height is null) {
			// geometry has no natural size, so default it to the font height
			if (control is PathGeometry) control.Height = options.BaseFontSize;
			// raster images get pinned to their natural size: the TextBlock measures
			// embedded controls with the whole line's constraint, and an unpinned
			// Stretch.Uniform image balloons to fill it
			else if (control is Image { Source: { } source }) {
				control.Width = source.Size.Width;
				control.Height = source.Size.Height;
			}
		}
	}
}
