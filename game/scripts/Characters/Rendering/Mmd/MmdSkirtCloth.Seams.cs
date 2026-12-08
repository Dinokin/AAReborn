using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdSkirtCloth
{
    private FabricPanel? _fabricPanel;

    private sealed class FabricPanel
    {
        private const float SeamPrecisionPerSlice = 80f;
        private const float MaximumEdgeStretch = 1.85f;
        private const int StretchPasses = 4;

        private readonly record struct Edge(int A, int B)
        {
            internal static Edge Ordered(int a, int b)
            {
                return a < b ? new(a, b) : new(b, a);
            }
        }

        private readonly record struct BoundaryPair(Edge First, Edge Second, int Count);
        private readonly record struct MeshEdge(ArrayMesh Mesh, Edge Points);
        private readonly record struct FabricVertex(Fabric Garment, int Index);
        private readonly record struct Face(int A, int B, int C);
        private readonly record struct Topology(int NodeCount, Edge[] Edges);
        private readonly record struct Neighbor(int Node, int EdgeIndex);

        private readonly Fabric[] _surfaces;
        private readonly Edge[] _edges;
        private readonly int[] _starts;
        private readonly Neighbor[] _neighbors;
        private readonly Vector3[] _posed, _offset, _positive, _negative;
        private readonly Vector3[] _settled;
        private readonly float[] _belowKnee;
        private readonly float _releaseThresholdSquared;
        private bool _hasContact;
        private readonly float[] _mobility, _length;
        private readonly Queue<int> _frontier;
        private readonly bool[] _queued;

        internal FabricPanel(Fabric[] surfaces, float rowHeight, float kneeHeight, Vector3 up)
        {
            _surfaces = surfaces;
            var topology = BindTopology(surfaces, SeamPrecisionPerSlice / rowHeight);
            _edges = topology.Edges;
            _starts = new int[topology.NodeCount + 1];
            foreach (var edge in _edges)
            {
                _starts[edge.A + 1]++;
                _starts[edge.B + 1]++;
            }
            for (int i = 1; i < _starts.Length; i++)
                _starts[i] += _starts[i - 1];
            var next = (int[])_starts.Clone();
            _neighbors = new Neighbor[_starts[^1]];
            for (int i = 0; i < _edges.Length; i++)
            {
                var edge = _edges[i];
                _neighbors[next[edge.A]++] = new(edge.B, i);
                _neighbors[next[edge.B]++] = new(edge.A, i);
            }

            _posed = new Vector3[topology.NodeCount];
            _offset = new Vector3[topology.NodeCount];
            _settled = new Vector3[topology.NodeCount];
            _belowKnee = new float[topology.NodeCount];
            _releaseThresholdSquared = Mathf.Pow(rowHeight / SeamPrecisionPerSlice, 2f);
            _positive = new Vector3[topology.NodeCount];
            _negative = new Vector3[topology.NodeCount];
            _mobility = new float[topology.NodeCount];
            _length = new float[_edges.Length];
            _frontier = new(topology.NodeCount);
            _queued = new bool[topology.NodeCount];
            Array.Fill(_mobility, 1f);
            foreach (var garment in surfaces)
                for (int i = 0; i < garment.ContactNodes.Length; i++)
                {
                    int node = garment.ContactNodes[i];
                    _mobility[node] = Mathf.Min(_mobility[node], garment.Mobility[i]);
                    _belowKnee[node] = Mathf.SmoothStep(0f, rowHeight * AttachmentBlendSlices, kneeHeight - up.Dot(garment.Surface.Posed[i]));
                }
        }

        private static Topology BindTopology(Fabric[] surfaces, float precision)
        {
            int vertexCount = surfaces.Sum(static garment => garment.Surface.Original.Length);
            var parents = new int[vertexCount];
            var pointIds = new int[vertexCount];
            var vertices = new FabricVertex[vertexCount];
            var points = new Dictionary<Vector3I, int>(vertexCount);
            var incidence = new Dictionary<Edge, int>();
            var meshFaces = new Dictionary<ArrayMesh, HashSet<Face>>();
            int start = 0;
            foreach (var garment in surfaces)
            {
                var surface = garment.Surface;
                if (!meshFaces.TryGetValue(garment.Mesh, out var faces))
                {
                    faces = [];
                    meshFaces.Add(garment.Mesh, faces);
                }
                for (int i = 0; i < surface.Posed.Length; i++)
                {
                    var fitted = surface.Posed[i] * precision;
                    var key = new Vector3I(Mathf.RoundToInt(fitted.X), Mathf.RoundToInt(fitted.Y), Mathf.RoundToInt(fitted.Z));
                    if (!points.TryGetValue(key, out int point))
                    {
                        point = points.Count;
                        points.Add(key, point);
                    }
                    parents[start + i] = start + i;
                    pointIds[start + i] = point;
                    vertices[start + i] = new(garment, i);
                }
                for (int t = 0; t < surface.Triangles.Length; t += 3)
                {
                    int a = start + surface.Triangles[t], b = start + surface.Triangles[t + 1], c = start + surface.Triangles[t + 2];
                    int pointA = pointIds[a], pointB = pointIds[b], pointC = pointIds[c];
                    int first = Math.Min(pointA, Math.Min(pointB, pointC));
                    int last = Math.Max(pointA, Math.Max(pointB, pointC));
                    faces.Add(new(first, pointA + pointB + pointC - first - last, last));
                    AddEdge(a, b);
                    AddEdge(b, c);
                    AddEdge(c, a);
                }
                start += surface.Posed.Length;
            }

            // A UV or material split duplicates both ends of an edge. A single touching point is insufficient to sew two panels.
            var seams = new Dictionary<MeshEdge, BoundaryPair>();
            var boundaries = new List<Edge>();
            foreach (var (edge, winding) in incidence)
            {
                if (winding == 0 || pointIds[edge.A] == pointIds[edge.B])
                    continue;
                var directed = winding > 0 ? edge : new Edge(edge.B, edge.A);
                boundaries.Add(pointIds[directed.A] < pointIds[directed.B] ? directed : new(directed.B, directed.A));
                var key = new MeshEdge(vertices[edge.A].Garment.Mesh, Edge.Ordered(pointIds[edge.A], pointIds[edge.B]));
                AddBoundary(seams, key, directed);
            }
            foreach (var pair in seams.Values)
            {
                if (pair.Count != 2 || pointIds[pair.First.A] != pointIds[pair.Second.B])
                    continue;
                parents[Root(pair.First.A)] = Root(pair.Second.B);
                parents[Root(pair.First.B)] = Root(pair.Second.A);
            }

            // The inner and outer faces of a hem can share one sewn edge with a separate trim mesh.
            // Count those faces as one edge after joining the seams within each mesh.
            var meshSeams = new Dictionary<Edge, BoundaryPair>();
            var distinctBoundaries = new HashSet<Edge>();
            foreach (var edge in boundaries)
            {
                if (distinctBoundaries.Add(new(Root(edge.A), Root(edge.B))))
                    AddBoundary(meshSeams, new(pointIds[edge.A], pointIds[edge.B]), edge);
            }
            var overlappingMeshes = new Dictionary<(ArrayMesh, ArrayMesh), bool>();
            foreach (var pair in meshSeams.Values)
            {
                if (pair.Count != 2)
                    continue;
                var firstMesh = vertices[pair.First.A].Garment.Mesh;
                var secondMesh = vertices[pair.Second.A].Garment.Mesh;
                if (firstMesh == secondMesh)
                    continue;
                var meshes = firstMesh.GetInstanceId() < secondMesh.GetInstanceId() ? (firstMesh, secondMesh) : (secondMesh, firstMesh);
                if (!overlappingMeshes.TryGetValue(meshes, out bool overlaps))
                {
                    // Coincident faces belong to overlapping layers or alternate lengths that need separate contact.
                    overlaps = meshFaces[firstMesh].Overlaps(meshFaces[secondMesh]);
                    overlappingMeshes.Add(meshes, overlaps);
                }
                if (overlaps)
                    continue;
                if (!SameSkin(vertices[pair.First.A], vertices[pair.Second.A]) || !SameSkin(vertices[pair.First.B], vertices[pair.Second.B]))
                    continue;
                parents[Root(pair.First.A)] = Root(pair.Second.A);
                parents[Root(pair.First.B)] = Root(pair.Second.B);
            }

            var nodes = new Dictionary<int, int>(vertexCount);
            start = 0;
            foreach (var garment in surfaces)
            {
                garment.ContactNodes = new int[garment.Surface.Original.Length];
                for (int i = 0; i < garment.ContactNodes.Length; i++, start++)
                {
                    int root = Root(start);
                    if (!nodes.TryGetValue(root, out int node))
                    {
                        node = nodes.Count;
                        nodes.Add(root, node);
                    }
                    garment.ContactNodes[i] = node;
                    pointIds[start] = node;
                }
            }
            var links = new HashSet<Edge>(incidence.Count);
            foreach (var edge in incidence.Keys)
                if (pointIds[edge.A] != pointIds[edge.B])
                    links.Add(Edge.Ordered(pointIds[edge.A], pointIds[edge.B]));

            return new(nodes.Count, [.. links]);

            void AddEdge(int a, int b)
            {
                var key = Edge.Ordered(a, b);
                if (!incidence.TryAdd(key, a < b ? 1 : -1))
                    incidence[key] = 0;
            }

            int Root(int vertex)
            {
                while (vertex != parents[vertex])
                {
                    parents[vertex] = parents[parents[vertex]];
                    vertex = parents[vertex];
                }

                return vertex;
            }
        }

        private static void AddBoundary<TKey>(Dictionary<TKey, BoundaryPair> seams, TKey key, Edge edge) where TKey : notnull
        {
            if (seams.TryGetValue(key, out var pair))
                seams[key] = new(pair.First, edge, pair.Count + 1);
            else
                seams.Add(key, new(edge, default, 1));
        }

        private static bool SameSkin(FabricVertex first, FabricVertex second)
        {
            var a = first.Garment.Surface;
            var b = second.Garment.Surface;
            int firstBind = first.Index * a.Stride;
            int secondBind = second.Index * b.Stride;
            int matched = 0;
            for (int i = firstBind, end = i + a.Stride; i < end; i++)
            {
                float weight = a.Weights[i];
                if (weight <= 0f)
                    continue;
                int bind = a.Bones[i];
                int j = secondBind, last = j + b.Stride;
                for (; j < last; j++)
                {
                    int other = b.Bones[j];
                    if (!Mathf.IsEqualApprox(weight, b.Weights[j]) || a.Palette.Bones[bind] != b.Palette.Bones[other])
                        continue;
                    if (a.Palette.Offsets[bind].IsEqualApprox(b.Palette.Offsets[other]))
                        break;
                }
                if (j == last)
                    return false;
                matched++;
            }
            for (int i = secondBind, end = i + b.Stride; i < end; i++)
                if (b.Weights[i] > 0f)
                    matched--;

            return matched == 0;
        }

        internal void Resolve(MmdSkirtCloth cloth, Basis transport, float retention)
        {
            Array.Clear(_offset);
            bool contact = false;
            foreach (var garment in _surfaces)
                for (int i = 0; i < garment.ContactNodes.Length; i++)
                {
                    int node = garment.ContactNodes[i];
                    var shift = garment.Offset[i];
                    _posed[node] = garment.Surface.Posed[i] - shift;
                    if (shift.LengthSquared() <= _offset[node].LengthSquared())
                        continue;
                    _offset[node] = shift;
                    contact = true;
                }
            if (!contact && !_hasContact)
                return;
            if (contact)
            {
                for (int i = 0; i < _edges.Length; i++)
                    _length[i] = _posed[_edges[i].A].DistanceTo(_posed[_edges[i].B]);
                SpreadContact();
                LimitStretch();
            }
            if (retention > 0f)
            {
                SettleContact(cloth, transport, retention);
            }
            else
            {
                _offset.CopyTo(_settled, 0);
                _hasContact = contact;
            }
            foreach (var garment in _surfaces)
                for (int i = 0; i < garment.Offset.Length; i++)
                    garment.Offset[i] = _settled[garment.ContactNodes[i]];
        }

        private void SettleContact(MmdSkirtCloth cloth, Basis transport, float retention)
        {
            // At rest, double the hem's settling time and ease grazing contacts instead of snapping to each sampled depth.
            float hemRetention = Mathf.Lerp(retention, Mathf.Sqrt(retention), cloth._restingLegWeight);
            _hasContact = false;
            for (int i = 0; i < _settled.Length; i++)
            {
                var target = _offset[i];
                if (_belowKnee[i] == 0f)
                {
                    _settled[i] = target;
                    continue;
                }
                // Grazing triangles can switch clearance depths every tick. Carry the hem's last correction with the waist.
                var shift = target + (transport * _settled[i] - target) * (hemRetention * _belowKnee[i]);
                float missingSupport = (target - shift).Dot(target) * (1f - cloth._restingLegWeight * _belowKnee[i]);
                if (missingSupport > 0f && cloth.InsideLeg(_posed[i] + shift, 0f))
                    shift += target * (missingSupport / target.LengthSquared());
                if (target == Vector3.Zero && shift.LengthSquared() < _releaseThresholdSquared)
                    shift = Vector3.Zero;
                _settled[i] = shift;
                _hasContact |= shift != Vector3.Zero;
            }
        }

        private void SpreadContact()
        {
            // Let each component of the knee's push fall off with distance along the fabric, including across sewn edges.
            for (int i = 0; i < _offset.Length; i++)
            {
                var shift = _mobility[i] > 0f ? _offset[i] : Vector3.Zero;
                _positive[i] = shift.Max(Vector3.Zero);
                _negative[i] = (-shift).Max(Vector3.Zero);
                if (shift != Vector3.Zero)
                {
                    _frontier.Enqueue(i);
                    _queued[i] = true;
                }
            }
            while (_frontier.TryDequeue(out int node))
            {
                _queued[node] = false;
                for (int n = _starts[node], end = _starts[node + 1]; n < end; n++)
                {
                    var neighbor = _neighbors[n];
                    int other = neighbor.Node;
                    var falloff = Vector3.One * _length[neighbor.EdgeIndex];
                    var positive = _positive[other].Max(_positive[node] - falloff);
                    var negative = _negative[other].Max(_negative[node] - falloff);
                    if (positive == _positive[other] && negative == _negative[other])
                        continue;
                    _positive[other] = positive;
                    _negative[other] = negative;
                    if (!_queued[other])
                    {
                        _frontier.Enqueue(other);
                        _queued[other] = true;
                    }
                }
            }
            for (int i = 0; i < _offset.Length; i++)
                _offset[i] = (_positive[i] - _negative[i]) * _mobility[i];
        }

        private void LimitStretch()
        {
            for (int pass = 0; pass < StretchPasses; pass++)
            {
                bool stretched = false;
                for (int n = 0; n < _edges.Length; n++)
                {
                    int index = (pass & 1) == 0 ? n : _edges.Length - 1 - n;
                    var edge = _edges[index];
                    var difference = _offset[edge.A] - _offset[edge.B];
                    if (difference == Vector3.Zero)
                        continue;
                    var span = _posed[edge.A] - _posed[edge.B] + difference;
                    float squared = span.LengthSquared();
                    float limit = MaximumEdgeStretch * _length[index];
                    if (squared <= limit * limit)
                        continue;
                    var excess = span * ((1f - limit / Mathf.Sqrt(squared)) / (_mobility[edge.A] + _mobility[edge.B]));
                    _offset[edge.A] -= excess * _mobility[edge.A];
                    _offset[edge.B] += excess * _mobility[edge.B];
                    stretched = true;
                }
                if (!stretched)
                    break;
            }
        }
    }
}
