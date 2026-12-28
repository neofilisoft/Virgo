using DotRecast.Core.Numerics;
using DotRecast.Detour;
using DotRecast.Recast;
using DotRecast.Recast.Geom;
using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

/// <summary>
/// DotRecast (Recast + Detour) implementation of <see cref="INavigationService"/> for 3D NavMesh baking and path queries.
/// </summary>
public sealed class NavigationService : INavigationService
{
    private const int WalkableAreaId = 1;
    private const int WalkableFlag = 1;
    private const int MaxPathPolys = 256;

    private readonly float[] _areaCosts = CreateDefaultAreaCosts();
    private DtQueryDefaultFilter _filter;
    private DtNavMesh? _navMesh;
    private DtNavMeshQuery? _query;
    private readonly object _gate = new();

    private static readonly RcVec3f QueryHalfExtents = new(2f, 4f, 2f);
    private static readonly NavPolygon[] NoPolygons = [];

    private readonly Dictionary<int, NavPolygon> _polygons = [];
    private readonly Dictionary<int, long> _polyRefs = [];
    private readonly Dictionary<long, int> _refToPolygon = [];
    private readonly HashSet<int> _blockedPolygons = [];
    private NavPolygon[] _polygonSnapshot = NoPolygons;
    private NavMesh? _sourceMesh;

    public NavigationService()
    {
        _filter = new DtQueryDefaultFilter(WalkableFlag, 0, _areaCosts);
    }

    private static float[] CreateDefaultAreaCosts()
    {
        var costs = new float[DtDetour.DT_MAX_AREAS];
        Array.Fill(costs, 1f);
        return costs;
    }

    public bool HasNavMesh
    {
        get
        {
            lock (_gate) return _navMesh is not null && _query is not null;
        }
    }

    public IReadOnlyCollection<NavPolygon> Polygons
    {
        get
        {
            lock (_gate) return _polygonSnapshot.Length > 0 ? _polygonSnapshot : _sourceMesh?.Polygons.ToArray() ?? NoPolygons;
        }
    }

    public void BuildFromMesh(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<int> triangleIndices, NavMeshBuildSettings? settings = null)
    {
        if (vertices.Length < 3 || triangleIndices.Length < 3 || triangleIndices.Length % 3 != 0)
            throw new ArgumentException("Valid triangle mesh vertices and indices are required to build a NavMesh.");

        var s = settings ?? new NavMeshBuildSettings();
        var flatVerts = new float[vertices.Length * 3];
        var min = new RcVec3f(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new RcVec3f(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            flatVerts[i * 3 + 0] = v.X;
            flatVerts[i * 3 + 1] = v.Y;
            flatVerts[i * 3 + 2] = v.Z;

            min = new RcVec3f(MathF.Min(min.X, v.X), MathF.Min(min.Y, v.Y), MathF.Min(min.Z, v.Z));
            max = new RcVec3f(MathF.Max(max.X, v.X), MathF.Max(max.Y, v.Y), MathF.Max(max.Z, v.Z));
        }

        var tris = triangleIndices.ToArray();
        var geom = new VirgoTriMeshGeomProvider(flatVerts, tris, min, max);

        var areaMod = new RcAreaModification(WalkableAreaId);
        var rcCfg = new RcConfig(
            RcPartition.WATERSHED,
            s.CellSize,
            s.CellHeight,
            s.AgentMaxSlopeDegrees,
            s.AgentHeight,
            s.AgentRadius,
            s.AgentMaxClimb,
            s.RegionMinSize,
            s.RegionMergeSize,
            s.EdgeMaxLen,
            s.EdgeMaxError,
            s.VertsPerPoly,
            s.DetailSampleDist,
            s.DetailSampleMaxError,
            filterLowHangingObstacles: true,
            filterLedgeSpans: true,
            filterWalkableLowHeightSpans: true,
            walkableAreaMod: areaMod,
            buildMeshDetail: true);

        var bcfg = new RcBuilderConfig(rcCfg, min, max);
        var builder = new RcBuilder();
        var rcResult = builder.Build(geom, bcfg, keepInterResults: false);
        var pmesh = rcResult.Mesh ?? throw new InvalidOperationException("DotRecast failed to generate polygon mesh from input geometry.");

        for (int i = 0; i < pmesh.npolys; i++)
        {
            if (pmesh.areas[i] > 0)
                pmesh.flags[i] = WalkableFlag;
        }

        var dmesh = rcResult.MeshDetail;
        var createParams = new DtNavMeshCreateParams
        {
            verts = pmesh.verts,
            vertCount = pmesh.nverts,
            polys = pmesh.polys,
            polyAreas = pmesh.areas,
            polyFlags = pmesh.flags,
            polyCount = pmesh.npolys,
            nvp = pmesh.nvp,
            detailMeshes = dmesh?.meshes,
            detailVerts = dmesh?.verts ?? [],
            detailVertsCount = dmesh?.nverts ?? 0,
            detailTris = dmesh?.tris ?? [],
            detailTriCount = dmesh?.ntris ?? 0,
            walkableHeight = s.AgentHeight,
            walkableRadius = s.AgentRadius,
            walkableClimb = s.AgentMaxClimb,
            bmin = pmesh.bmin,
            bmax = pmesh.bmax,
            cs = rcCfg.Cs,
            ch = rcCfg.Ch,
            buildBvTree = true
        };
        var meshData = DtNavMeshBuilder.CreateNavMeshData(createParams)
            ?? throw new InvalidOperationException("DotRecast Detour failed to build DtMeshData.");

        var navMesh = new DtNavMesh();
        var initStatus = navMesh.Init(meshData, s.VertsPerPoly, 0);
        if (initStatus.Failed())
            throw new InvalidOperationException($"DotRecast DtNavMesh.Init failed: {initStatus}");
        var query = new DtNavMeshQuery(navMesh);

        lock (_gate)
        {
            _navMesh = navMesh;
            _query = query;
            _sourceMesh = null;
            CachePolygonsFromDetour(navMesh);
        }
    }

    public void Rebuild(NavMesh newMesh)
    {
        ArgumentNullException.ThrowIfNull(newMesh);

        lock (_gate)
        {
            _navMesh = null;
            _query = null;
            _sourceMesh = newMesh;
            _polygons.Clear();
            _polyRefs.Clear();
            _refToPolygon.Clear();
            _blockedPolygons.Clear();
            _polygonSnapshot = [.. newMesh.Polygons];
        }
    }

    /// <summary>Registers a triangle-surface <see cref="NavMesh"/> as the active navigation source.</summary>
    public NavMesh? SourceMesh
    {
        get
        {
            lock (_gate) return _sourceMesh;
        }
    }

    public NavPolygon? FindPolygon(Vector3 point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)) return null;

