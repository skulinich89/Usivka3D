using System.Collections.Generic;
using UnityEngine;

namespace Sloboda.EditorTools
{
    /// <summary>Ukrainian village architecture, modelled in code. Fronts face +Z.</summary>
    public static class Buildings
    {
        /// <summary>Counter-clockwise (seen from above) rounded rectangle ring.</summary>
        static Vector3[] RoundRect(float hx, float hz, float y, float r, float wobble = 0, int seed = 1)
        {
            const int per = 12;
            var pts = new List<Vector3>();
            var rng = new System.Random(seed);
            r = Mathf.Min(r, Mathf.Min(hx, hz) * .95f);
            void Corner(float cx, float cz, float a0)
            {
                for (int i = 0; i < per; i++)
                {
                    float a = (a0 + 90f * i / (per - 1)) * Mathf.Deg2Rad;
                    pts.Add(new Vector3(cx + Mathf.Cos(a) * r, y, cz + Mathf.Sin(a) * r));
                }
            }
            void Side(Vector3 b)
            {
                var a = pts[^1];
                for (int i = 1; i < 10; i++) pts.Add(Vector3.Lerp(a, b, i / 10f));
            }
            Corner(hx - r, hz - r, 0); Side(new Vector3(-hx + r, y, hz));
            Corner(-hx + r, hz - r, 90); Side(new Vector3(-hx, y, -hz + r));
            Corner(-hx + r, -hz + r, 180); Side(new Vector3(hx - r, y, -hz));
            Corner(hx - r, -hz + r, 270); Side(new Vector3(hx, y, hz - r));
            for (int i = 0; i < pts.Count; i++) pts[i] += new Vector3(0, ((float)rng.NextDouble() - .5f) * wobble, 0);
            return pts.ToArray();
        }

        /// <summary>Thick layered thatch hip roof sitting on wall height y.</summary>
        public static void ThatchRoof(MeshKit k, float w, float d, float y, float h, int tiers = 3, float over = .75f, Material mat = null)
        {
            k.Use(mat ? mat : Mats.Thatch);
            float hx = w / 2 + over, hz = d / 2 + over, ridge = Mathf.Max(.25f, hx - hz);
            Vector3[] R(float s, float lift, float grow, float wob, int seed) => RoundRect(
                Mathf.Lerp(hx, ridge, s) + grow, Mathf.Lerp(hz, .12f, s) + grow,
                y - .25f + h * (s + .10f * Mathf.Sin(s * Mathf.PI)) + lift, Mathf.Lerp(.9f, .1f, s), wob, seed);
            for (int t = 0; t < tiers; t++)
            {
                float a = t / (float)tiers, b = Mathf.Min(1, (t + 1) / (float)tiers + .06f);
                k.Tint = Color.Lerp(new Color(.80f, .78f, .74f), Color.white, t / 2f);
                var rings = new List<Vector3[]> { R(a, -.05f, -.35f, 0, 1), R(a, -.02f, 0, .10f, 2 + t), R(a, .16f, .06f, .06f, 7 + t) };
                for (int i = 1; i <= 4; i++) rings.Add(R(Mathf.Lerp(a, b, i / 4f), .20f, .02f, i == 4 ? 0 : .03f, 20 + t * 5 + i));
                k.Loft(rings, true);
            }
            // ridge roll held down by crossed poles
            k.Tint = new Color(.9f, .88f, .82f);
            k.Cyl(new Vector3(-ridge - .15f, y - .05f + h, 0), new Vector3(ridge + .15f, y - .05f + h, 0), .24f, .24f, 8);
            k.Use(Mats.WoodDark);
            for (float x = -ridge; x <= ridge + .01f; x += Mathf.Max(.5f, ridge * 2 / 5f))
                for (int s = -1; s <= 1; s += 2)
                    k.Cyl(new Vector3(x - s * .05f, y + h + .28f, -s * .22f), new Vector3(x, y + h - .75f, s * .78f), .045f, .035f, 5);
        }

