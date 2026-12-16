using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

// The compact strip uses three equal columns. In a tall strip give each band
// its own row, keeping the original label, slider, readout and tab order.
internal sealed class EqLayout
{
    private readonly Grid grid;
    private readonly (UIElement element, int row, int column)[] cells;
    private readonly GridLength[] heights, widths;
    private bool rotary, stacked;

    internal EqLayout(Grid cellsGrid)
    {
        grid = cellsGrid;
        cells = grid.Children.Cast<UIElement>().Where(e => Grid.GetRow(e) < 3)
            .Select(e => (e, Grid.GetRow(e), Grid.GetColumn(e))).ToArray();
        heights = grid.RowDefinitions.Select(r => r.Height).ToArray();
        widths = grid.ColumnDefinitions.Select(c => c.Width).ToArray();
        grid.SizeChanged += (_, _) => Arrange();
    }

    internal void Present(bool knobs)
    {
        rotary = knobs;
        Arrange();
    }

    private void Arrange()
    {
        bool next = rotary && grid.ActualHeight >= 130;
        if (next == stacked) return;
        stacked = next;
        for (int i = 0; i < 3; i++)
        {
            grid.RowDefinitions[i].Height = stacked ? new GridLength(1, GridUnitType.Star) : heights[i];
            grid.ColumnDefinitions[i].Width = stacked ? new GridLength(i == 0 ? 21 : i == 1 ? 28 : 18) : widths[i];
        }
        foreach (var (element, row, column) in cells)
        {
            Grid.SetRow(element, stacked ? column : row);
            Grid.SetColumn(element, stacked ? row : column);
            if (element is TextBlock)
            {
                if (stacked) element.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                else element.ClearValue(FrameworkElement.VerticalAlignmentProperty);
            }
        }
    }
}
