using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ZiapStudio.Core.Fusion.Appearance;

/// <summary>Premultiplied BGRA pixels of a whole sheet.</summary>
public sealed record AppearanceBitmap(byte[] Pixels, int Width, int Height);

/// <summary>
/// A raster layer of an Aseprite file. <see cref="Path"/> joins group and layer names with "/";
/// <see cref="Sheet"/> lays the frames out as the game does: five columns, four directions.
/// </summary>
public sealed record AsepriteLayer(string Path, int Order, bool Visible, AppearanceBitmap Sheet)
{
    /// <summary>Every frame at canvas size, premultiplied BGRA.</summary>
    public IReadOnlyList<byte[]> Frames { get; init; } = [];
}

public sealed record AsepriteTag(string Name, int From, int To);

public sealed record AsepriteFile(
    int Width, int Height, int FrameCount, IReadOnlyList<AsepriteLayer> Layers, IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<AsepriteTag> Tags { get; init; } = [];
    public IReadOnlyList<int> DurationsMs { get; init; } = [];
}

/// <summary>
/// Reader for the documented .aseprite/.ase format, limited to what character sheets need:
/// raster layers, groups, linked and compressed cels, RGBA, grayscale and indexed colour.
/// Never writes: the artist's file stays untouched.
/// </summary>
public static class AsepriteReader
{
    public const int Columns = 5;
    public const int Rows = 4;
    private const int MaxCanvas = 1024;
    private const int MaxFrames = 512;

    private sealed record Layer(string Path, bool Visible, bool Raster, int Opacity);
    private sealed record Cel(int X, int Y, int Opacity, int Width, int Height, byte[]? Pixels, int LinkedFrame);

