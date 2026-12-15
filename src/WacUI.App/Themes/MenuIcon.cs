using System.Windows;

namespace WacUI.Themes;

/// <summary>Icon (Segoe Fluent Icons glyph) shown in front of a menu entry.</summary>
public static class MenuIcon
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph", typeof(string), typeof(MenuIcon), new PropertyMetadata(null));

    public static string? GetGlyph(DependencyObject element) => (string?)element.GetValue(GlyphProperty);

    public static void SetGlyph(DependencyObject element, string? value) => element.SetValue(GlyphProperty, value);
}
