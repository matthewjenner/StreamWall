using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using StreamWall.Core.Config;
using StreamWall.Core.Presentation;

namespace StreamWall.App.Views;

/// <summary>
/// One wall drawn as a small grid of buttons (labels only). In the picker every cell is clickable;
/// in the Walls tab filled cells offer a clear button instead.
/// </summary>
public sealed class WallMapView : StackPanel
{
    public WallMapView(WallMapWall wall, bool pick, Action<WallMapCell> chosen, Action<WallMapCell>? clear = null, CellRef? highlight = null)
    {
        Spacing = 6;
        Children.Add(new TextBlock
        {
            Text = wall.IsOpen ? wall.Name : wall.Name + " (closed)",
            FontWeight = FontWeight.SemiBold,
            FontSize = 13,
        });

        var grid = new UniformGrid { Rows = wall.Rows, Columns = wall.Columns, Width = 84 * wall.Columns, Height = 52 * wall.Rows };
        foreach (WallMapCell cell in wall.Cells)
        {
            var text = new TextBlock
            {
                Text = cell.Number + "  " + cell.Label,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 11,
                Foreground = Darkroom.Brush(cell.IsEmpty ? "Muted" : "Ink"),
                // Room for the clear button in the corner.
                Margin = !pick && !cell.IsEmpty ? new Thickness(4, 12, 4, 0) : new Thickness(4, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Control content = text;
            if (!pick && !cell.IsEmpty && clear is not null)
            {
                Button x = Icons.Button(Icons.Close, "Clear this cell", "ClearCell");
                x.FontSize = 9;
                x.Width = 18;
                x.Height = 16;
                x.HorizontalAlignment = HorizontalAlignment.Right;
                x.VerticalAlignment = VerticalAlignment.Top;
                x.Click += (_, e) => { e.Handled = true; clear(cell); };
                content = new Panel { Children = { text, x } };
            }
            var button = new Button
            {
                Content = content,
                Margin = new Thickness(2),
                Padding = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = pick || !cell.IsEmpty,
                // The cell being swapped: marked, not choosable.
                IsEnabled = cell.Ref != highlight,
                Tag = cell,
                Classes = { "mapcell" },
            };
            button.Classes.Set("empty", cell.IsEmpty);
            button.Classes.Set("swapping", cell.Ref == highlight);
            if (pick)
                button.Click += (_, _) => chosen(cell);
            grid.Children.Add(button);
        }
        Children.Add(grid);
    }
}
