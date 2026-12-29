using System.Buffers.Binary;
using System.IO;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FastCraft3D.Io;

/// <summary>What of a point the app has a use for: where it is, in the file's own steps, and what it is marked as.</summary>
internal readonly record struct LazPoint(int X, int Y, int Z, byte Class);

/// <summary>
/// The points of a LAZ file: LAS with its points packed by LASzip.
///
/// Written to follow LASzip and laz-perf (both Apache 2.0, see THIRD-PARTY-NOTICES.md), reading only,
/// and only what terrain wants. The points come in chunks that each start afresh, so a chunk can be read
/// by itself and several at once.
///
/// Two ways of packing are in use. Up to point format 5 all of a point's fields are in one stream, so the
/// time and the color have to be read to get past them. From format 6 each field has a stream of its own,
/// and all but three are left alone.
/// </summary>
internal sealed class LazPoints
{
    /// <summary>Where a chunk's bytes are, and how many points they hold.</summary>
    internal readonly record struct Chunk(long Offset, int Bytes, int Points);

    // What LASzip calls the parts a point is made of.
    private const int Bytes = 0, Point10 = 6, Time = 7, Color = 8, Wave = 9, Point14 = 10, Color14 = 11, ColorNir14 = 12, Wave14 = 13, Bytes14 = 14;

    /// <summary>More than any file has in one chunk, and few enough to hold: 50,000 is usual.</summary>
    private const int MostInAChunk = 50_000_000;

    private readonly record struct Item(int Type, int Size, int Version);

    private readonly string _path;
    private readonly Item[] _items;
    private readonly int _recordLength;

    public IReadOnlyList<Chunk> Chunks { get; }

    public long Count { get; }

    /// <summary>Reads how the points are packed, and where. The numbers are those of the LAS header, which is as ever.</summary>
    public LazPoints(string path, SafeFileHandle file, int headerSize, int records, long offset, int recordLength, long points)
    {
        _path = path;
        _recordLength = recordLength;
        long length = RandomAccess.GetLength(file);

        var about = Packing(file, headerSize, records, Math.Min(offset, length)) ?? throw Damaged("it does not say how its points are packed");
        int compressor = BinaryPrimitives.ReadUInt16LittleEndian(about);
        uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(about.AsSpan(12));
        int items = BinaryPrimitives.ReadUInt16LittleEndian(about.AsSpan(32));
        if (about.Length < 34 + 6 * items || items == 0) throw Damaged("it does not say how its points are packed");

        int At(int i, int k) => BinaryPrimitives.ReadUInt16LittleEndian(about.AsSpan(34 + 6 * i + 2 * k));
        _items = [.. Enumerable.Range(0, items).Select(i => new Item(At(i, 0), At(i, 1), At(i, 2)))];

        // Compressor 1 packed the whole file in one go, and its parts were of version 1: LASzip's
        // first year or two. Compressor 2 is what was used up to point format 5, and 3 is the layered one.
        bool layered = _items[0].Type == Point14;
        bool known = layered
            ? compressor == 3 && _items.All(i => i.Version is 3 or 4 && i.Type is Point14 or Color14 or ColorNir14 or Wave14 or Bytes14)
            : compressor == 2 && _items[0].Type == Point10 && _items.All(i => i.Version == 2 && i.Type is Point10 or Time or Color or Bytes);
        if (!known) throw Unread(_items.Any(i => i.Type is Wave) ? "it has the laser's whole waveforms in it" : "it was packed by an early LASzip");
        if (_items.Sum(i => i.Size) != recordLength) throw Damaged("its parts do not add up to a point");

        Chunks = Table(file, length, offset, chunkSize, points);
        Count = Chunks.Sum(c => (long)c.Points);
    }

    /// <summary>LASzip's own record among those after the header, or nothing.</summary>
    private static byte[]? Packing(SafeFileHandle file, int headerSize, int records, long end)
    {
        var head = new byte[54];
        long at = headerSize;
        for (int n = 0; n < records && at + head.Length <= end; n++)
        {
            if (RandomAccess.Read(file, head, at) < head.Length) return null;
            int size = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(20));
            at += head.Length;
            if (BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(18)) == 22204
                && Encoding.ASCII.GetString(head, 2, 16).StartsWith("laszip encoded", StringComparison.Ordinal))
            {
                var data = new byte[size];
                return size >= 34 && RandomAccess.Read(file, data, at) == size ? data : null;
            }

