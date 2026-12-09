using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data.Converters;
using Avalonia.Media;
using System.Globalization;

namespace PatTech.Localization.Avalonia;

/// <summary>
///     Converts a markdown string into a formatted <see cref="Span"/> or
///     <see cref="TextBlock"/>. For a <see cref="TextBlock"/> of your own, which keeps its
///     wrapping and style, set <see cref="Markdown"/>'s <c>Markdown.Text</c> on it instead.
/// </summary>
public sealed class MarkdownConverter : IValueConverter {
	/// <summary>
	///     Parses the bound value (via <see cref="object.ToString"/> if it isn't already a
	///     string) as markdown and returns the formatted result.
	/// </summary>
	/// <remarks>
	///     When <paramref name="targetType"/> is an <see cref="Inline"/> (or a subclass), the
	///     <see cref="Inline"/> is returned directly for use in flow content; for any other
	///     target the inline is wrapped in a new <see cref="TextBlock"/>, which wraps its lines,
	///     since the binding has no way to say so. Null or empty input produces an empty
	///     <see cref="Run"/>.
	/// </remarks>
	/// <param name="value">The markdown text to render.</param>
	/// <param name="targetType">Decides between raw <see cref="Inline"/> and <see cref="TextBlock"/> output.</param>
	/// <param name="parameter">Ignored.</param>
	/// <param name="culture">Ignored; markdown is culture-agnostic.</param>
	/// <returns>An <see cref="Inline"/> or <see cref="TextBlock"/> holding the formatted text.</returns>
	public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) {
		var text = value as string ?? value?.ToString();

		Inline inline;
		if (!string.IsNullOrEmpty(text)) {
			inline = MarkdownParser.Default.ToInline(text);
		}
		else {
			inline = new Run();
		}

		if (typeof(Inline).IsAssignableFrom(targetType)) {
			// Try to facilitate usage in flow context, if applicable
			return inline;
		}
		else {
			// otherwise, assume it's in a Visual context
			// (populate the existing collection: replacing it via the setter leaves the
			// inline without a logical parent, so it stops inheriting text properties)
			var textBlock = new TextBlock { TextWrapping = TextWrapping.Wrap };
			textBlock.Inlines!.Add(inline);
			return textBlock;
		}
	}

	/// <summary>
	/// Not supported; the markdown is not reconstructed from rendered inlines.
	/// </summary>
	/// <exception cref="NotSupportedException">Always.</exception>
	public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) {
		throw new NotSupportedException();
	}
}