        static void Flower(MeshKit k, Vector3 c, float r, Material petal, Material heart)
        {
            k.Use(petal);
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3;
                k.Sphere(c + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * r * .62f, new Vector3(r * .42f, r * .42f, .012f), 4, 8);
            }
            k.Use(heart);
            k.Sphere(c + Vector3.forward * .008f, new Vector3(r * .34f, r * .34f, .016f), 4, 8);
        }

        static void Leaf(MeshKit k, Vector3 c, float len, float ang)
        {
            k.Use(Mats.Green);
            k.Push(c, Quaternion.Euler(0, 0, ang), Vector3.one);
            k.Sphere(Vector3.zero, new Vector3(len, len * .34f, .01f), 4, 8);
            k.Pop();
        }

        /// <summary>Painted Petrykivka-style vine running along X.</summary>
        public static void Vine(MeshKit k, Vector3 at, float length, float size)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(length / (size * 4.2f)));
            for (int i = 0; i < n; i++)
            {
                float x = -length / 2 + (i + .5f) * length / n;
                Flower(k, at + new Vector3(x, Mathf.Sin(i * 2.1f) * size * .25f, 0), size, i % 2 == 0 ? Mats.Red : Mats.Blue, Mats.Yellow);
                for (int s = -1; s <= 1; s += 2)
                {
                    Leaf(k, at + new Vector3(x + s * size * 1.45f, size * .25f, 0), size * .62f, s * 28);
                    Leaf(k, at + new Vector3(x + s * size * 1.35f, -size * .35f, 0), size * .5f, -s * 32);
                }
            }
        }

        public static void Window(MeshKit k, Vector3 c, float w, float h)
        {
            k.Push(c);
            k.Use(Mats.Glass);
            k.Box(Vector3.zero, new Vector3(w, h, .05f));
            k.Use(Mats.Blue);
            for (int s = -1; s <= 1; s += 2)
            {
                k.Box(new Vector3(s * w / 2, 0, .02f), new Vector3(.09f, h + .12f, .12f));
                k.Box(new Vector3(0, s * h / 2, .02f), new Vector3(w + .12f, .09f, .12f));
            }
            k.Box(new Vector3(0, .05f, .02f), new Vector3(.05f, h, .08f));
            k.Box(new Vector3(0, h * .14f, .02f), new Vector3(w, .05f, .08f));
            k.Box(new Vector3(0, -h / 2 - .06f, .08f), new Vector3(w + .26f, .06f, .22f));
            // carved gable
            k.Box(new Vector3(0, h / 2 + .12f, .04f), new Vector3(w + .22f, .10f, .12f));
            for (int i = -2; i <= 2; i++)
                k.Sphere(new Vector3(i * w * .22f, h / 2 + .19f, .04f), new Vector3(w * .11f, .07f + .03f * (2 - Mathf.Abs(i)), .05f), 5, 8);
            // shutters
            for (int s = -1; s <= 1; s += 2)
            {
                var p = new Vector3(s * (w / 2 + .05f + w * .24f), 0, .03f);
                k.Use(Mats.Blue);
                k.Box(p, new Vector3(w * .44f, h + .04f, .05f));
                Flower(k, p + Vector3.forward * .03f, w * .13f, Mats.Yellow, Mats.Red);
            }
            k.Pop();
        }

        public static void Door(MeshKit k, Vector3 bottom, float w, float h)
        {
            k.Push(bottom);
            k.Use(Mats.WoodDark);
            k.Box(new Vector3(0, h / 2, 0), new Vector3(w, h, .08f));
            k.Use(Mats.Blue);
            for (int s = -1; s <= 1; s += 2) k.Box(new Vector3(s * (w / 2 + .05f), h / 2, .03f), new Vector3(.12f, h + .1f, .14f));
            k.Box(new Vector3(0, h + .05f, .03f), new Vector3(w + .3f, .14f, .16f));
            k.Use(Mats.Steel);
            k.Sphere(new Vector3(w * .36f, h * .48f, .07f), Vector3.one * .045f);
            k.Use(Mats.Stone);
            k.Box(new Vector3(0, -.1f, .55f), new Vector3(w + .6f, .22f, .9f));
            k.Pop();
        }

        /// <summary>Whitewashed hata. Closed shell (no interior).</summary>
        public static GameObject Hata(string name, float w, float h, float d, bool ornament, bool shingles = false)
        {
            var k = new MeshKit();
            // earthen bench around the base (pryzba), painted ochre
            k.Use(Mats.Ochre);
            k.Loft(new List<Vector3[]>
            {
                RoundRect(w / 2 + .42f, d / 2 + .42f, -.4f, .2f), RoundRect(w / 2 + .40f, d / 2 + .40f, .38f, .2f),
                RoundRect(w / 2 + .30f, d / 2 + .30f, .45f, .2f), RoundRect(w / 2 - .1f, d / 2 - .1f, .47f, .1f),
            });
            // slightly battered walls with rounded corners
            k.Use(Mats.Plaster);
            k.Loft(new List<Vector3[]>
            {
                RoundRect(w / 2 + .05f, d / 2 + .05f, 0, .22f), RoundRect(w / 2, d / 2, h * .5f, .22f), RoundRect(w / 2 - .04f, d / 2 - .04f, h + .3f, .22f),
            });
            float fz = d / 2 + .03f;
            Door(k, new Vector3(0, .42f, fz), 1.0f, 2.0f);
            for (int s = -1; s <= 1; s += 2)
            {
                Window(k, new Vector3(s * w * .31f, 1.75f, fz), .82f, .92f);
                k.Push(new Vector3(s * (w / 2 + .02f), 0, 0), s * 90);
                Window(k, new Vector3(0, 1.75f, 0), .82f, .92f);
                k.Pop();
            }
            if (ornament)
            {
                Vine(k, new Vector3(0, h - .12f, fz - .03f), w * .9f, .17f);
                for (int s = -1; s <= 1; s += 2) Vine(k, new Vector3(s * w * .31f, .88f, fz), 1.5f, .13f);
            }
            float rh = Mathf.Min(w, d) * .48f;
            ThatchRoof(k, w, d, h + .3f, rh, 3, .8f, shingles ? Mats.Shingle : null);
            // chimney
            var ch = new Vector3(w * .2f, h + rh * .55f, -d * .12f);
            k.Use(Mats.Plaster);
            k.Box(ch + Vector3.up * .75f, new Vector3(.62f, 1.9f, .62f));
            k.Box(ch + Vector3.up * 1.72f, new Vector3(.8f, .18f, .8f));
            k.Use(Mats.Red);
            k.Box(ch + Vector3.up * 1.5f, new Vector3(.64f, .08f, .64f));
            k.Use(Mats.Black);
            k.Box(ch + Vector3.up * 1.82f, new Vector3(.4f, .02f, .4f));
            return k.ToObject(name);
        }

        /// <summary>Straight woven wattle fence (tyn) from a to b.</summary>
        public static void Wattle(MeshKit k, Vector3 a, Vector3 b, int seed, bool pots = true, float h = 1.15f)
        {
            var dir = b - a;
            float len = dir.magnitude;
            var rng = new System.Random(seed);
            float F() => (float)rng.NextDouble();
            int posts = Mathf.Max(2, Mathf.RoundToInt(len / .75f) + 1);
            float step = len / (posts - 1);
            k.Push(a, Quaternion.FromToRotation(Vector3.right, dir / len), Vector3.one);
            for (int i = 0; i < posts; i++)
            {
                float ph = h + .18f + F() * .22f, lean = (F() - .5f) * .08f;
                k.Use(Mats.WoodDark);
                k.Cyl(new Vector3(i * step, -.3f, 0), new Vector3(i * step + lean, ph, lean), .055f, .04f, 6);
                if (pots && F() < .22f)
                {
                    k.Use(Mats.Clay);
                    k.Lathe(new Vector3(i * step + lean, ph - .12f, lean), new Vector2[] { new(.075f, 0), new(.10f, .03f), new(.09f, .07f), new(.15f, .14f), new(.13f, .24f), new(.07f, .31f), new(0, .32f) }, 10, true);
                }
            }
            k.Use(Mats.Wicker);
            int rows = Mathf.RoundToInt(h / .105f);
            for (int r = 0; r < rows; r++)
            {
                float y = .06f + r * .105f, tone = .75f + .4f * F();
                k.Tint = new Color(tone, tone, tone);
                var path = new List<Vector3>();
                for (int i = 0; i <= (posts - 1) * 2; i++)
                    path.Add(new Vector3(i * step / 2, y + (F() - .5f) * .03f, i % 2 == 0 ? ((i / 2 + r) % 2 == 0 ? .075f : -.075f) : 0));
                k.Tube(path, .05f, .05f, 5);
            }
            k.Pop();
        }

        public static GameObject Sunflower(int seed)
        {
            var rng = new System.Random(seed);
            float F(float a, float b) => a + (b - a) * (float)rng.NextDouble();
            var k = new MeshKit();
            float h = F(1.5f, 2.2f);
            k.Use(Mats.Plant("Stem", Mats.Rgb(86, 132, 54), 2, false));
            k.Cyl(Vector3.zero, new Vector3(0, h, 0), .035f, .025f, 6);
            k.Use(Mats.Plant("SunLeaf", Mats.Rgb(78, 138, 50)));
            for (int i = 0; i < 7; i++)
            {
                k.Push(new Vector3(0, h * (.2f + .1f * i), 0), Quaternion.Euler(F(-5, 25), i * 137, 0), Vector3.one * F(.8f, 1.2f));
                k.Quad(Vector3.zero, new Vector3(.16f, .06f, .25f), new Vector3(0, -.06f, .52f), new Vector3(-.16f, .06f, .25f), Vector3.up);
                k.Pop();
            }
            k.Push(new Vector3(0, h, .02f), Quaternion.Euler(F(50, 72), 0, 0), Vector3.one);
            k.Use(Mats.Plant("SunPetal", Mats.Rgb(250, 188, 28)));
            for (int i = 0; i < 18; i++)
            {
                k.Push(Vector3.zero, Quaternion.Euler(0, i * 20 + F(-5, 5), 0), Vector3.one);
                k.Quad(new Vector3(0, .02f, .12f), new Vector3(.055f, .05f, .22f), new Vector3(0, .03f, .35f), new Vector3(-.055f, .05f, .22f), Vector3.up);
                k.Pop();
            }
            k.Use(Mats.Plant("SunHeart", Mats.Rgb(74, 46, 24), 2, false));
            k.Sphere(new Vector3(0, .02f, 0), new Vector3(.17f, .06f, .17f), 6, 12);
            k.Pop();
            return k.ToObject("Sunflower");
        }

        /// <summary>A square chunk of blade grass. density(x,z) is 0..1, height(x,z) is the ground height.</summary>
        public static GameObject GrassChunk(Vector3 origin, float size, int blades, System.Func<float, float, float> density, System.Func<float, float, float> height, int seed)
        {
            var rng = new System.Random(seed);
            float F() => (float)rng.NextDouble();
            var k = new MeshKit();
            k.Use(Mats.GrassBlade);
            bool any = false;
            Color lo = new(.035f, .085f, .012f), hi = new(.15f, .29f, .035f), dry = new(.36f, .33f, .07f);
            for (int i = 0; i < blades; i++)
            {
                var p = new Vector3(F() * size, 0, F() * size);
                var w = origin + p;
                if (F() > density(w.x, w.z)) continue;
                any = true;
                p.y = height(w.x, w.z) - origin.y;
                float noise = Mathf.PerlinNoise(w.x * .08f + 50, w.z * .08f + 50);
                float hgt = Mathf.Lerp(.16f, .42f, F()) * (.6f + noise * .9f), wd = .018f + F() * .014f;
                var r = Quaternion.Euler(0, F() * 360, 0);
                Vector3 lean = r * new Vector3(0, 0, hgt * (.2f + F() * .4f)), x = r * new Vector3(wd, 0, 0), mid = p + Vector3.up * hgt * .6f + lean * .35f;
                var tip = Color.Lerp(hi, dry, Mathf.Clamp01(F() * .7f + noise * .5f - .45f));
                k.Blade(p - x, p + x, mid + x * .7f, mid - x * .7f, p + Vector3.up * hgt + lean, lo, tip);
            }
            if (!any) return null;
            var go = k.ToObject("Grass");
            go.transform.position = origin;
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }
    }
}
