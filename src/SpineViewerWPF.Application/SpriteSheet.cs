using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using SpineViewerWPF.Core;

namespace SpineViewerWPF.Application;

// TASK-081: equal cells in reading order on one transparent image.
internal sealed class SpriteSheet
{
    private const int MaxSide = 16384;
    private readonly byte[] pixels;

    private SpriteSheet(int frameWidth, int frameHeight, int frameCount, int columns)
    {
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
        FrameCount = frameCount;
        Columns = columns;
        Rows = RowCount(frameCount, columns);
        pixels = new byte[checked(Width * Height * 4)];
    }

    public int FrameWidth { get; }
    public int FrameHeight { get; }
    public int FrameCount { get; }
    public int Columns { get; }
    public int Rows { get; }
    public int Width => Columns * FrameWidth;
    public int Height => Rows * FrameHeight;

    // The grid with the shortest longest side, then the fewest empty cells.
    public static SpriteSheet Create(int frameWidth, int frameHeight, int frameCount, long maxPixels)
    {
        var best = Enumerable.Range(1, frameCount)
            .Select(columns => (Columns: columns, Width: (long)columns * frameWidth, Height: (long)RowCount(frameCount, columns) * frameHeight))
            .Where(grid => grid.Width <= MaxSide && grid.Height <= MaxSide && grid.Width * grid.Height <= maxPixels)
            .OrderBy(grid => Math.Max(grid.Width, grid.Height))
            .ThenBy(grid => grid.Width * grid.Height)
            .ThenByDescending(grid => grid.Columns)
            .FirstOrDefault();
        if (best.Columns == 0)
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"{frameCount} frames of {frameWidth} x {frameHeight} do not fit one sprite sheet (at most {maxPixels} pixels and {MaxSide} per side). Lower the export scale or size, the FPS, or the range."));
        return new SpriteSheet(frameWidth, frameHeight, frameCount, best.Columns);
    }

    public void Place(int index, RenderedFrame frame)
    {
        if (frame.Width != FrameWidth || frame.Height != FrameHeight)
            throw new InvalidDataException("Sprite sheet frames must have one size.");
        var (x, y) = Cell(index);
        for (var row = 0; row < FrameHeight; row++)
            Buffer.BlockCopy(frame.Bgra32, row * FrameWidth * 4, pixels, ((y + row) * Width + x) * 4, FrameWidth * 4);
    }

    public RenderedFrame ToFrame() => new(Width, Height, pixels);

    // The common "JSON hash" atlas layout, with a duration in milliseconds per
    // frame and the frame order under "animations".
    public byte[] ToJson(string name, string imageFileName, float framesPerSecond)
    {
        var digits = "D" + Math.Max(4, FrameCount.ToString(CultureInfo.InvariantCulture).Length);
        string FrameName(int index) => $"{name}-{index.ToString(digits, CultureInfo.InvariantCulture)}";
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteStartObject("frames");
            for (var index = 0; index < FrameCount; index++)
            {
                var (x, y) = Cell(index);
                json.WriteStartObject(FrameName(index));
                WriteRectangle(json, "frame", x, y);
                json.WriteBoolean("rotated", false);
                json.WriteBoolean("trimmed", false);
                WriteRectangle(json, "spriteSourceSize", 0, 0);
                WriteSize(json, "sourceSize", FrameWidth, FrameHeight);
                json.WriteNumber("duration", Math.Round(1000d / framesPerSecond, 3));
                json.WriteEndObject();
            }
            json.WriteEndObject();
            json.WriteStartObject("animations");
            json.WriteStartArray(name);
            for (var index = 0; index < FrameCount; index++) json.WriteStringValue(FrameName(index));
            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteStartObject("meta");
            json.WriteString("app", "SpineViewerWPF");
            json.WriteString("image", imageFileName);
            json.WriteString("format", "RGBA8888");
            WriteSize(json, "size", Width, Height);
            json.WriteString("scale", "1");
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    private static int RowCount(int frameCount, int columns) => (frameCount + columns - 1) / columns;

    private (int X, int Y) Cell(int index) => (index % Columns * FrameWidth, index / Columns * FrameHeight);

    private void WriteRectangle(Utf8JsonWriter json, string name, int x, int y)
    {
        json.WriteStartObject(name);
        json.WriteNumber("x", x);
        json.WriteNumber("y", y);
        json.WriteNumber("w", FrameWidth);
        json.WriteNumber("h", FrameHeight);
        json.WriteEndObject();
    }

    private static void WriteSize(Utf8JsonWriter json, string name, int width, int height)
    {
        json.WriteStartObject(name);
        json.WriteNumber("w", width);
        json.WriteNumber("h", height);
        json.WriteEndObject();
    }
}
