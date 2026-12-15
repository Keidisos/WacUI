namespace WacUI.Interop;

/// <summary>A rectangle in physical (device) pixels. Right and Bottom are exclusive.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    /// <summary>True if both rectangles share a non-empty area (touching edges do not count).</summary>
    public bool Intersects(PixelRect other) =>
        !IsEmpty && !other.IsEmpty
        && Left < other.Right && other.Left < Right
        && Top < other.Bottom && other.Top < Bottom;

    public PixelRect Offset(int dx, int dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);

    public override string ToString() => $"({Left},{Top})-({Right},{Bottom}) {Width}x{Height}";
}
