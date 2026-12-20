using Avalonia;
using Avalonia.Media;

namespace StreamWall.App.Views;

/// <summary>App.axaml's Darkroom brushes for views built in code, so the look lives in one place.</summary>
internal static class Darkroom
{
    public static IBrush Brush(string key) =>
        Application.Current?.TryGetResource(key, null, out object? value) == true && value is IBrush brush ? brush : Brushes.Gray;
}
