using System.Numerics;

namespace FastCraft3D.Geometry;

public static partial class Melt
{
    /// <summary>
    /// What is known of each point of a grid that is only there in places.
    ///
    /// The clay of a joint is a thin ring somewhere in a large box. A grid over the whole box was all but empty and
    /// still had to be kept coarse enough to fit: a seam of 0.4 mm round a post of 17 got five steps across, and came
    /// apart. Here there are blocks of points where there is something, and nothing anywhere else.
    /// </summary>
    private sealed class Patches(float step, Vector3 origin)
    {
        public const int Side = 8;

        /// <summary>Inside the clay.</summary>
        public const byte Inside = 1;
        /// <summary>On a part's surface where the clay swells it, and the layer under that.</summary>
        public const byte Skin = 2, Under = 4;
        /// <summary>Skin that joins two parts, and skin that was found not to.</summary>
        public const byte Kept = 8, Gone = 16;
        /// <summary>In no part and no clay; and in a part, or where two of them touch.</summary>
        public const byte Air = 32, Solid = 64;

        private readonly Dictionary<(int, int, int), byte[]> blocks = [];

        public List<(int I, int J, int K)> Corners { get; } = [];

        public Vector3 Point(int i, int j, int k) => origin + new Vector3(i, j, k) * step;

        /// <param name="corner">Its first point, a multiple of <see cref="Side"/> each way.</param>
        public void Add((int I, int J, int K) corner, byte[] block)
        {
            blocks[(corner.I >> 3, corner.J >> 3, corner.K >> 3)] = block;
            Corners.Add(corner);
        }

        public byte this[int i, int j, int k] => blocks.TryGetValue((i >> 3, j >> 3, k >> 3), out var b) ? b[At(i, j, k)] : (byte)0;

        public void Set(int i, int j, int k, byte what)
        {
            if (blocks.TryGetValue((i >> 3, j >> 3, k >> 3), out var b)) b[At(i, j, k)] = what;
        }

        public static int At(int i, int j, int k) => ((k & 7) << 6) | ((j & 7) << 3) | (i & 7);

        public IEnumerable<(int I, int J, int K)> Where(byte flag)
        {
            foreach (var (i, j, k) in Corners)
            {
                var block = blocks[(i >> 3, j >> 3, k >> 3)];
                for (int n = 0; n < block.Length; n++)
                    if ((block[n] & flag) != 0) yield return (i + (n & 7), j + (n >> 3 & 7), k + (n >> 6));
            }
        }

        /// <summary>Takes out what swells on one part alone, for another it can feel but does not reach: see the class.</summary>
        public void KeepWhatJoins(IReadOnlyDictionary<(int, int, int), (int A, int B)> touched)
        {
            var stack = new Stack<(int I, int J, int K)>();
            var patch = new List<(int I, int J, int K)>();
            foreach (var start in Where(Skin).ToList())
            {
                if ((this[start.I, start.J, start.K] & (Kept | Gone)) != 0) continue;

                patch.Clear();
                int one = -1;
                bool joins = false;
                Mark(start);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    patch.Add(n);
                    if (touched.TryGetValue(n, out var by))
                    {
                        Reaches(by.A);
                        Reaches(by.B);
                    }
                    for (int c = -1; c <= 1; c++)
                        for (int b = -1; b <= 1; b++)
                            for (int a = -1; a <= 1; a++)
                            {
                                var m = (I: n.I + a, J: n.J + b, K: n.K + c);
                                byte what = this[m.I, m.J, m.K];
                                if ((what & Skin) != 0 && (what & Kept) == 0) Mark(m);
                            }
                }
                if (!joins) foreach (var (i, j, k) in patch) Set(i, j, k, Gone);

                void Mark((int I, int J, int K) n)
                {
                    Set(n.I, n.J, n.K, (byte)(this[n.I, n.J, n.K] | Kept));
                    stack.Push(n);
                }
                void Reaches(int part)
                {
                    if (part < 0) return;
                    if (one < 0) one = part;
                    else if (one != part) joins = true;
                }
            }

            foreach (var (i, j, k) in Where(Under).ToList())
            {
                byte beside = 0;
                for (int c = -1; c <= 1; c++)
                    for (int b = -1; b <= 1; b++)
                        for (int a = -1; a <= 1; a++) beside |= this[i + a, j + b, k + c];
                if ((beside & Gone) != 0 && (beside & Kept) == 0) Set(i, j, k, 0);
            }
        }

        /// <summary>
        /// Takes out the clay that is nowhere near the open: between a post and the plate it stands on, across all of the
        /// foot of it, where there is nothing to fill. It was nine tenths of the work and of the triangles.
        /// </summary>
        public void KeepNearTheOpen(int steps)
        {
            var near = new HashSet<(int, int, int)>();
            var edge = new List<(int I, int J, int K)>();
            // From the clay that fills something as well: in a gap between two parts it has to reach into both of them.
            foreach (var (i, j, k) in Where(Inside)) if ((this[i, j, k] & Solid) == 0 || Beside(i, j, k, n => (this[n.I, n.J, n.K] & Air) != 0)) Reach((i, j, k));
            for (int s = 1; s < steps; s++)
            {
                var from = edge;
                edge = [];
                foreach (var (i, j, k) in from)
                    Beside(i, j, k, n =>
                    {
                        if ((this[n.I, n.J, n.K] & Inside) != 0) Reach(n);
                        return false;
                    });
            }
            foreach (var n in Where(Inside).ToList())
                if ((this[n.I, n.J, n.K] & Solid) != 0 && !near.Contains(n)) Set(n.I, n.J, n.K, Solid);

            void Reach((int, int, int) n) { if (near.Add(n)) edge.Add(n); }

            static bool Beside(int i, int j, int k, Func<(int I, int J, int K), bool> found) =>
                found((i - 1, j, k)) || found((i + 1, j, k)) || found((i, j - 1, k)) || found((i, j + 1, k)) || found((i, j, k - 1)) || found((i, j, k + 1));
        }

