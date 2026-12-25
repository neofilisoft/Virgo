using Microsoft.Xna.Framework;

namespace Virgo.Core.Assets;

public sealed class SpriteSheet
{
    public int Width { get; }
    public int Height { get; }
    public int CellWidth { get; }
    public int CellHeight { get; }
    public SpriteSheet(int width, int height, int cellWidth, int cellHeight)
    {
        if (width <= 0 || height <= 0 || cellWidth <= 0 || cellHeight <= 0 || width % cellWidth != 0 || height % cellHeight != 0)
            throw new ArgumentOutOfRangeException(nameof(cellWidth), "Sheet dimensions must be positive and evenly divisible by cell size.");
        Width = width; Height = height; CellWidth = cellWidth; CellHeight = cellHeight;
    }
    public Rectangle Region(int column, int row)
    {
        if ((uint)column >= Width / CellWidth || (uint)row >= Height / CellHeight) throw new ArgumentOutOfRangeException(nameof(column));
        return new Rectangle(column * CellWidth, row * CellHeight, CellWidth, CellHeight);
    }
}