        lock (_gate)
        {
            if (_query is not null)
            {
                if (_query.FindNearestPoly(ToRc(point), QueryHalfExtents, _filter, out long polyRef, out RcVec3f nearest, out bool isOverPoly).Failed()
                    || polyRef == 0)
                {
                    return null;
                }

                if (!isOverPoly && Vector3.DistanceSquared(ToXna(nearest), point) > 1e-6f) return null;
                return _refToPolygon.TryGetValue(polyRef, out var polygonId) && _polygons.TryGetValue(polygonId, out var polygon)
                    ? polygon
                    : null;
            }

            return _sourceMesh?.FindPolygon(point);
        }
    }

    public bool SetBlocked(int polygonId, bool blocked)
    {
        lock (_gate)
        {
            if (_query is not null && _navMesh is not null)
            {
                if (!_polyRefs.TryGetValue(polygonId, out long polyRef) || polyRef == 0) return false;
                if (_blockedPolygons.Contains(polygonId) == blocked) return true;

                if (_navMesh.SetPolyFlags(polyRef, blocked ? 0 : WalkableFlag).Failed()) return false;

                if (blocked) _blockedPolygons.Add(polygonId);
                else _blockedPolygons.Remove(polygonId);
                return true;
            }

            return _sourceMesh?.SetBlocked(polygonId, blocked) ?? false;
        }
    }

    private void CachePolygonsFromDetour(DtNavMesh navMesh)
    {
        _polygons.Clear();
        _polyRefs.Clear();
        _refToPolygon.Clear();
        _blockedPolygons.Clear();

        for (int i = 0; i < navMesh.GetMaxTiles(); i++)
        {
            var tile = navMesh.GetTile(i);
            if (tile?.data?.polys is null) continue;

            long baseRef = navMesh.GetPolyRefBase(tile);
            var verts = tile.data.verts;
            for (int p = 0; p < tile.data.polys.Length; p++)
            {
                var poly = tile.data.polys[p];
                if (poly is null || poly.GetPolyType() != DtPolyTypes.DT_POLYTYPE_GROUND || poly.vertCount < 3) continue;

                long polyRef = baseRef | (long)p;
                int polygonId = _polygons.Count;

                var hull = new Vector3[poly.vertCount];
                for (int v = 0; v < poly.vertCount; v++)
                    hull[v] = ReadVertex(verts, poly.verts[v]);

                var neighbours = new List<int>(poly.vertCount);
                for (int e = 0; e < poly.vertCount; e++)
                {
                    int encoded = poly.neis[e];
                    if (encoded == 0 || (encoded & DtDetour.DT_EXT_LINK) != 0) continue;
                    long neighbourRef = baseRef | (long)(encoded - 1);
                    if (_refToPolygon.TryGetValue(neighbourRef, out int neighbourId) && !neighbours.Contains(neighbourId))
                        neighbours.Add(neighbourId);
                }

                var polygon = new NavPolygon(polygonId, hull[0], hull[1], hull[2], [.. neighbours]) { Hull = hull };
                _polygons[polygonId] = polygon;
                _polyRefs[polygonId] = polyRef;
                _refToPolygon[polyRef] = polygonId;
            }
        }

        _polygonSnapshot = [.. _polygons.Values];
    }

    private static Vector3 ReadVertex(float[] verts, int index) => new(verts[index * 3], verts[index * 3 + 1], verts[index * 3 + 2]);

    public void BuildFromGrid(
        int width,
        int height,
        Func<int, int, bool> isWalkable,
        Func<int, int, float>? sampleHeight = null,
        float cellWorldSize = 1f,
        NavMeshBuildSettings? settings = null)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
        ArgumentNullException.ThrowIfNull(isWalkable);
        if (!float.IsFinite(cellWorldSize) || cellWorldSize <= 0f)
            throw new ArgumentOutOfRangeException(nameof(cellWorldSize));

        sampleHeight ??= (_, _) => 0f;

        var verts = new List<Vector3>(width * height * 4);
        var indices = new List<int>(width * height * 6);

        for (int z = 0; z < height; z++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!isWalkable(x, z)) continue;

                float x0 = x * cellWorldSize;
                float x1 = (x + 1) * cellWorldSize;
                float z0 = z * cellWorldSize;
                float z1 = (z + 1) * cellWorldSize;

                int baseIdx = verts.Count;
                verts.Add(new Vector3(x0, sampleHeight(x, z), z0));
                verts.Add(new Vector3(x1, sampleHeight(x + 1, z), z0));
                verts.Add(new Vector3(x1, sampleHeight(x + 1, z + 1), z1));
                verts.Add(new Vector3(x0, sampleHeight(x, z + 1), z1));

                // Counter-clockwise upward-facing winding for Recast
                indices.Add(baseIdx + 0); indices.Add(baseIdx + 3); indices.Add(baseIdx + 2);
                indices.Add(baseIdx + 0); indices.Add(baseIdx + 2); indices.Add(baseIdx + 1);
            }
        }

        if (verts.Count == 0)
            throw new InvalidOperationException("Cannot build NavMesh from an empty/fully blocked grid.");

        var effective = settings ?? new NavMeshBuildSettings(
            CellSize: MathF.Min(0.25f, cellWorldSize * 0.25f),
            AgentRadius: MathF.Min(0.3f, cellWorldSize * 0.25f));

        BuildFromMesh(verts.ToArray(), indices.ToArray(), effective);
    }

    public bool TryFindPath(Vector3 start, Vector3 goal, out IReadOnlyList<Vector3> waypoints)
    {
        lock (_gate)
        {
            if (_query is null)
            {
                waypoints = [];
                return false;
            }

            var halfExtents = new RcVec3f(2f, 4f, 2f);
            var startRc = ToRc(start);
            var goalRc = ToRc(goal);

            if (_query.FindNearestPoly(startRc, halfExtents, _filter, out long startRef, out RcVec3f startNearest, out _).Failed() || startRef == 0)
            {
                waypoints = [];
                return false;
            }
            if (_query.FindNearestPoly(goalRc, halfExtents, _filter, out long endRef, out RcVec3f endNearest, out _).Failed() || endRef == 0)
            {
                waypoints = [];
                return false;
            }

            Span<long> polyPath = stackalloc long[MaxPathPolys];
            if (_query.FindPath(startRef, endRef, startNearest, endNearest, _filter, polyPath, out int polyCount, MaxPathPolys).Failed() || polyCount <= 0)
            {
                waypoints = [];
                return false;
            }

            Span<DtStraightPath> straightPath = stackalloc DtStraightPath[MaxPathPolys];
            if (_query.FindStraightPath(startNearest, endNearest, polyPath, polyCount, straightPath, out int straightCount, MaxPathPolys, 0).Failed() || straightCount <= 0)
            {
                waypoints = [];
                return false;
            }

            var result = new Vector3[straightCount];
            for (int i = 0; i < straightCount; i++)
                result[i] = ToXna(straightPath[i].pos);

            waypoints = result;
            return true;
        }
    }

    public bool SampleClosestPoint(Vector3 point, Vector3 searchHalfExtents, out Vector3 closestPoint)
    {
        lock (_gate)
        {
            if (_query is null)
            {
                closestPoint = point;
                return false;
            }

            if (_query.FindNearestPoly(ToRc(point), ToRc(searchHalfExtents), _filter, out long polyRef, out RcVec3f nearest, out _).Succeeded() && polyRef != 0)
            {
                closestPoint = ToXna(nearest);
                return true;
            }

            closestPoint = point;
            return false;
        }
    }

    public NavRaycastResult Raycast(Vector3 start, Vector3 end)
    {
        lock (_gate)
        {
            if (_query is null)
                return new NavRaycastResult(false, end, Vector3.Distance(start, end));

            var halfExtents = new RcVec3f(2f, 4f, 2f);
            var startRc = ToRc(start);
            var endRc = ToRc(end);
            if (_query.FindNearestPoly(startRc, halfExtents, _filter, out long startRef, out RcVec3f startNearest, out _).Failed() || startRef == 0)
                return new NavRaycastResult(false, end, Vector3.Distance(start, end));

            var hit = new DtRaycastHit();
            _query.Raycast(startRef, startNearest, endRc, _filter, 0, ref hit, 0);
            if (hit.t >= 0f && hit.t < 1f)
            {
                var hitPos = Vector3.Lerp(ToXna(startNearest), end, hit.t);
                return new NavRaycastResult(true, hitPos, Vector3.Distance(ToXna(startNearest), hitPos));
            }
            return new NavRaycastResult(false, end, Vector3.Distance(ToXna(startNearest), end));
        }
    }

    public void SetAreaBlocked(int areaId, bool blocked)
    {
        if (areaId < 0 || areaId >= _areaCosts.Length) return;
        lock (_gate)
        {
            _areaCosts[areaId] = blocked ? 1_000_000f : 1f;
            _filter = new DtQueryDefaultFilter(WalkableFlag, 0, _areaCosts);
        }
    }

    private static RcVec3f ToRc(Vector3 v) => new(v.X, v.Y, v.Z);
    private static Vector3 ToXna(RcVec3f v) => new(v.X, v.Y, v.Z);

    private sealed class VirgoTriMeshGeomProvider : IRcInputGeomProvider, IRcTriMesh
    {
        private readonly float[] _verts;
        private readonly int[] _tris;
        private readonly RcVec3f _bmin;
        private readonly RcVec3f _bmax;
        private readonly List<RcConvexVolume> _volumes = [];
        private readonly List<RcOffMeshConnection> _offMesh = [];

        public VirgoTriMeshGeomProvider(float[] verts, int[] tris, RcVec3f bmin, RcVec3f bmax)
        {
            _verts = verts;
            _tris = tris;
            _bmin = bmin;
            _bmax = bmax;
        }

        public IRcTriMesh GetMesh() => this;
        public RcVec3f GetMeshBoundsMin() => _bmin;
        public RcVec3f GetMeshBoundsMax() => _bmax;
        public IEnumerable<IRcTriMesh> Meshes() => [this];
        public void AddConvexVolume(RcConvexVolume convexVolume) => _volumes.Add(convexVolume);
        public IList<RcConvexVolume> ConvexVolumes() => _volumes;
        public List<RcOffMeshConnection> GetOffMeshConnections() => _offMesh;
        public void AddOffMeshConnection(RcVec3f start, RcVec3f end, float radius, bool bidir, int area, int flags) =>
            _offMesh.Add(new RcOffMeshConnection(start, end, radius, bidir, area, flags));
        public void RemoveOffMeshConnections(Predicate<RcOffMeshConnection> filter) => _offMesh.RemoveAll(filter);

        public int[] GetTris() => _tris;
        public float[] GetVerts() => _verts;
        public List<int[]> GetChunksOverlappingRect(RcVec2f bmin, RcVec2f bmax) => [_tris];
    }
}
