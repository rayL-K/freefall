namespace Freefall.Core;

/// <summary>
/// Change detection for screen frames: 256 x 160 luma sample grid.
/// Mirrors FreefallClient/FrameGate.swift.
/// </summary>
public sealed class FrameGate
{
    public const int Cols = 256;
    public const int Rows = 160;

    public int Threshold { get; set; }
    public byte[]? Last { get; private set; }

    public FrameGate(int threshold = 6)
    {
        Threshold = threshold;
    }

    /// <summary>Sample a BT.601 luma grid from 32-bit BGRA pixels.</summary>
    public static byte[] SampleGridBgra(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        var outGrid = new byte[Cols * Rows];
        if (width <= 0 || height <= 0 || stride < width * 4)
        {
            return outGrid;
        }
        var xOffsets = new int[Cols];
        for (var c = 0; c < Cols; c++)
        {
            xOffsets[c] = Math.Min(width - 1, (c * width + width / 2) / Cols) * 4;
        }
        for (var r = 0; r < Rows; r++)
        {
            var rowIdx = Math.Min(height - 1, (r * height + height / 2) / Rows);
            var rowOffset = rowIdx * stride;
            for (var c = 0; c < Cols; c++)
            {
                var o = rowOffset + xOffsets[c];
                // BGRA layout: B=o+0, G=o+1, R=o+2
                outGrid[r * Cols + c] = (byte)((pixels[o] * 29 + pixels[o + 1] * 150 + pixels[o + 2] * 77) >> 8);
            }
        }
        return outGrid;
    }

    public int[]? Feed(byte[] grid, int width, int height)
    {
        var prev = Last;
        Last = grid;
        if (prev is null || prev.Length != grid.Length)
        {
            return [0, 0, width, height];
        }
        int minC = int.MaxValue, minR = int.MaxValue, maxC = -1, maxR = -1;
        for (var i = 0; i < grid.Length; i++)
        {
            if (Math.Abs(grid[i] - prev[i]) > Threshold)
            {
                var r = i / Cols;
                var c = i % Cols;
                if (c < minC) minC = c;
                if (c > maxC) maxC = c;
                if (r < minR) minR = r;
                if (r > maxR) maxR = r;
            }
        }
        if (maxC < 0)
        {
            return null;
        }
        var cw = (double)width / Cols;
        var rh = (double)height / Rows;
        var x = (int)(minC * cw);
        var y = (int)(minR * rh);
        return [x, y, Math.Max(1, (int)((maxC + 1) * cw) - x), Math.Max(1, (int)((maxR + 1) * rh) - y)];
    }

    public void Reset() => Last = null;
}