            at += size;
        }

        return null;
    }

    /// <summary>The table of the chunks, which stands after them and is packed too.</summary>
    private List<Chunk> Table(SafeFileHandle file, long length, long offset, uint chunkSize, long points)
    {
        long Long(long at)
        {
            Span<byte> b = stackalloc byte[8];
            return at >= 0 && RandomAccess.Read(file, b, at) == 8 ? BinaryPrimitives.ReadInt64LittleEndian(b) : -1;
        }

        long table = Long(offset);
        // A program that could not go back to fill it in, writing to a pipe, puts it at the very end instead.
        if (table == -1) table = Long(length - 8);
        if (table < offset + 8 || table + 8 > length) throw Damaged("the list of its chunks is missing, as when a download stops short");

        long head = Long(table);
        long count = head >>> 32;
        if ((uint)head != 0 || count > points || count > length - offset) throw Damaged("the list of its chunks makes no sense");
        if (count == 0) return [];

        // A chunk takes a few bytes here; nine is the most two numbers can.
        var packed = new byte[(int)Math.Min(length - table - 8, 16 + count * 10)];
        int got = RandomAccess.Read(file, packed, table + 8);

        var chunks = new List<Chunk>((int)count);
        try
        {
            var from = new Decoder(packed, 0, got);
            var number = new Number(32, 2);
            bool uneven = chunkSize is 0 or uint.MaxValue;
            int lastCount = 0, lastBytes = 0;
            long at = offset + 8, left = points;

            for (long n = 0; n < count; n++)
            {
                if (uneven) lastCount = number.Read(from, lastCount, 0);
                lastBytes = number.Read(from, lastBytes, 1);
                long holds = Math.Min(left, uneven ? (uint)lastCount : chunkSize);
                if (holds > MostInAChunk) throw Damaged("a chunk says it holds more points than can be");
                if (lastBytes < 0 || at + lastBytes > table) throw Damaged("a chunk goes on past the end");

                if (holds > 0) chunks.Add(new Chunk(at, lastBytes, (int)holds));
                at += lastBytes;
                left -= holds;
            }
        }
        catch (IndexOutOfRangeException) { throw Damaged("the list of its chunks makes no sense"); }

        return chunks;
    }

    /// <summary>All the points of a chunk, in order.</summary>
    public LazPoint[] Read(SafeFileHandle file, Chunk chunk)
    {
        var data = new byte[chunk.Bytes];
        int got = 0;
        while (got < data.Length && RandomAccess.Read(file, data.AsSpan(got), chunk.Offset + got) is > 0 and var more) got += more;
        if (got < data.Length || data.Length < _recordLength) throw Damaged("a chunk goes on past the end");

        // Damage inside a chunk shows only as nonsense: a symbol outside its table, or the stream run dry.
        try { return _items[0].Type == Point14 ? Layered(data, chunk.Points) : Mixed(data, chunk.Points); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException) { throw Damaged("a chunk of it does not unpack"); }
    }

    private InvalidDataException Damaged(string why) => new($"{Path.GetFileName(_path)} is a damaged LAZ file: {why}.");

    private InvalidDataException Unread(string why) => new(
        $"{Path.GetFileName(_path)} is packed in a way 3DFastCraft does not read: {why}.\n\n"
        + "Save it as plain LAS first: CloudCompare does it with Save as, and LAStools with las2las -i file.laz -o file.las.");

    // ---- Up to point format 5: everything in one stream --------------------------------------------

    private LazPoint[] Mixed(byte[] data, int count)
    {
        var points = new LazPoint[count];

        // The first point is written out as it is, and the stream begins after it.
        var from = new Decoder(data, _recordLength, data.Length);
        var readers = new List<Action>();
        var place = new Old(data);
        int at = 20;
        foreach (var item in _items.Skip(1))
        {
            switch (item.Type)
            {
                case Time:
                    var time = new Clock(BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(at)));
                    readers.Add(() => time.Read(from));
                    break;
                case Color:
                    var color = new Rgb(data.AsSpan(at));
                    readers.Add(() => color.Read(from));
                    break;
                default:
                    var models = Enumerable.Range(0, item.Size).Select(_ => new Model(256)).ToArray();
                    readers.Add(() => { foreach (var m in models) from.Symbol(m); });
                    break;
            }

            at += item.Size;
        }

        var rest = readers.ToArray();
        points[0] = place.Point;
        for (int n = 1; n < count; n++)
        {
            points[n] = place.Next(from);
            foreach (var read in rest) read();
        }

        return points;
    }

    /// <summary>The part every point has, as it was up to format 5: place, returns, class, and what goes with them.</summary>
    private sealed class Old
    {
        // Which of the returns a point is, of how many, folded into the few kinds that behave alike.
        // Every pair has a place, also those that cannot be: some files number the returns from 0.
        private static readonly byte[,] Kind =
        {
            { 15, 14, 13, 12, 11, 10, 9, 8 }, { 14, 0, 1, 3, 6, 10, 10, 9 }, { 13, 1, 2, 4, 7, 11, 11, 10 }, { 12, 3, 4, 5, 8, 12, 12, 11 },
            { 11, 6, 7, 8, 9, 13, 13, 12 }, { 10, 10, 11, 12, 13, 14, 14, 13 }, { 9, 10, 11, 12, 13, 14, 15, 14 }, { 8, 9, 10, 11, 12, 13, 14, 15 }
        };

        private readonly Model _changed = new(64);
        private readonly Model?[] _bits = new Model?[256], _class = new Model?[256], _user = new Model?[256];
        private readonly Model[] _angle = [new(256), new(256)];
        private readonly Number _intensity = new(16, 4), _source = new(16, 1), _dx = new(32, 2), _dy = new(32, 22), _z = new(32, 20);
        private readonly Median[] _medianX = Medians(16), _medianY = Medians(16);
        private readonly int[] _heights = new int[8], _intensities = new int[16];

        private int _px, _py, _pz, _flags, _classes, _userData, _sourceId;

        public Old(ReadOnlySpan<byte> first)
        {
            _px = BinaryPrimitives.ReadInt32LittleEndian(first);
            _py = BinaryPrimitives.ReadInt32LittleEndian(first[4..]);
            _pz = BinaryPrimitives.ReadInt32LittleEndian(first[8..]);
            _flags = first[14];
            _classes = first[15];
            _userData = first[17];
            _sourceId = BinaryPrimitives.ReadUInt16LittleEndian(first[18..]);
        }

        public LazPoint Point => new(_px, _py, _pz, (byte)(_classes & 0x1F));

        public LazPoint Next(Decoder from)
        {
            int changed = from.Symbol(_changed);
            if ((changed & 32) != 0) _flags = from.Symbol(_bits[_flags] ??= new Model(256));

            int r = _flags & 7, n = _flags >> 3 & 7, kind = Kind[n, r], level = Math.Abs(n - r), only = n == 1 ? 1 : 0;

            if ((changed & 16) != 0) _intensities[kind] = _intensity.Read(from, _intensities[kind], Math.Min(kind, 3));
            if ((changed & 8) != 0) _classes = from.Symbol(_class[_classes] ??= new Model(256));
            if ((changed & 4) != 0) from.Symbol(_angle[_flags >> 6 & 1]);
            if ((changed & 2) != 0) _userData = from.Symbol(_user[_userData] ??= new Model(256));
            if ((changed & 1) != 0) _sourceId = _source.Read(from, _sourceId, 0);

            int dx = _dx.Read(from, _medianX[kind].Value, only);
            _medianX[kind].Add(dx);
            _px += dx;

            int dy = _dy.Read(from, _medianY[kind].Value, only + (_dx.Bits < 20 ? _dx.Bits & ~1 : 20));
            _medianY[kind].Add(dy);
            _py += dy;

            int bits = (_dx.Bits + _dy.Bits) / 2;
            _pz = _heights[level] = _z.Read(from, _heights[level], only + (bits < 18 ? bits & ~1 : 18));
            return Point;
        }
    }

    /// <summary>The time of a point. Of no use here, but in the way: its bits lie between those that are.</summary>
    private sealed class Clock(long first)
    {
        private const int Multiples = 500, Least = -10, Same = Multiples - Least + 1, Full = Same + 1;

        private readonly Model _afterNone = new(6), _multiple = new(Multiples - Least + 6);
        private readonly Number _step = new(32, 9);
        private readonly long[] _time = [first, 0, 0, 0];
        private readonly int[] _difference = new int[4], _extremes = new int[4];
        private int _last, _next;

        public void Read(Decoder from)
        {
            // Up to four flight lines are followed at a time. Turning to another says so and then goes on as usual.
            while (true)
            {
                if (_difference[_last] == 0)
                {
                    int what = from.Symbol(_afterNone);
                    if (what > 2) { _last = _last + what - 2 & 3; continue; }

                    if (what == 1)
                    {
                        _difference[_last] = _step.Read(from, 0, 0);
                        _time[_last] += _difference[_last];
                        _extremes[_last] = 0;
                    }
                    else if (what == 2) Anew(from);

                    return;
                }

                int m = from.Symbol(_multiple);
                if (m > Full) { _last = _last + m - Full & 3; continue; }

                if (m == Full) Anew(from);
                else if (m == 1)
                {
                    _time[_last] += _step.Read(from, _difference[_last], 1);
                    _extremes[_last] = 0;
                }
                else if (m < Same)
                {
                    int by = m <= Multiples ? m : Math.Max(Multiples - m, Least);
                    int context = m == 0 ? 7 : m < 10 ? 2 : m < Multiples ? 3 : m == Multiples ? 4 : by > Least ? 5 : 6;
                    int step = _step.Read(from, by * _difference[_last], context);
                    _time[_last] += step;

                    // Four steps in a row far from the usual one, and it becomes the usual one.
                    if (context is 4 or 6 or 7 && ++_extremes[_last] > 3)
                    {
                        _difference[_last] = step;
                        _extremes[_last] = 0;
                    }
                }

                return;
            }
        }

        private void Anew(Decoder from)
        {
            _next = _next + 1 & 3;
            long high = _step.Read(from, (int)(_time[_last] >> 32), 8);
            _time[_next] = high << 32 | from.Raw32();
            _last = _next;
            _difference[_last] = _extremes[_last] = 0;
        }
    }

    /// <summary>The color of a point, in the way as the time is.</summary>
    private sealed class Rgb
    {
        private readonly Model _used = new(128);
        private readonly Model[] _parts = [new(256), new(256), new(256), new(256), new(256), new(256)];
        private int _r, _g, _b;

        public Rgb(ReadOnlySpan<byte> first)
        {
            _r = BinaryPrimitives.ReadUInt16LittleEndian(first);
            _g = BinaryPrimitives.ReadUInt16LittleEndian(first[2..]);
            _b = BinaryPrimitives.ReadUInt16LittleEndian(first[4..]);
        }

        public void Read(Decoder from)
        {
            int used = from.Symbol(_used);

            int Part(int n, int guess, int old) => (used & 1 << n) != 0 ? from.Symbol(_parts[n]) + Math.Clamp(guess, 0, 255) & 255 : old;

            int redLow = Part(0, _r & 255, _r & 255), redHigh = Part(1, _r >> 8, _r >> 8);
            int red = redHigh << 8 | redLow;

            // Gray, which has nothing more to say.
            if ((used & 64) == 0) { _r = _g = _b = red; return; }

            int step = redLow - (_r & 255);
            int greenLow = Part(2, step + (_g & 255), _g & 255);
            int blueLow = Part(4, (step + greenLow - (_g & 255)) / 2 + (_b & 255), _b & 255);

            step = redHigh - (_r >> 8);
            int greenHigh = Part(3, step + (_g >> 8), _g >> 8);
            int blueHigh = Part(5, (step + greenHigh - (_g >> 8)) / 2 + (_b >> 8), _b >> 8);

            (_r, _g, _b) = (red, greenHigh << 8 | greenLow, blueHigh << 8 | blueLow);
        }
    }

    // ---- From point format 6: a stream for each field -----------------------------------------------

    private LazPoint[] Layered(byte[] data, int count)
    {
        var points = new LazPoint[count];
        var first = new New(data);
        points[0] = first.Point;
        if (count == 1) return points;

        // After the first point, as it is: how many points, how long each stream is, and the streams.
        // The place across comes first of them, then the height and the class, and nothing else is wanted.
        int streams = _items.Sum(i => i.Type switch { Point14 => 9, ColorNir14 => 2, Bytes14 => i.Size, _ => 1 });
        int sizes = _recordLength + 4, at = sizes + 4 * streams;

        Decoder? Stream(int n)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(sizes + 4 * n));
            int start = at;
            at = checked(at + size);
            if (size < 0 || at > data.Length) throw new IndexOutOfRangeException();
            // A field that never changes in the whole chunk has no stream.
            return size == 0 ? null : new Decoder(data, start, at);
        }

        var across = Stream(0) ?? throw new IndexOutOfRangeException();
        var height = Stream(1);
        var kind = Stream(2);

        // A scanner can have four channels, each going on from its own last point.
        var channels = new New?[4];
        int now = data[15] >> 4 & 3;
        channels[now] = first;
        for (int n = 1; n < count; n++)
        {
            var last = channels[now]!;
            int changed = last.Changed(across);
            if ((changed & 64) != 0) now = now + last.Turn(across) + 1 & 3;
            points[n] = (channels[now] ??= new New(last)).Next(changed, across, height, kind);
        }

        return points;
    }

    /// <summary>One channel's points, from format 6.</summary>
    private sealed class New
    {
        private static readonly byte[,] Kind =
        {
            { 0, 1, 2, 3, 4, 5, 3, 4, 4, 5, 5, 5, 5, 5, 5, 5 }, { 1, 0, 1, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3 },
            { 2, 1, 2, 4, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 3, 3 }, { 3, 3, 4, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4 },
            { 4, 3, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4 }, { 5, 3, 4, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4 },
            { 3, 3, 4, 4, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4 }, { 4, 3, 4, 4, 4, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4, 4 },
            { 4, 3, 4, 4, 4, 4, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4 }, { 5, 3, 4, 4, 4, 4, 4, 4, 4, 5, 4, 4, 4, 4, 4, 4 },
            { 5, 3, 4, 4, 4, 4, 4, 4, 4, 4, 5, 4, 4, 4, 4, 4 }, { 5, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 4, 4, 4 },
            { 5, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5, 4, 4 }, { 5, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5, 4 },
            { 5, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5, 5 }, { 5, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 5, 5 }
        };

        private readonly Model?[] _changed = new Model?[8], _of = new Model?[16], _which = new Model?[16], _class = new Model?[64];
        private readonly Model _turn = new(3), _whichSameTime = new(13);
        private readonly Number _dx = new(32, 2), _dy = new(32, 22), _z = new(32, 20);
        private readonly Median[] _medianX = Medians(12), _medianY = Medians(12);
        private readonly int[] _heights = new int[8];

        private int _px, _py, _pz, _r, _n, _classes;
        private bool _newTime;

        public New(ReadOnlySpan<byte> first)
        {
            _px = BinaryPrimitives.ReadInt32LittleEndian(first);
            _py = BinaryPrimitives.ReadInt32LittleEndian(first[4..]);
            _pz = BinaryPrimitives.ReadInt32LittleEndian(first[8..]);
            _r = first[14] & 15;
            _n = first[14] >> 4;
            _classes = first[16];
            Array.Fill(_heights, _pz);
        }

        /// <summary>A channel met for the first time goes on from the last point of the one before it.</summary>
        public New(New other)
        {
            (_px, _py, _pz, _r, _n, _classes) = (other._px, other._py, other._pz, other._r, other._n, other._classes);
            Array.Fill(_heights, _pz);
        }

        public LazPoint Point => new(_px, _py, _pz, (byte)_classes);

        public int Changed(Decoder from) =>
            from.Symbol(_changed[(_r == 1 ? 1 : 0) | (_r >= _n ? 2 : 0) | (_newTime ? 4 : 0)] ??= new Model(128));

        public int Turn(Decoder from) => from.Symbol(_turn);

        public LazPoint Next(int changed, Decoder across, Decoder? height, Decoder? kinds)
        {
            _newTime = (changed & 16) != 0;
            if ((changed & 4) != 0) _n = across.Symbol(_of[_n] ??= new Model(16));

            _r = (changed & 3) switch
            {
                0 => _r,
                1 => _r + 1 & 15,
                2 => _r - 1 & 15,
                _ => _newTime ? across.Symbol(_which[_r] ??= new Model(16)) : _r + across.Symbol(_whichSameTime) + 2 & 15
            };

            int only = _n == 1 ? 1 : 0, kind = Kind[_n, _r] << 1 | (_newTime ? 1 : 0);

            int dx = _dx.Read(across, _medianX[kind].Value, only);
            _medianX[kind].Add(dx);
            _px += dx;

            int dy = _dy.Read(across, _medianY[kind].Value, only | Math.Min(_dx.Bits, 20) & ~1);
            _medianY[kind].Add(dy);
            _py += dy;

            if (height is not null)
            {
                int level = Math.Min(Math.Abs(_n - _r), 7);
                _pz = _heights[level] = _z.Read(height, _heights[level], only | Math.Min((_dx.Bits + _dy.Bits) / 2, 18) & ~1);
            }

            if (kinds is not null) _classes = kinds.Symbol(_class[(_r == 1 && _r >= _n ? 1 : 0) | (_classes & 31) << 1] ??= new Model(256));
            return Point;
        }
    }

    // ---- What both are made of: an arithmetic decoder and its models --------------------------------

    private static Median[] Medians(int count) => [.. Enumerable.Range(0, count).Select(_ => new Median())];

    /// <summary>The middle of the last few values, near enough: a new one pushes out the least or the greatest by turns.</summary>
    private sealed class Median
    {
        private int _a, _b, _c, _d, _e;
        private bool _high = true;

        public int Value => _c;

        public void Add(int v)
        {
            if (_high)
            {
                if (v < _c)
                {
                    (_e, _d) = (_d, _c);
                    if (v < _a) (_c, _b, _a) = (_b, _a, v);
                    else if (v < _b) (_c, _b) = (_b, v);
                    else _c = v;
                }
                else
                {
                    if (v < _d) (_e, _d) = (_d, v);
                    else _e = v;
                    _high = false;
                }
            }
            else if (_c < v)
            {
                (_a, _b) = (_b, _c);
                if (_e < v) (_c, _d, _e) = (_d, _e, v);
                else if (_d < v) (_c, _d) = (_d, v);
                else _c = v;
            }
            else
            {
                if (_b < v) (_a, _b) = (_b, v);
                else _a = v;
                _high = true;
            }
        }
    }

    /// <summary>How often each symbol has come so far, which is what says how many bits the next one takes.</summary>
    private sealed class Model
    {
        public const int LengthShift = 15;
        private const uint MostCounted = 1 << LengthShift;

        public readonly uint[] Distribution, Counts;
        public readonly int[]? Table;
        public readonly int Symbols, Shift;
        public uint UntilUpdate;
        private uint _total, _cycle;

        public Model(int symbols)
        {
            Symbols = symbols;
            Distribution = new uint[symbols];
            Counts = new uint[symbols];
            Array.Fill(Counts, 1u);

            if (symbols > 16)
            {
                int bits = 3;
                while (symbols > 1 << bits + 2) bits++;
                Table = new int[(1 << bits) + 2];
                Shift = LengthShift - bits;
            }

            _cycle = (uint)symbols;
            Update();
            UntilUpdate = _cycle = (uint)(symbols + 6) >> 1;
        }

        public void Update()
        {
            if ((_total += _cycle) > MostCounted)
            {
                _total = 0;
                for (int n = 0; n < Counts.Length; n++) _total += Counts[n] = Counts[n] + 1 >> 1;
            }

            uint sum = 0, scale = 0x80000000u / _total;
            int s = 0;
            for (int k = 0; k < Distribution.Length; k++)
            {
                Distribution[k] = scale * sum >> 31 - LengthShift;
                sum += Counts[k];
                if (Table is null) continue;
                int w = (int)(Distribution[k] >> Shift);
                while (s < w) Table[++s] = k - 1;
            }

            if (Table is not null)
            {
                Table[0] = 0;
                while (s <= Table.Length - 2) Table[++s] = Symbols - 1;
            }

            _cycle = Math.Min(5 * _cycle >> 2, (uint)(Symbols + 6) << 3);
            UntilUpdate = _cycle;
        }
    }

    /// <summary>The same for a yes or a no.</summary>
    private sealed class BitModel
    {
        public const int LengthShift = 13;

        public uint Chance = 1u << LengthShift - 1, Zeros = 1, UntilUpdate = 4;
        private uint _count = 2, _cycle = 4;

        public void Update()
        {
            if ((_count += _cycle) > 1 << LengthShift)
            {
                _count = _count + 1 >> 1;
                Zeros = Zeros + 1 >> 1;
                if (Zeros == _count) _count++;
            }

            Chance = Zeros * (0x80000000u / _count) >> 31 - LengthShift;
            _cycle = Math.Min(5 * _cycle >> 2, 64);
            UntilUpdate = _cycle;
        }
    }

    private sealed class Decoder
    {
        private const uint Least = 0x01000000u;

        private readonly byte[] _data;
        private readonly int _end;
        private int _at;
        private uint _value, _length = uint.MaxValue;

        public Decoder(byte[] data, int start, int end)
        {
            _data = data;
            _at = start;
            _end = end;
            for (int n = 0; n < 4; n++) _value = _value << 8 | Byte();
        }

        /// <summary>Nothing stands after the end; asked on and on, as only a damaged file does, it stops.</summary>
        private byte Byte()
        {
            int at = _at++;
            if (at < _end) return _data[at];
            if (at > _end + 64) throw new IndexOutOfRangeException();
            return 0;
        }

        private void Refill()
        {
            do _value = _value << 8 | Byte();
            while ((_length <<= 8) < Least);
        }

        public int Symbol(Model m)
        {
            var distribution = m.Distribution;
            int symbol, n;
            uint x, y = _length;

            if (m.Table is { } table)
            {
                uint d = _value / (_length >>= Model.LengthShift);
                int t = (int)(d >> m.Shift);
                symbol = table[t];
                n = table[t + 1] + 1;
                while (n > symbol + 1)
                {
                    int k = symbol + n >> 1;
                    if (distribution[k] > d) n = k;
                    else symbol = k;
                }

                x = distribution[symbol] * _length;
                if (symbol != m.Symbols - 1) y = distribution[symbol + 1] * _length;
            }
            else
            {
                x = 0;
                symbol = 0;
                _length >>= Model.LengthShift;
                n = m.Symbols;
                int k = n >> 1;
                do
                {
                    uint z = _length * distribution[k];
                    if (z > _value) (n, y) = (k, z);
                    else (symbol, x) = (k, z);
                } while ((k = symbol + n >> 1) != symbol);
            }

            _value -= x;
            _length = y - x;
            if (_length < Least) Refill();

            m.Counts[symbol]++;
            if (--m.UntilUpdate == 0) m.Update();
            return symbol;
        }

        public int Bit(BitModel m)
        {
            uint x = m.Chance * (_length >> BitModel.LengthShift);
            int bit = _value >= x ? 1 : 0;
            if (bit == 0)
            {
                _length = x;
                m.Zeros++;
            }
            else
            {
                _value -= x;
                _length -= x;
            }

            if (_length < Least) Refill();
            if (--m.UntilUpdate == 0) m.Update();
            return bit;
        }

        /// <summary>Bits that are written as they are, for having no pattern to them.</summary>
        public uint Raw(int bits)
        {
            if (bits > 19)
            {
                uint low = Raw(16);
                return Raw(bits - 16) << 16 | low;
            }

            uint value = _value / (_length >>= bits);
            _value -= _length * value;
            if (_length < Least) Refill();
            return value;
        }

        public uint Raw32()
        {
            uint low = Raw(16);
            return Raw(16) << 16 | low;
        }
    }

    /// <summary>
    /// A whole number, read as how far it is off a guess: first in how many bits that is, then which it is.
    /// </summary>
    private sealed class Number(int bits, int contexts)
    {
        private const int HighBits = 8;

        private readonly Model?[] _size = new Model?[contexts], _off = new Model?[32];
        private readonly BitModel _small = new();
        private readonly int _range = bits == 32 ? 0 : 1 << bits;

        /// <summary>How many bits the last one was off by, which the next field is guessed from.</summary>
        public int Bits { get; private set; }

        public int Read(Decoder from, int guess, int context)
        {
            int k = Bits = from.Symbol(_size[context] ??= new Model(bits + 1));
            int off;
            if (k == 0) off = from.Bit(_small);
            else if (k == 32) off = int.MinValue;
            else
            {
                off = from.Symbol(_off[k] ??= new Model(1 << Math.Min(k, HighBits)));
                if (k > HighBits) off = off << k - HighBits | (int)from.Raw(k - HighBits);
                off += off >= 1 << k - 1 ? 1 : 1 - (1 << k);
            }

            int value = guess + off;
            if (_range == 0) return value;
            return value < 0 ? value + _range : value >= _range ? value - _range : value;
        }
    }
}