        /// <summary>
        /// Two points of a grid square inside and the other two out, across from each other: the surface round them meets
        /// itself along an edge, and four triangles on an edge are not a solid. One of the two is taken out, and what that
        /// makes round it is looked at again.
        /// </summary>
        public void Untwist()
        {
            bool In(int i, int j, int k) => (this[i, j, k] & Inside) != 0;
            var look = new Stack<(int I, int J, int K)>(Where(Inside).Where(n => OnEdge(n.I, n.J, n.K)));
            while (look.Count > 0)
            {
                var (i, j, k) = look.Pop();
                if (!In(i, j, k) || !Twisted(i, j, k)) continue;

                Set(i, j, k, 0);
                for (int c = -1; c <= 1; c++)
                    for (int b = -1; b <= 1; b++)
                        for (int a = -1; a <= 1; a++) if (In(i + a, j + b, k + c)) look.Push((i + a, j + b, k + c));
            }

            bool Twisted(int i, int j, int k)
            {
                for (int a = -1; a <= 1; a += 2)
                    for (int b = -1; b <= 1; b += 2)
                        if (In(i + a, j + b, k) && !In(i + a, j, k) && !In(i, j + b, k)
                            || In(i + a, j, k + b) && !In(i + a, j, k) && !In(i, j, k + b)
                            || In(i, j + a, k + b) && !In(i, j + a, k) && !In(i, j, k + b)) return true;
                return false;
            }
        }

        private bool OnEdge(int i, int j, int k) =>
            (this[i - 1, j, k] & this[i + 1, j, k] & this[i, j - 1, k] & this[i, j + 1, k] & this[i, j, k - 1] & this[i, j, k + 1] & Inside) == 0;

        /// <summary>
        /// The surface between inside and out, as surface nets lays it: a point in every cell it goes through, and a square
        /// round every edge it crosses. A cell with two pieces of the inside in it has a point for each. See
        /// <see cref="VoxelRebuild"/>, which does it over a whole grid.
        /// </summary>
        public Mesh Surface()
        {
            var positions = new List<Vector3>();
            var indices = new List<int>();
            var cells = new Dictionary<(int, int, int), int[]>();
            Span<int> corner = stackalloc int[4]; // once: in the loop it would not be given back until the end

            foreach (var (i, j, k) in Where(Inside))
            {
                if (!OnEdge(i, j, k)) continue;
                for (int way = 0; way < 6; way++)
                {
                    int axis = way >> 1, sign = (way & 1) == 0 ? 1 : -1;
                    var (oi, oj, ok) = axis == 0 ? (i + sign, j, k) : axis == 1 ? (i, j + sign, k) : (i, j, k + sign);
                    if ((this[oi, oj, ok] & Inside) != 0) continue;

                    // The four cells round the edge, in the order that faces from this point to the other.
                    for (int c = 0; c < 4; c++)
                    {
                        int u = c is 0 or 3 ? -1 : 0, v = c is 0 or 1 ? -1 : 0;
                        int along = sign > 0 ? 0 : -1;
                        var (a, b, d) = axis == 0 ? (along, u, v) : axis == 1 ? (v, along, u) : (u, v, along);
                        corner[c] = Vertex(i + a, j + b, k + d, -a | -b << 1 | -d << 2);
                    }
                    if (sign < 0) (corner[1], corner[3]) = (corner[3], corner[1]);
                    indices.AddRange([corner[0], corner[1], corner[2], corner[0], corner[2], corner[3]]);
                }
            }
            return new Mesh(positions, indices);

            // The point a cell has for the piece one of its corners belongs to.
            int Vertex(int ci, int cj, int ck, int of)
            {
                if (!cells.TryGetValue((ci, cj, ck), out var slots)) cells[(ci, cj, ck)] = slots = Cell(ci, cj, ck);
                return slots[of];
            }

            int[] Cell(int ci, int cj, int ck)
            {
                Span<bool> filled = stackalloc bool[8];
                Span<int> piece = stackalloc int[8];
                for (int c = 0; c < 8; c++)
                {
                    filled[c] = (this[ci + (c & 1), cj + (c >> 1 & 1), ck + (c >> 2)] & Inside) != 0;
                    piece[c] = c;
                }
                for (bool again = true; again;)
                {
                    again = false;
                    for (int c = 0; c < 8; c++)
                        for (int axis = 0; axis < 3; axis++)
                        {
                            int o = c ^ 1 << axis;
                            if (!filled[c] || !filled[o] || piece[c] == piece[o]) continue;
                            piece[c] = piece[o] = Math.Min(piece[c], piece[o]);
                            again = true;
                        }
                }

                var slots = new int[8];
                Array.Fill(slots, -1);
                for (int lead = 0; lead < 8; lead++)
                {
                    if (!filled[lead] || piece[lead] != lead) continue;
                    var sum = Vector3.Zero;
                    int crossings = 0;
                    for (int c = 0; c < 8; c++)
                    {
                        if (!filled[c] || piece[c] != lead) continue;
                        slots[c] = positions.Count;
                        for (int axis = 0; axis < 3; axis++)
                        {
                            int o = c ^ 1 << axis;
                            if (filled[o]) continue;
                            sum += new Vector3((c & 1) + (o & 1), (c >> 1 & 1) + (o >> 1 & 1), (c >> 2) + (o >> 2)) / 2f;
                            crossings++;
                        }
                    }
                    positions.Add(Point(ci, cj, ck) + sum / Math.Max(1, crossings) * step);
                }
                return slots;
            }
        }
    }
}
