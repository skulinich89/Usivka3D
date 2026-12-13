using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sloboda.EditorTools
{
    /// <summary>Builds multi-material meshes from primitives. UVs are in metres; winding is fixed from an outward hint.</summary>
    public class MeshKit
    {
        readonly List<Vector3> verts = new();
        readonly List<Vector3> norms = new();
        readonly List<Vector2> uvs = new();
        readonly List<Color> cols = new();
        readonly List<Material> mats = new();
        readonly List<List<int>> subs = new();
        readonly Stack<Matrix4x4> stack = new();
        Matrix4x4 m = Matrix4x4.identity;
        int cur = -1;

        /// <summary>Vertex colour multiplied over the material. Reset by Use().</summary>
        public Color Tint = Color.white;

        public MeshKit Use(Material mat)
        {
            Tint = Color.white;
            cur = mats.IndexOf(mat);
            if (cur < 0) { cur = mats.Count; mats.Add(mat); subs.Add(new List<int>()); }
            return this;
        }

        public void Push(Vector3 p, Quaternion r, Vector3 s) { stack.Push(m); m *= Matrix4x4.TRS(p, r, s); }
        public void Push(Vector3 p, float yaw = 0) => Push(p, Quaternion.Euler(0, yaw, 0), Vector3.one);
        public void Pop() => m = stack.Pop();

        static Vector2 AutoUv(Vector3 p, Vector3 n)
        {
            if (Mathf.Abs(n.y) > 0.95f) return new Vector2(p.x, p.z);
            var t = Vector3.Cross(Vector3.up, n).normalized;
            var b = Vector3.Cross(n, t);
            return new Vector2(Vector3.Dot(p, t), Vector3.Dot(p, b));
        }

        void V(Vector3 p, Vector3 n, Vector2 uv)
        {
            subs[cur].Add(verts.Count);
            verts.Add(p); norms.Add(n); uvs.Add(uv); cols.Add(Tint);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, bool both = false)
        {
            a = m.MultiplyPoint3x4(a); b = m.MultiplyPoint3x4(b); c = m.MultiplyPoint3x4(c);
            outward = m.MultiplyVector(outward);
            var n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-14f) return;
            if (Vector3.Dot(n, outward) < 0) { (b, c) = (c, b); n = -n; }
            n.Normalize();
            V(a, n, AutoUv(a, n)); V(b, n, AutoUv(b, n)); V(c, n, AutoUv(c, n));
            if (both) { V(a, -n, AutoUv(a, n)); V(c, -n, AutoUv(c, n)); V(b, -n, AutoUv(b, n)); }
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, bool both = false)
        {
            Tri(a, b, c, outward, both);
            Tri(a, c, d, outward, both);
        }

        void TriS(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2 ua, Vector2 ub, Vector2 uc, bool both)
        {
            a = m.MultiplyPoint3x4(a); b = m.MultiplyPoint3x4(b); c = m.MultiplyPoint3x4(c);
            var it = m.inverse.transpose;
            na = it.MultiplyVector(na).normalized; nb = it.MultiplyVector(nb).normalized; nc = it.MultiplyVector(nc).normalized;
            var n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-14f) return;
            if (Vector3.Dot(n, na + nb + nc) < 0) { (b, c) = (c, b); (nb, nc) = (nc, nb); (ub, uc) = (uc, ub); }
            V(a, na, ua); V(b, nb, ub); V(c, nc, uc);
            if (both) { V(a, -na, ua); V(c, -nc, uc); V(b, -nb, ub); }
        }

        /// <summary>A bent three-triangle grass blade with a vertical colour gradient.</summary>
        public void Blade(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 tip, Color lo, Color hi)
        {
            void P(Vector3 p, Color col) { Tint = col; V(m.MultiplyPoint3x4(p), Vector3.up, Vector2.zero); }
            var mid = Color.Lerp(lo, hi, .65f);
            P(a, lo); P(d, mid); P(c, mid);
            P(a, lo); P(c, mid); P(b, lo);
            P(d, mid); P(tip, hi); P(c, mid);
        }

        public void Box(Vector3 c, Vector3 size) => Box(c, size, Quaternion.identity);
        public void Box(Vector3 c, Vector3 size, Quaternion r)
        {
            var h = size * .5f;
            Vector3 x = r * Vector3.right * h.x, y = r * Vector3.up * h.y, z = r * Vector3.forward * h.z;
            void F(Vector3 n, Vector3 u, Vector3 v) => Quad(c + n - u - v, c + n - u + v, c + n + u + v, c + n + u - v, n);
            F(x, y, z); F(-x, y, z); F(y, x, z); F(-y, x, z); F(z, x, y); F(-z, x, y);
        }

        public void Cyl(Vector3 a, Vector3 b, float ra, float rb, int sides, bool caps = true)
        {
            var dir = b - a;
            float len = dir.magnitude;
            if (len < 1e-5f) return;
            var rot = Quaternion.FromToRotation(Vector3.up, dir / len);
            float slope = (ra - rb) / len;
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2 / sides, a1 = (i + 1) * Mathf.PI * 2 / sides;
                Vector3 d0 = rot * new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = rot * new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                Vector3 n0 = d0 + dir / len * slope, n1 = d1 + dir / len * slope;
                float u0 = a0 * Mathf.Max(ra, rb), u1 = a1 * Mathf.Max(ra, rb);
                Vector3 p0 = a + d0 * ra, p1 = a + d1 * ra, q0 = b + d0 * rb, q1 = b + d1 * rb;
                TriS(p0, q0, q1, n0, n0, n1, new(u0, 0), new(u0, len), new(u1, len), false);
                TriS(p0, q1, p1, n0, n1, n1, new(u0, 0), new(u1, len), new(u1, 0), false);
                if (!caps) continue;
                if (ra > 1e-4f) Tri(a, p0, p1, -dir);
                if (rb > 1e-4f) Tri(b, q0, q1, dir);
            }
        }

        public void Sphere(Vector3 c, Vector3 r, int lat = 8, int lon = 12, float vMin = 0, float vMax = 1, bool both = false)
        {
            Vector3 P(int i, int j)
            {
                float phi = (Mathf.Lerp(vMin, vMax, i / (float)lat) - .5f) * Mathf.PI, a = j * Mathf.PI * 2 / lon;
                return new Vector3(Mathf.Cos(a) * Mathf.Cos(phi), Mathf.Sin(phi), Mathf.Sin(a) * Mathf.Cos(phi));
            }
            Vector3 N(Vector3 d) => new(d.x / r.x, d.y / r.y, d.z / r.z);
            Vector3 W(Vector3 d) => c + Vector3.Scale(d, r);
            Vector2 U(int ii, int jj) => new(jj / (float)lon * 6.28f * r.x, ii / (float)lat * 3.14f * r.y);
            for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                Vector3 A = P(i, j), B = P(i + 1, j), C = P(i + 1, j + 1), D = P(i, j + 1);
                TriS(W(A), W(B), W(C), N(A), N(B), N(C), U(i, j), U(i + 1, j), U(i + 1, j + 1), both);
                TriS(W(A), W(C), W(D), N(A), N(C), N(D), U(i, j), U(i + 1, j + 1), U(i, j + 1), both);
            }
        }

        /// <summary>Surface of revolution from a (radius, height) profile.</summary>
        public void Lathe(Vector3 c, Vector2[] prof, int sides = 14, bool both = false)
        {
            var rings = new List<Vector3[]>();
            foreach (var p in prof)
            {
                var ring = new Vector3[sides];
                for (int j = 0; j < sides; j++)
                {
                    float a = j * Mathf.PI * 2 / sides;
                    ring[j] = c + new Vector3(Mathf.Cos(a) * p.x, p.y, Mathf.Sin(a) * p.x);
                }
                rings.Add(ring);
            }
            Loft(rings, both);
        }

        /// <summary>Smooth closed loft through rings of equal length.</summary>
        public void Loft(IList<Vector3[]> rings, bool both = false)
        {
            int R = rings.Count, n = rings[0].Length;
            var nor = new Vector3[R, n];
            var vv = new float[R, n];
            var uu = new float[n + 1];
            for (int i = 0; i < R; i++)
            {
                var cen = Vector3.zero;
                foreach (var p in rings[i]) cen += p;
                cen /= n;
                for (int j = 0; j < n; j++)
                {
                    int jp = (j + 1) % n, jm = (j + n - 1) % n, k = i > 0 ? i - 1 : i + 1;
                    var du = rings[i][jp] - rings[i][jm];
                    var dv = rings[Mathf.Min(i + 1, R - 1)][j] - rings[Mathf.Max(i - 1, 0)][j];
                    if (du.sqrMagnitude < 1e-10f) du = rings[k][jp] - rings[k][jm];
                    var q = Vector3.Cross(dv, du).normalized;
                    // Where the ring has real radius, "outward" is away from its centre.
                    var o = rings[i][j] - cen;
                    if (Mathf.Abs(Vector3.Dot(q, o)) > .05f * o.magnitude ? Vector3.Dot(q, o) < 0 && Mathf.Abs(q.y) < .9f : false) q = -q;
                    nor[i, j] = q;
                    vv[i, j] = i == 0 ? 0 : vv[i - 1, j] + Vector3.Distance(rings[i][j], rings[i - 1][j]);
                }
            }
            for (int j = 0; j < n; j++) uu[j + 1] = uu[j] + Vector3.Distance(rings[0][j], rings[0][(j + 1) % n]);
            for (int i = 0; i < R - 1; i++)
            for (int j = 0; j < n; j++)
            {
                int k = (j + 1) % n;
                Vector3 A = rings[i][j], B = rings[i + 1][j], C = rings[i + 1][k], D = rings[i][k];
                Vector2 ua = new(uu[j], vv[i, j]), ub = new(uu[j], vv[i + 1, j]), uc = new(uu[j + 1], vv[i + 1, k]), ud = new(uu[j + 1], vv[i, k]);
                TriS(A, B, C, nor[i, j], nor[i + 1, j], nor[i + 1, k], ua, ub, uc, both);
                TriS(A, C, D, nor[i, j], nor[i + 1, k], nor[i, k], ua, uc, ud, both);
            }
        }

        /// <summary>Smooth tapered tube with a radius per path point.</summary>
        public void SmoothTube(IList<Vector3> path, IList<float> radii, int sides = 12)
        {
            var rings = new List<Vector3[]>();
            for (int i = 0; i < path.Count; i++)
            {
                var dir = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                var rot = Quaternion.FromToRotation(Vector3.up, dir);
                var ring = new Vector3[sides];
                for (int j = 0; j < sides; j++)
                {
                    float a = j * Mathf.PI * 2 / sides;
                    ring[j] = path[i] + rot * new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radii[i];
                }
                rings.Add(ring);
            }
            Loft(rings, true);
        }

        public void Tube(IList<Vector3> path, float r0, float r1, int sides = 6)
        {
            int n = path.Count - 1;
            for (int i = 0; i < n; i++)
                Cyl(path[i], path[i + 1], Mathf.Lerp(r0, r1, i / (float)n), Mathf.Lerp(r0, r1, (i + 1) / (float)n), sides, i == 0 || i == n - 1);
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name, indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetColors(cols);
            mesh.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        public GameObject ToObject(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent) go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = ToMesh(name);
            go.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            return go;
        }
    }
}