    public static AsepriteFile Read(byte[] data)
    {
        try { return Parse(data); }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException
            or ArgumentException or OverflowException or KeyNotFoundException)
        { throw new InvalidDataException("File Aseprite danneggiato o troncato.", exception); }
    }

    private static AsepriteFile Parse(byte[] data)
    {
        if (data.Length < 128 || U16(data, 4) != 0xA5E0) throw new InvalidDataException("Non è un file Aseprite.");
        int frameCount = U16(data, 6), width = U16(data, 8), height = U16(data, 10), depth = U16(data, 12);
        if (width is 0 or > MaxCanvas || height is 0 or > MaxCanvas || frameCount is 0 or > MaxFrames)
            throw new InvalidDataException($"Dimensioni non gestite: {width}×{height}, {frameCount} fotogrammi.");
        if (depth is not (8 or 16 or 32)) throw new InvalidDataException($"Profondità colore non gestita: {depth}.");
        var layerOpacityValid = (U32(data, 14) & 1) != 0;
        var transparent = data[28];

        var layers = new List<Layer>();
        var groups = new List<(string Name, bool Visible)>();
        var palette = new byte[256 * 4];
        var cels = new Dictionary<(int Frame, int Layer), Cel>();
        var warnings = new List<string>();
        var tags = new List<AsepriteTag>();
        var durations = new List<int>();
        var offset = 128;
        for (var frame = 0; frame < frameCount; frame++)
        {
            var size = checked((int)U32(data, offset));
            if (U16(data, offset + 4) != 0xF1FA || size < 16) throw new InvalidDataException("Fotogramma non valido.");
            durations.Add(U16(data, offset + 8));
            var count = (int)U32(data, offset + 12);
            if (count == 0) count = U16(data, offset + 6);
            var chunk = offset + 16;
            for (var i = 0; i < count; i++)
            {
                var chunkSize = checked((int)U32(data, chunk));
                if (chunkSize < 6) throw new InvalidDataException("Blocco non valido.");
                var type = U16(data, chunk + 4);
                var body = chunk + 6;
                if (type == 0x2004) ReadLayer(body);
                else if (type == 0x2005) ReadCel(frame, body, chunk + chunkSize);
                else if (type == 0x2019) ReadPalette(body);
                else if (type == 0x2018) ReadTags(body);
                chunk += chunkSize;
            }
            offset += size;
        }

        var bytesPerPixel = depth / 8;
        var result = new List<AsepriteLayer>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < layers.Count; index++)
        {
            var layer = layers[index];
            if (!layer.Raster) continue;
            var frames = new byte[frameCount][];
            for (var frame = 0; frame < frameCount; frame++) Draw(frames[frame] = new byte[width * height * 4], frame, index, layer.Opacity);
            // The Move layout: the first twenty frames, five per direction.
            var sheet = new byte[width * Columns * height * Rows * 4];
            for (var frame = 0; frame < Math.Min(frameCount, Columns * Rows); frame++)
            for (var y = 0; y < height; y++)
                Array.Copy(frames[frame], y * width * 4, sheet,
                    ((frame / Columns * height + y) * width * Columns + frame % Columns * width) * 4, width * 4);
            var path = layer.Path;
            seen[path] = seen.GetValueOrDefault(path) + 1;
            if (seen[path] > 1)
            {
                path = $"{path} ({seen[path]})";
                warnings.Add($"Due livelli si chiamano «{layer.Path}»: il secondo diventa «{path}».");
            }
            result.Add(new(path, index, layer.Visible, new(sheet, width * Columns, height * Rows)) { Frames = frames });
        }
        return new(width, height, frameCount, result, warnings) { Tags = tags, DurationsMs = durations };

        void ReadTags(int at)
        {
            var total = U16(data, at);
            var position = at + 10;
            for (var i = 0; i < total; i++)
            {
                var length = U16(data, position + 17);
                tags.Add(new(Encoding.UTF8.GetString(data, position + 19, length).Trim(), U16(data, position), U16(data, position + 2)));
                position += 19 + length;
            }
        }

        void ReadLayer(int at)
        {
            int flags = U16(data, at), kind = U16(data, at + 2), level = U16(data, at + 4), blend = U16(data, at + 10);
            var name = Encoding.UTF8.GetString(data, at + 18, U16(data, at + 16)).Trim();
            while (groups.Count > level) groups.RemoveAt(groups.Count - 1);
            var path = string.Join("/", groups.Select(group => group.Name).Append(name));
            var visible = (flags & 1) != 0 && groups.All(group => group.Visible);
            if (kind == 1) groups.Add((name, (flags & 1) != 0));
            if (kind == 2) warnings.Add($"«{path}» è un livello tilemap: non viene letto.");
            if (kind == 0 && blend != 0) warnings.Add($"«{path}» usa un metodo di fusione non Normale: qui è disegnato come Normale.");
            layers.Add(new(path, visible, kind == 0, layerOpacityValid ? data[at + 12] : 255));
        }

        void ReadCel(int frame, int at, int end)
        {
            int layer = U16(data, at), x = S16(data, at + 2), y = S16(data, at + 4), opacity = data[at + 6], type = U16(data, at + 7);
            var content = at + 16;
            if (type == 1) { cels[(frame, layer)] = new(x, y, opacity, 0, 0, null, U16(data, content)); return; }
            if (type is not (0 or 2)) return;
            int w = U16(data, content), h = U16(data, content + 2);
            if (w > MaxCanvas * 2 || h > MaxCanvas * 2) throw new InvalidDataException("Cella troppo grande.");
            var pixels = new byte[w * h * (depth / 8)];
            if (type == 0) data.AsSpan(content + 4, pixels.Length).CopyTo(pixels);
            else
            {
                using var compressed = new MemoryStream(data, content + 4, end - content - 4, writable: false);
                using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
                zlib.ReadExactly(pixels);
            }
            cels[(frame, layer)] = new(x, y, opacity, w, h, pixels, -1);
        }

        void ReadPalette(int at)
        {
            int first = (int)U32(data, at + 4), last = (int)U32(data, at + 8), position = at + 20;
            for (var index = first; index <= last; index++)
            {
                var flags = U16(data, position);
                if (index is >= 0 and < 256) data.AsSpan(position + 2, 4).CopyTo(palette.AsSpan(index * 4));
                position += 6;
                if ((flags & 1) != 0) position += 2 + U16(data, position);
            }
        }

        void Draw(byte[] canvas, int frame, int layer, int layerOpacity)
        {
            if (!cels.TryGetValue((frame, layer), out var cel)) return;
            var source = cel.Pixels is null ? cels[(cel.LinkedFrame, layer)] : cel;
            if (source.Pixels is null) return;
            for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
            {
                int targetX = cel.X + x, targetY = cel.Y + y;
                if (targetX < 0 || targetY < 0 || targetX >= width || targetY >= height) continue;
                var at = (y * source.Width + x) * bytesPerPixel;
                int red, green, blue, alpha;
                if (depth == 32)
                    (red, green, blue, alpha) = (source.Pixels[at], source.Pixels[at + 1], source.Pixels[at + 2], source.Pixels[at + 3]);
                else if (depth == 16)
                    (red, green, blue, alpha) = (source.Pixels[at], source.Pixels[at], source.Pixels[at], source.Pixels[at + 1]);
                else
                {
                    var index = source.Pixels[at];
                    var entry = index * 4;
                    (red, green, blue, alpha) = (palette[entry], palette[entry + 1], palette[entry + 2],
                        index == transparent ? 0 : palette[entry + 3]);
                }
                alpha = alpha * cel.Opacity * layerOpacity / (255 * 255);
                if (alpha == 0) continue;
                var target = (targetY * width + targetX) * 4;
                canvas[target] = (byte)(blue * alpha / 255);
                canvas[target + 1] = (byte)(green * alpha / 255);
                canvas[target + 2] = (byte)(red * alpha / 255);
                canvas[target + 3] = (byte)alpha;
            }
        }
    }

    private static ushort U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
    private static short S16(byte[] data, int at) => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at));
    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
}
