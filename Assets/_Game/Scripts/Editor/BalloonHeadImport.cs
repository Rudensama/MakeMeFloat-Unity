using UnityEditor;
using UnityEngine;

namespace MakeMeFloat.EditorTools
{
    /// <summary>
    /// On import of the character FBXs: gives the eyelid blendshapes in-between frames so a half-closed lid
    /// slides OVER the eyeball. A plain blendshape moves each lid vertex in a straight line from its hidden rest
    /// spot (behind the eye, inside the skin) to the closed pose, which cuts through the eyeball: at 30-50% the
    /// lid was buried and invisible. The frames here move each vertex on an arc round the eye instead (direction
    /// slerped, distance lerped, in the eye's own ellipsoid), so any weight gives a lid sitting on the eye.
    /// The closed (100%) frame is the artist's pose, untouched. Shape names and order stay the same.
    /// </summary>
    class BalloonHeadImport : AssetPostprocessor
    {
        static readonly string[] LidShapes = { "EyesClos", "EyesClosed", "LeftEye_close", "RightEye_close", "EyeLeft_close", "EyeRight_Close" };
        static readonly string[] EyeOffsetShapes = { "def2", "def_2" }; // always on in game: pushes the eyes forward
        const int Frames = 10;

        public override uint GetVersion() => 1;

        void OnPostprocessModel(GameObject root)
        {
            if (!assetPath.Replace('\\', '/').Contains("/Art/Characters/")) return;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (smr.sharedMesh && smr.sharedMesh.subMeshCount >= 2) ArcLids(smr.sharedMesh);
        }

        static void ArcLids(Mesh mesh)
        {
            int count = mesh.blendShapeCount, n = mesh.vertexCount;
            bool any = false;
            for (int k = 0; k < count && !any; k++)
                any = System.Array.IndexOf(LidShapes, mesh.GetBlendShapeName(k)) >= 0 && mesh.GetBlendShapeFrameCount(k) == 1;
            if (!any) return;

            // Eye vertices: the smallest submesh (the eyeballs).
            int eyeSub = 0;
            for (int s = 1; s < mesh.subMeshCount; s++)
                if (mesh.GetSubMesh(s).vertexCount < mesh.GetSubMesh(eyeSub).vertexCount) eyeSub = s;
            var isEye = new bool[n];
            foreach (int i in mesh.GetTriangles(eyeSub)) isEye[i] = true;

            var names = new string[count];
            var weights = new float[count][];
            var dv = new Vector3[count][][]; var dn = new Vector3[count][][]; var dt = new Vector3[count][][];
            for (int k = 0; k < count; k++)
            {
                names[k] = mesh.GetBlendShapeName(k);
                int fc = mesh.GetBlendShapeFrameCount(k);
                weights[k] = new float[fc]; dv[k] = new Vector3[fc][]; dn[k] = new Vector3[fc][]; dt[k] = new Vector3[fc][];
                for (int f = 0; f < fc; f++)
                {
                    weights[k][f] = mesh.GetBlendShapeFrameWeight(k, f);
                    dv[k][f] = new Vector3[n]; dn[k][f] = new Vector3[n]; dt[k][f] = new Vector3[n];
                    mesh.GetBlendShapeFrameVertices(k, f, dv[k][f], dn[k][f], dt[k][f]);
                }
            }

            // Each eye as an ellipsoid (bounding box of its vertices, with the always-on eye offset applied).
            var v = mesh.vertices;
            Vector3[] offset = new Vector3[n];
            for (int k = 0; k < count; k++)
                if (System.Array.IndexOf(EyeOffsetShapes, names[k]) >= 0) { offset = dv[k][dv[k].Length - 1]; break; }
            var eye = new Bounds[2]; var seen = new bool[2];
            for (int i = 0; i < n; i++)
            {
                if (!isEye[i]) continue;
                int s = v[i].x < 0f ? 0 : 1; Vector3 p = v[i] + offset[i];
                if (!seen[s]) { eye[s] = new Bounds(p, Vector3.zero); seen[s] = true; } else eye[s].Encapsulate(p);
            }
            if (!seen[0] || !seen[1]) return;

            mesh.ClearBlendShapes();
            for (int k = 0; k < count; k++)
            {
                bool lid = System.Array.IndexOf(LidShapes, names[k]) >= 0 && weights[k].Length == 1;
                if (!lid)
                {
                    for (int f = 0; f < weights[k].Length; f++) mesh.AddBlendShapeFrame(names[k], weights[k][f], dv[k][f], dn[k][f], dt[k][f]);
                    continue;
                }
                Vector3[] closed = dv[k][0], cn = dn[k][0], ct = dt[k][0];
                float full = weights[k][0];
                for (int f = 1; f <= Frames; f++)
                {
                    float t = f / (float)Frames;
                    if (f == Frames) { mesh.AddBlendShapeFrame(names[k], full, closed, cn, ct); break; }
                    var d = new Vector3[n]; var nn = new Vector3[n]; var tt = new Vector3[n];
                    for (int i = 0; i < n; i++)
                    {
                        if (closed[i].sqrMagnitude < 1e-12f) continue;
                        nn[i] = cn[i] * t; tt[i] = ct[i] * t;
                        if (isEye[i]) { d[i] = closed[i] * t; continue; }
                        Bounds b = eye[v[i].x < 0f ? 0 : 1];
                        Vector3 a = b.extents, inv = new Vector3(1f / a.x, 1f / a.y, 1f / a.z);
                        Vector3 u0 = Vector3.Scale(v[i] - b.center, inv), u1 = Vector3.Scale(v[i] + closed[i] - b.center, inv);
                        Vector3 u = Vector3.Slerp(u0.normalized, u1.normalized, t) * Mathf.Lerp(u0.magnitude, u1.magnitude, t);
                        d[i] = b.center + Vector3.Scale(u, a) - v[i];
                    }
                    mesh.AddBlendShapeFrame(names[k], full * t, d, nn, tt);
                }
            }
        }
    }
}
