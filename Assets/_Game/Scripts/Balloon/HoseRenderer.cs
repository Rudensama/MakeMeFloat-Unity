using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Draws the rope as a real 3D plastic hose: a round tube mesh rebuilt every frame along the
    /// simulated rope (Catmull-Rom smoothed, twist-free frames, outward normals so it lights
    /// correctly). Stripe bands come from the material's texture; V runs along the rope in REST
    /// metres, so the stripes spread apart as the rope stretches. When stretched, the hose gets
    /// thinner toward the middle. Visual only: collision stays on the thin rope segments.
    /// </summary>
    [DefaultExecutionOrder(100)] // after BalloonTube.LateUpdate has refreshed the points
    [RequireComponent(typeof(BalloonTube), typeof(MeshFilter), typeof(MeshRenderer))]
    public class HoseRenderer : MonoBehaviour
    {
        [Tooltip("Hose diameter at rest (m).")]
        public float diameter = 0.16f;
        [Range(6, 24)] public int radialSegments = 12;
        [Tooltip("Extra rings between rope points for a smooth curve.")]
        [Range(1, 6)] public int subdivisions = 3;
        [Tooltip("Stripe period along the hose, in rest metres.")]
        public float stripeSpacing = 0.16f;

        [Header("Stretch look")]
        [Tooltip("How much thinner the middle gets at full stretch (0.35 = 35% thinner).")]
        [Range(0f, 0.8f)] public float middleThinning = 0.35f;
        [Tooltip("Stretch ratio at which the middle reaches full thinning.")]
        public float fullThinningStretch = 1.3f;

        BalloonTube _tube;
        Mesh _mesh;
        Vector3[] _ring;      // smoothed centreline
        float[] _cum;         // cumulative length along it
        Vector3[] _verts, _normals;
        Vector2[] _uvs;
        int[] _tris;

        void Awake()
        {
            _tube = GetComponent<BalloonTube>();
            _mesh = new Mesh { name = "Hose" };
            _mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        void OnDestroy()
        {
            if (_mesh) Destroy(_mesh);
        }

        void LateUpdate()
        {
            var pts = _tube.Points;
            if (pts == null || pts.Length < 2) return;
            FollowVisualHead(pts, 0, 1, _tube.a);
            FollowVisualHead(pts, pts.Length - 1, -1, _tube.b);
            Build(pts);
        }

        [Tooltip("Rope points over which the hose eases from the head the model shows back onto the simulated rope.")]
        [Range(1, 10)] public int headBlendPoints = 6;

        BalloonVisualRig _rigA, _rigB;

        /// <summary>
        /// The model shows the head slightly differently from the physics head (BalloonVisualRig gains). Drawing only:
        /// move the hose's end onto the visible head and ease the offset out along the next few points.
        /// (The tube rebuilds its points from the simulation every frame, so this never accumulates.)
        /// </summary>
        void FollowVisualHead(Vector3[] pts, int end, int dir, BalloonCharacter c)
        {
            if (!c) return;
            ref BalloonVisualRig rig = ref (dir > 0 ? ref _rigA : ref _rigB);
            if (!rig) rig = c.GetComponent<BalloonVisualRig>();
            if (!rig || !rig.isActiveAndEnabled) return;
            Vector3 off = rig.VisualHeadPoint(_tube.headBackAnchor) - pts[end];
            if (off.sqrMagnitude < 1e-8f) return;
            int n = Mathf.Min(headBlendPoints, pts.Length / 2);
            for (int k = 0; k < n; k++)
            {
                float w = 1f - k / (float)n;
                pts[end + dir * k] += off * (w * w * (3f - 2f * w));
            }
        }

        void Build(Vector3[] pts)
        {
            int count = pts.Length;
            int sub = Mathf.Max(1, subdivisions);
            int rings = (count - 1) * sub + 1;
            int R = Mathf.Max(3, radialSegments);
            int ringVerts = R + 1; // duplicate seam vertex for clean UVs
            Allocate(rings, ringVerts, R);

            // Smoothed centreline.
            int k = 0;
            for (int i = 0; i < count - 1; i++)
            {
                Vector3 p0 = pts[Mathf.Max(i - 1, 0)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(i + 2, count - 1)];
                for (int s = 0; s < sub; s++) _ring[k++] = CatmullRom(p0, p1, p2, p3, s / (float)sub);
            }
            _ring[k] = pts[count - 1];

            _cum[0] = 0f;
            for (int i = 1; i < rings; i++) _cum[i] = _cum[i - 1] + Vector3.Distance(_ring[i - 1], _ring[i]);
            float total = Mathf.Max(0.0001f, _cum[rings - 1]);

            // Stretch look: thinner toward the middle as the rope stretches.
            float stretch01 = Mathf.InverseLerp(1f, fullThinningStretch, _tube.StretchRatio);
            float baseR = diameter * 0.5f;
            float restLen = _tube.maxLength;

            // Twist-free frames (parallel transport) so the hose doesn't corkscrew.
            Vector3 tangent = Tangent(0, rings);
            Vector3 normal = Vector3.Cross(tangent, Mathf.Abs(Vector3.Dot(tangent, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Transform tr = transform;
            for (int i = 0; i < rings; i++)
            {
                Vector3 t = Tangent(i, rings);
                normal = Vector3.ProjectOnPlane(normal, t).normalized;
                if (normal.sqrMagnitude < 0.5f) normal = Vector3.Cross(t, Vector3.up).normalized;
                Vector3 binormal = Vector3.Cross(t, normal);

                float u = _cum[i] / total;
                float r = baseR * (1f - middleThinning * stretch01 * Mathf.Sin(Mathf.PI * u));
                float v = u * restLen / Mathf.Max(0.01f, stripeSpacing);

                for (int j = 0; j < ringVerts; j++)
                {
                    float ang = j / (float)R * Mathf.PI * 2f;
                    Vector3 dir = normal * Mathf.Cos(ang) + binormal * Mathf.Sin(ang);
                    int idx = i * ringVerts + j;
                    _verts[idx] = tr.InverseTransformPoint(_ring[i] + dir * r);
                    _normals[idx] = tr.InverseTransformDirection(dir);
                    _uvs[idx] = new Vector2(j / (float)R, v);
                }
            }

            CheckWinding();
            _mesh.Clear(false);
            _mesh.vertices = _verts;
            _mesh.normals = _normals;
            _mesh.uv = _uvs;
            _mesh.triangles = _tris;
            _mesh.RecalculateBounds();
        }

        Vector3 Tangent(int i, int rings)
        {
            Vector3 a = _ring[Mathf.Max(i - 1, 0)], b = _ring[Mathf.Min(i + 1, rings - 1)];
            Vector3 t = b - a;
            return t.sqrMagnitude > 1e-8f ? t.normalized : Vector3.forward;
        }

        void Allocate(int rings, int ringVerts, int R)
        {
            int vc = rings * ringVerts;
            if (_verts != null && _verts.Length == vc) return;
            _ring = new Vector3[rings];
            _cum = new float[rings];
            _verts = new Vector3[vc];
            _normals = new Vector3[vc];
            _uvs = new Vector2[vc];
            _tris = new int[(rings - 1) * R * 6];
            // Winding: Unity's front face normal is cross(b - a, c - a). With dir = cos*N + sin*B and
            // B = T x N, (a, b, c) / (b, d, c) face OUTWARD. (Verified at runtime by CheckWinding.)
            int t = 0;
            for (int i = 0; i < rings - 1; i++)
                for (int j = 0; j < R; j++)
                {
                    int a = i * ringVerts + j, b = a + 1, c = a + ringVerts, d = c + 1;
                    _tris[t++] = a; _tris[t++] = b; _tris[t++] = c;
                    _tris[t++] = b; _tris[t++] = d; _tris[t++] = c;
                }
            _windingChecked = false;
            _mesh.Clear();
        }

        bool _windingChecked;

        /// <summary>Safety net: if the first triangle faces into the tube, flip them all.</summary>
        void CheckWinding()
        {
            if (_windingChecked || _tris.Length < 3) return;
            _windingChecked = true;
            Vector3 a = _verts[_tris[0]], b = _verts[_tris[1]], c = _verts[_tris[2]];
            Vector3 faceN = Vector3.Cross(b - a, c - a);
            Vector3 vertN = _normals[_tris[0]] + _normals[_tris[1]] + _normals[_tris[2]];
            if (Vector3.Dot(faceN, vertN) < 0f)
                for (int i = 0; i < _tris.Length; i += 3) { int tmp = _tris[i + 1]; _tris[i + 1] = _tris[i + 2]; _tris[i + 2] = tmp; }
        }

        /// <summary>True if the triangles face outward (for tests).</summary>
        public bool FacesOutward
        {
            get
            {
                if (_tris == null || _tris.Length < 3) return false;
                Vector3 a = _verts[_tris[0]], b = _verts[_tris[1]], c = _verts[_tris[2]];
                return Vector3.Dot(Vector3.Cross(b - a, c - a), _normals[_tris[0]]) > 0f;
            }
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }
    }
}
