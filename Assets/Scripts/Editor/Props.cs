using System.Collections.Generic;
using UnityEngine;

namespace Sloboda.EditorTools
{
    /// <summary>Everything in the village that is not a house: church, stalls, farm buildings, furniture and small animals.</summary>
    public static class Props
    {
        static Vector3 V(float x, float y, float z) => new(x, y, z);
        static Material Hay => Mats.Tex("Hay", "thatch_roof_angled", new Color(2.1f, 1.75f, .75f), 1.2f, .02f, 1.2f);
        static Material Soil => Mats.Tex("Soil", "brown_mud_dry", new Color(.75f, .58f, .42f), 2f, .02f, 1.4f);
        static Material Linen => Mats.Flat("Linen", Mats.Rgb(240, 234, 220), .05f, 0, 0);

        static GameObject Root(string name, params GameObject[] kids)
        {
            var r = new GameObject(name);
            foreach (var k in kids) k.transform.SetParent(r.transform, false);
            return r;
        }

        static Transform Part(Transform parent, MeshKit k, string name, Vector3 at = default)
        {
            var go = k.ToObject(name, parent);
            go.transform.localPosition = at;
            return go.transform;
        }

        static void LogWalls(MeshKit k, float w, float h, float d, float skipFront = 0)
        {
            k.Use(Mats.Wood);
            float r = .16f;
            int n = Mathf.RoundToInt(h / (r * 1.8f));
            for (int i = 0; i < n; i++)
            {
                float y = r + i * h / n, tone = .82f + .25f * ((i * 37 % 10) / 10f);
                k.Tint = new Color(tone, tone, tone);
                k.Cyl(V(-w / 2 - .25f, y, -d / 2), V(w / 2 + .25f, y, -d / 2), r, r, 8);
                if (skipFront <= 0) k.Cyl(V(-w / 2 - .25f, y, d / 2), V(w / 2 + .25f, y, d / 2), r, r, 8);
                for (int s = -1; s <= 1; s += 2) k.Cyl(V(s * w / 2, y + r * .8f, -d / 2 - .25f), V(s * w / 2, y + r * .8f, d / 2 + .25f), r, r, 8);
            }
            k.Use(Mats.WoodDark);
            k.Box(V(0, h / 2, 0), V(w, h, d - .02f));
        }

        static void PlankDoor(MeshKit k, Vector3 c, float w, float h)
        {
            k.Use(Mats.WoodDark);
            k.Box(c, V(w, h, .08f));
            k.Use(Mats.Wood);
            k.Box(c + V(0, h * .3f, .05f), V(w, .12f, .04f));
            k.Box(c + V(0, -h * .3f, .05f), V(w, .12f, .04f));
            k.Box(c + V(0, 0, .05f), V(.12f, h * 1.02f, .04f), Quaternion.Euler(0, 0, Mathf.Atan2(w, h * .6f) * Mathf.Rad2Deg * .6f));
        }

        static void Cross(MeshKit k, Vector3 b, float h)
        {
            k.Use(Mats.Gold);
            k.Sphere(b, Vector3.one * h * .14f, 6, 10);
            k.Box(b + V(0, h * .5f, 0), V(h * .07f, h, h * .07f));
            k.Box(b + V(0, h * .68f, 0), V(h * .5f, h * .07f, h * .07f));
            k.Box(b + V(0, h * .87f, 0), V(h * .26f, h * .06f, h * .07f));
            k.Box(b + V(0, h * .34f, 0), V(h * .34f, h * .06f, h * .07f), Quaternion.Euler(0, 0, 18));
        }

        static Material Dome => Mats.Flat("Dome", Mats.Rgb(34, 104, 78), .45f, .25f);

        /// <summary>A pear-shaped Cossack-baroque dome on a drum; returns its top.</summary>
        static float Onion(MeshKit k, Vector3 c, float r, float drum)
        {
            k.Use(Mats.Plaster);
            k.Lathe(c, new Vector2[] { new(r * .78f, 0), new(r * .78f, drum) }, 8);
            k.Use(Mats.Gold);
            k.Lathe(c + V(0, drum, 0), new Vector2[] { new(r * .78f, -.1f), new(r * .92f, 0), new(r * .78f, .1f) }, 16);
            for (int i = 0; i < 8; i++)
            {
                float a = (i + .5f) * Mathf.PI / 4;
                k.Push(c + V(Mathf.Cos(a) * r * .73f, drum * .5f, Mathf.Sin(a) * r * .73f), Quaternion.Euler(0, 90 - a * Mathf.Rad2Deg, 0), Vector3.one);
                k.Use(Mats.Glass);
                k.Box(Vector3.zero, V(r * .2f, drum * .55f, .05f));
                k.Pop();
            }
            k.Use(Dome);
            k.Lathe(c + V(0, drum + .05f, 0), new Vector2[] { new(r * .85f, 0), new(r * 1.02f, r * .3f), new(r * 1.0f, r * .62f), new(r * .78f, r * .98f), new(r * .46f, r * 1.25f), new(r * .26f, r * 1.5f), new(r * .24f, r * 1.72f) }, 20);
            float t = drum + .05f + r * 1.72f;
            k.Use(Mats.Plaster);
            k.Lathe(c + V(0, t, 0), new Vector2[] { new(r * .22f, 0), new(r * .22f, r * .35f) }, 8);
            k.Use(Dome);
            k.Lathe(c + V(0, t + r * .33f, 0), new Vector2[] { new(r * .26f, 0), new(r * .30f, r * .14f), new(r * .16f, r * .34f), new(.03f, r * .55f) }, 14);
            Cross(k, c + V(0, t + r * .86f, 0), r * .95f);
            return t;
        }

        public static GameObject Church()
        {
            var k = new MeshKit();
            k.Use(Mats.Stone);
            k.Box(V(0, .2f, 0), V(6.8f, 1, 9.4f));
            k.Box(V(0, .1f, 5.1f), V(2.6f, .5f, 1.4f));
            k.Box(V(0, .3f, 4.8f), V(2.2f, .5f, 1));
            k.Use(Mats.Plaster);
            k.Box(V(0, 3, 0), V(6, 4.8f, 6));
            k.Box(V(0, 2.6f, 3.6f), V(3.8f, 4, 1.6f));
            k.Box(V(0, 2.6f, -3.6f), V(3.8f, 4, 1.6f));
            // corner pilasters and cornice
            foreach (var (x, z) in new[] { (-3f, -3f), (3f, -3f), (-3f, 3f), (3f, 3f) }) k.Box(V(x, 3, z), V(.5f, 4.9f, .5f));
            k.Use(Mats.Gold);
            k.Box(V(0, 5.35f, 0), V(6.5f, .16f, 6.5f));
            k.Use(Mats.Blue);
            k.Box(V(0, 1.0f, 0), V(6.08f, .5f, 6.08f));
            // hipped roofs
            k.Use(Dome);
            void Hip(Vector3 c, float w, float d, float h, float top)
            {
                Vector3 a = c + V(-w, 0, -d), b = c + V(w, 0, -d), e = c + V(w, 0, d), f = c + V(-w, 0, d), up = Vector3.up * h;
                Vector3 a2 = c + V(-top, h, -top), b2 = c + V(top, h, -top), e2 = c + V(top, h, top), f2 = c + V(-top, h, top);
                k.Quad(a, b, b2, a2, V(0, .5f, -1)); k.Quad(b, e, e2, b2, V(1, .5f, 0)); k.Quad(e, f, f2, e2, V(0, .5f, 1)); k.Quad(f, a, a2, f2, V(-1, .5f, 0));
                k.Quad(a2, b2, e2, f2, up);
            }
            Hip(V(0, 5.4f, 0), 3.5f, 3.5f, 1.6f, 1.6f);
            Hip(V(0, 4.6f, 3.9f), 2.2f, 1.2f, 1.2f, .25f);
            Hip(V(0, 4.6f, -3.9f), 2.2f, 1.2f, 1.2f, .25f);
            Onion(k, V(0, 6.9f, 0), 2.0f, 1.9f);
            Onion(k, V(0, 5.6f, 3.7f), .85f, .8f);
            Onion(k, V(0, 5.6f, -3.7f), .85f, .8f);
            // door, icon, windows
            k.Use(Mats.WoodDark);
            k.Box(V(0, 1.85f, 4.42f), V(1.5f, 2.4f, .1f));
            k.Use(Mats.Gold);
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * .82f, 1.85f, 4.44f), V(.14f, 2.5f, .14f));
            k.Box(V(0, 3.1f, 4.44f), V(1.8f, .14f, .16f));
            k.Use(Mats.Blue);
            k.Sphere(V(0, 3.75f, 4.4f), V(.45f, .45f, .05f), 6, 14);
            k.Use(Mats.Gold);
            k.Sphere(V(0, 3.75f, 4.42f), V(.28f, .34f, .05f), 6, 12);
            for (int s = -1; s <= 1; s += 2)
            {
                k.Push(V(s * 3.03f, 0, 0), s * 90);
                foreach (float x in new[] { -1.6f, 1.6f })
                {
                    k.Use(Mats.Glass); k.Box(V(x, 3.2f, 0), V(.7f, 1.7f, .06f)); k.Sphere(V(x, 4.05f, 0), V(.35f, .35f, .03f), 5, 10);
                    k.Use(Mats.Blue); k.Box(V(x - .4f, 3.2f, 0), V(.1f, 1.8f, .14f)); k.Box(V(x + .4f, 3.2f, 0), V(.1f, 1.8f, .14f)); k.Box(V(x, 2.3f, .04f), V(1.0f, .1f, .2f)); k.Box(V(x, 3.2f, .02f), V(.05f, 1.7f, .08f));
                }
                k.Pop();
            }
            Buildings.Vine(k, V(0, 4.95f, 3.03f), 5.4f, .16f);
            return k.ToObject("Church");
        }

        /// <summary>parts: bell, clapper, rope.</summary>
        public static (GameObject, Transform[]) BellTower()
        {
            var k = new MeshKit();
            k.Use(Mats.Stone);
            k.Box(V(0, .15f, 0), V(3.4f, .7f, 3.4f));
            foreach (var (x, z) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
            {
                k.Use(Mats.WoodDark);
                k.Cyl(V(x * 1.35f, .3f, z * 1.35f), V(x * 1.05f, 6.2f, z * 1.05f), .16f, .14f, 8);
            }
            k.Use(Mats.Wood);
            foreach (float y in new[] { 2f, 4.2f, 6.1f })
                for (int i = 0; i < 4; i++) { k.Push(Vector3.zero, i * 90); k.Box(V(0, y, 1.25f), V(2.7f, .18f, .14f)); k.Pop(); }
            for (int i = 0; i < 4; i++) { k.Push(Vector3.zero, i * 90); k.Box(V(0, 3.1f, 1.25f), V(.12f, 3.1f, .1f), Quaternion.Euler(0, 0, 48)); k.Pop(); }
            // shingled cap
            k.Use(Mats.Shingle);
            k.Lathe(V(0, 6.2f, 0), new Vector2[] { new(2.2f, 0), new(1.5f, .6f), new(.7f, 1.5f), new(.15f, 2.4f) }, 4, true);
            Cross(k, V(0, 8.6f, 0), .9f);
            var go = k.ToObject("BellTower");

            k = new MeshKit();
            k.Use(Mats.Gold);
            k.Lathe(V(0, -1.1f, 0), new Vector2[] { new(.62f, 0), new(.55f, .08f), new(.42f, .35f), new(.36f, .7f), new(.22f, .92f), new(0, 1.0f) }, 18, true);
            var bell = Part(go.transform, k, "Bell", V(0, 6.05f, 0));
            k = new MeshKit();
            k.Use(Mats.Black);
            k.Cyl(V(0, 0, 0), V(0, -1.15f, 0), .03f, .03f, 6);
            k.Sphere(V(0, -1.2f, 0), Vector3.one * .12f, 6, 8);
            var clap = Part(go.transform, k, "Clapper", V(0, 6f, 0));
            k = new MeshKit();
            k.Use(Mats.Wicker);
            k.Cyl(V(0, 5f, 0), V(0, 1.3f, 0), .03f, .03f, 6);
            k.Sphere(V(0, 1.25f, 0), Vector3.one * .09f, 6, 8);
            var rope = Part(go.transform, k, "Rope", V(.35f, 0, .35f));
            return (go, new[] { bell, clap, rope });
        }

        /// <summary>Shadoof well. parts: beam, hanging rope, bucket, water.</summary>
        public static (GameObject, Transform[]) Well()
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            for (int i = 0; i < 4; i++)
            {
                float y = .12f + i * .24f;
                for (int s = -1; s <= 1; s += 2)
                {
                    k.Cyl(V(-.95f, y, s * .7f), V(.95f, y, s * .7f), .13f, .13f, 7);
                    k.Cyl(V(s * .7f, y + .12f, -.95f), V(s * .7f, y + .12f, .95f), .13f, .13f, 7);
                }
            }
            k.Use(Mats.Flat("WellWater", Mats.Rgb(30, 62, 78), .9f, 0, .2f));
            k.Box(V(0, .55f, 0), V(1.3f, .02f, 1.3f));
            k.Use(Mats.WoodDark);
            k.Cyl(V(-2.6f, -.3f, 0), V(-2.6f, 3.4f, 0), .16f, .12f, 8);
            k.Cyl(V(-2.6f, 3.2f, 0), V(-2.75f, 3.9f, .28f), .09f, .06f, 6);
            k.Cyl(V(-2.6f, 3.2f, 0), V(-2.75f, 3.9f, -.28f), .09f, .06f, 6);
            var go = k.ToObject("Well");
            k = new MeshKit();
            k.Use(Mats.Wood);
            k.Cyl(V(-2.4f, 0, 0), V(2.75f, 0, 0), .12f, .06f, 7);
            k.Use(Mats.Stone);
            k.Sphere(V(-2.3f, -.15f, 0), V(.35f, .28f, .3f), 6, 8);
            var beam = Part(go.transform, k, "Beam", V(-2.6f, 3.5f, 0));
            var hang = new GameObject("Hang").transform;
            hang.SetParent(beam, false);
            hang.localPosition = V(2.65f, 0, 0);
            k = new MeshKit();
            k.Use(Mats.WoodDark);
            k.Cyl(V(0, 0, 0), V(0, -2.6f, 0), .025f, .025f, 5);
            k.ToObject("Pole", hang);
            k = new MeshKit();
            Bucket(k, V(0, -3.05f, 0), 1);
            var bucket = Part(hang, k, "Bucket");
            k = new MeshKit();
            k.Use(Mats.Flat("WellWater", Mats.Rgb(30, 62, 78), .9f, 0, .2f));
            k.Cyl(V(0, -2.78f, 0), V(0, -2.76f, 0), .2f, .2f, 12);
            var water = Part(hang, k, "Water");
            beam.localRotation = Quaternion.Euler(0, 0, 18);
            return (go, new[] { beam, hang, bucket, water });
        }

        public static void Bucket(MeshKit k, Vector3 b, float s)
        {
            k.Use(Mats.Wood);
            k.Lathe(b, new Vector2[] { new(0, .02f), new(.16f * s, 0), new(.22f * s, .36f * s), new(.2f * s, .36f * s), new(.15f * s, .04f) }, 14, true);
            k.Use(Mats.Steel);
            foreach (float y in new[] { .07f, .27f }) k.Lathe(b, new Vector2[] { new((.172f + y * .16f) * s, (y - .02f) * s), new((.178f + y * .16f) * s, (y + .02f) * s) }, 14);
            var path = new List<Vector3>();
            for (int i = 0; i <= 8; i++) { float a = i * Mathf.PI / 8; path.Add(b + V(Mathf.Cos(a) * .21f * s, (.34f + Mathf.Sin(a) * .2f) * s, 0)); }
            k.Tube(path, .012f * s, .012f * s, 5);
        }

        public static GameObject Stall(bool smith)
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            k.Box(V(0, .98f, 0), V(3.4f, .1f, 1.3f));
            for (int i = 0; i < 9; i++) k.Box(V(-1.5f + i * .375f, .48f, .55f), V(.34f, .94f, .05f));
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * 1.62f, .48f, 0), V(.06f, .94f, 1.15f));
            k.Use(Mats.WoodDark);
            for (int s = -1; s <= 1; s += 2)
            {
                k.Cyl(V(s * 1.6f, 0, -.6f), V(s * 1.6f, 2.75f, -.6f), .07f, .06f, 7);
                k.Cyl(V(s * 1.6f, 0, .65f), V(s * 1.6f, 2.35f, .65f), .07f, .06f, 7);
            }
            // striped awning with scalloped edge
            var a = smith ? Mats.Flat("StripeGrey", Mats.Rgb(62, 78, 108), .05f) : Mats.Red;
            for (int i = 0; i < 10; i++)
            {
                float x0 = -1.9f + i * .38f, x1 = x0 + .38f;
                k.Use(i % 2 == 0 ? a : Linen);
                k.Quad(V(x0, 2.85f, -.8f), V(x1, 2.85f, -.8f), V(x1, 2.68f, .1f), V(x0, 2.68f, .1f), Vector3.up, true);
                k.Quad(V(x0, 2.68f, .1f), V(x1, 2.68f, .1f), V(x1, 2.36f, 1.0f), V(x0, 2.36f, 1.0f), Vector3.up, true);
                float xm = (x0 + x1) / 2;
                k.Tri(V(x0, 2.36f, 1), V(x1, 2.36f, 1), V(xm, 2.08f, 1.02f), Vector3.forward, true);
            }
            if (smith)
            {
                k.Use(Mats.WoodDark);
                k.Cyl(V(-2.5f, 0, .2f), V(-2.5f, .55f, .2f), .34f, .3f, 10);
                k.Use(Mats.Steel);
                k.Box(V(-2.5f, .64f, .2f), V(.5f, .16f, .26f));
                k.Box(V(-2.5f, .78f, .2f), V(.85f, .14f, .3f));
                k.Sphere(V(-2.92f, .78f, .2f), V(.3f, .07f, .12f), 5, 8);
                k.Push(V(-1.1f, 1.06f, .1f), Quaternion.Euler(90, 30, 0), Vector3.one); ItemModels.Build(k, "sword"); k.Pop();
                k.Push(V(-.5f, 1.06f, .15f), Quaternion.Euler(90, -25, 0), Vector3.one * .9f); ItemModels.Build(k, "axe"); k.Pop();
                k.Push(V(.2f, 1.03f, .15f), Quaternion.Euler(0, 20, 0), Vector3.one * 1.1f); ItemModels.Build(k, "bucket"); k.Pop();
                k.Push(V(.85f, 1.06f, .1f), Quaternion.Euler(0, 100, 90), Vector3.one * 1.4f); ItemModels.Build(k, "pistol"); k.Pop();
                k.Push(V(1.35f, 1.04f, 0), Quaternion.Euler(0, 20, 0), Vector3.one * 1.1f); ItemModels.Build(k, "cossack_boots"); k.Pop();
                // a brick forge behind
                k.Use(Mats.Stone);
                k.Box(V(-2.2f, .5f, -2.1f), V(1.5f, 1, 1.2f));
                k.Box(V(-2.2f, 1.6f, -2.5f), V(1.1f, 1.6f, .45f));
                k.Use(Mats.Get("Ember", m => { m.SetColor("_BaseColor", Mats.Rgb(60, 20, 10)); m.SetColor("_EmissionColor", new Color(1.6f, .42f, .06f)); m.SetFloat("_SnowAmt", 0); }));
                k.Box(V(-2.2f, 1.02f, -2), V(.8f, .06f, .6f));
            }
            else
            {
                string[] goods = { "apple", "bread", "cow_cheese", "honey", "milk", "pear", "plum" };
                for (int i = 0; i < goods.Length; i++)
                {
                    float x = -1.4f + i * .46f;
                    if (goods[i] is "apple" or "pear" or "plum")
                    {
                        k.Use(Mats.Wicker);
                        k.Lathe(V(x, 1.03f, .25f), new Vector2[] { new(.16f, 0), new(.23f, .16f), new(.2f, .16f), new(.14f, .02f) }, 12, true);
                        for (int j = 0; j < 7; j++) { k.Push(V(x + Mathf.Cos(j) * .1f * (j > 0 ? 1 : 0), 1.12f + (j == 0 ? .08f : 0), .25f + Mathf.Sin(j) * .1f * (j > 0 ? 1 : 0)), j * 50); k.Push(Vector3.zero, Quaternion.identity, Vector3.one * .6f); ItemModels.Build(k, goods[i]); k.Pop(); k.Pop(); }
                    }
                    else { k.Push(V(x, 1.03f, .15f), 20 * i); ItemModels.Build(k, goods[i]); k.Pop(); }
                }
                // strings of onion and dried fish
                for (int j = 0; j < 6; j++) { k.Use(Mats.Flat("Onion", Mats.Rgb(190, 120, 50), .3f, 0, 0)); k.Sphere(V(1.45f, 2.25f - j * .13f, .62f + (j % 2) * .06f), Vector3.one * .08f, 5, 7); }
            }
            return k.ToObject(smith ? "SmithStall" : "FoodStall");
        }

        public static GameObject Granary()
        {
            var k = new MeshKit();
            k.Push(V(0, .55f, 0));
            LogWalls(k, 3.6f, 2.4f, 3);
            PlankDoor(k, V(0, 1.0f, 1.68f), 1.1f, 1.9f);
            k.Use(Mats.Wood);
            k.Box(V(0, -.05f, 1.3f), V(4.4f, .14f, 5.2f));
            for (int s = -1; s <= 1; s += 2)
            {
                k.Cyl(V(s * 1.95f, 0, 3.6f), V(s * 1.95f, 2.6f, 3.6f), .1f, .09f, 8);
                k.Box(V(s * 1.45f, .75f, 3.6f), V(1f, .1f, .08f));
            }
            k.Box(V(0, 2.6f, 3.6f), V(4.3f, .16f, .16f));
            k.Pop();
            k.Push(V(0, 0, .95f)); Buildings.ThatchRoof(k, 4.1f, 5.6f, 3.1f, 1.9f, 3, .5f); k.Pop();
            k.Use(Mats.Stone);
            foreach (float x in new[] { -1.8f, 0, 1.8f }) foreach (float z in new[] { -1.2f, 1.3f, 3.6f }) k.Box(V(x, .1f, z), V(.5f, .8f, .5f));
            k.Box(V(0, .1f, 4.3f), V(1.6f, .4f, .7f));
            k.Push(V(-1.3f, .6f, 2.7f)); Sack(k, V(0, 0, 0), .5f, Linen); Sack(k, V(.55f, 0, .1f), .42f, Linen); k.Pop();
            k.Push(V(1.4f, .62f, 2.6f)); Barrel(k, Vector3.zero, .34f, .8f); k.Pop();
            return k.ToObject("Granary");
        }

        public static void Sack(MeshKit k, Vector3 b, float s, Material mat)
        {
            k.Use(mat);
            k.Lathe(b, new Vector2[] { new(0, 0), new(.42f * s, .02f * s), new(.52f * s, .35f * s), new(.48f * s, .8f * s), new(.2f * s, 1.12f * s), new(.12f * s, 1.2f * s), new(.24f * s, 1.38f * s), new(0, 1.3f * s) }, 12, true);
            k.Use(Mats.Wicker);
            k.Lathe(b + V(0, 1.18f * s, 0), new Vector2[] { new(.13f * s, -.04f * s), new(.17f * s, 0), new(.13f * s, .04f * s) }, 10);
        }

        public static void Barrel(MeshKit k, Vector3 b, float r, float h)
        {
            k.Use(Mats.Wood);
            k.Lathe(b, new Vector2[] { new(0, 0), new(r * .82f, 0), new(r * .96f, h * .25f), new(r, h * .5f), new(r * .96f, h * .75f), new(r * .82f, h), new(0, h) }, 16);
            k.Use(Mats.Steel);
            foreach (float t in new[] { .12f, .34f, .66f, .88f })
            {
                float rr = r * (.845f + .165f * Mathf.Sin(t * Mathf.PI));
                k.Lathe(b, new Vector2[] { new(rr, h * t - .025f), new(rr + .008f, h * t + .025f) }, 16);
            }
        }

        public static GameObject Cowshed()
        {
            var k = new MeshKit();
            LogWalls(k, 8.5f, 2.9f, 5);
            for (int s = -1; s <= 1; s += 2) PlankDoor(k, V(s * 2f, 1.15f, 2.7f), 1.6f, 2.3f);
            Buildings.ThatchRoof(k, 8.8f, 5.3f, 3.1f, 2.4f, 4, .6f);
            // lean-to over the trough
            k.Use(Mats.WoodDark);
            foreach (float x in new[] { -3.8f, 0, 3.8f }) k.Cyl(V(x, 0, 4.3f), V(x, 2.2f, 4.3f), .11f, .1f, 8);
            k.Use(Mats.Thatch);
            k.Box(V(0, 2.45f, 3.6f), V(8.8f, .2f, 2.2f), Quaternion.Euler(14, 0, 0));
            k.Use(Mats.Wood);
            k.Box(V(0, .4f, 3.5f), V(6.8f, .12f, .8f));
            for (int s = -1; s <= 1; s += 2) { k.Box(V(0, .62f, 3.5f + s * .42f), V(6.8f, .5f, .08f)); k.Box(V(s * 3.4f, .4f, 3.5f), V(.1f, .8f, .9f)); }
            k.Use(Hay);
            k.Sphere(V(0, .65f, 3.5f), V(3.3f, .32f, .4f), 6, 20);
            return k.ToObject("Cowshed");
        }

        public static GameObject CoopHouse()
        {
            var k = new MeshKit();
            k.Push(V(0, .35f, 0));
            LogWalls(k, 4f, 1.9f, 3);
            k.Use(Mats.Black);
            k.Box(V(0, .5f, 1.66f), V(.7f, .95f, .05f));
            k.Use(Mats.Blue);
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * .42f, .5f, 1.68f), V(.1f, 1.05f, .1f));
            k.Box(V(0, 1.02f, 1.68f), V(.95f, .1f, .1f));
            k.Pop();
            k.Use(Mats.Stone);
            foreach (float x in new[] { -1.7f, 1.7f }) foreach (float z in new[] { -1.2f, 1.2f }) k.Box(V(x, .1f, z), V(.5f, .6f, .5f));
            k.Use(Mats.Wood);
            k.Box(V(0, .22f, 2.3f), V(.6f, .06f, 1.5f), Quaternion.Euler(18, 0, 0));
            for (int i = 0; i < 4; i++) k.Box(V(0, .42f - i * .12f, 1.85f + i * .35f), V(.6f, .05f, .05f));
            Buildings.ThatchRoof(k, 4.3f, 3.3f, 2.3f, 1.5f, 3, .4f);
            return k.ToObject("Coop");
        }

        /// <summary>parts: millet.</summary>
        public static (GameObject, Transform[]) Feeder()
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            k.Box(V(0, .08f, 0), V(2.2f, .08f, .5f));
            for (int s = -1; s <= 1; s += 2) { k.Box(V(0, .16f, s * .27f), V(2.2f, .24f, .06f)); k.Box(V(s * 1.1f, .16f, 0), V(.06f, .24f, .56f)); }
            var go = k.ToObject("Feeder");
            k = new MeshKit();
            k.Use(Mats.Flat("Millet", Mats.Rgb(222, 184, 70), .05f));
            k.Sphere(V(0, .14f, 0), V(1.02f, .13f, .24f), 5, 18);
            return (go, new[] { Part(go.transform, k, "Millet") });
        }

        /// <summary>Hay-drying rack under a four-post roof. parts: dry hay, fresh grass.</summary>
        public static (GameObject, Transform[]) Dryer()
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            foreach (float x in new[] { -1.5f, 1.5f }) foreach (float z in new[] { -1.2f, 1.2f }) k.Cyl(V(x, -.2f, z), V(x, 3.2f, z), .1f, .08f, 7);
            k.Use(Mats.Wood);
            foreach (float y in new[] { .45f, 2.6f }) foreach (float z in new[] { -1.2f, 1.2f }) k.Cyl(V(-1.6f, y, z), V(1.6f, y, z), .06f, .06f, 6);
            for (int i = 0; i < 8; i++) k.Cyl(V(-1.4f + i * .4f, .52f, -1.3f), V(-1.4f + i * .4f, .52f, 1.3f), .05f, .05f, 5);
            k.Use(Mats.Thatch);
            k.Lathe(V(0, 2.75f, 0), new Vector2[] { new(2.4f, 0), new(2.3f, .12f), new(1.1f, .85f), new(0, 1.5f) }, 12, true);
            var go = k.ToObject("Dryer");
            k = new MeshKit();
            k.Use(Hay);
            k.Sphere(V(0, .55f, 0), V(1.22f, 1.5f, .95f), 10, 16, .5f, 1);
            var dry = Part(go.transform, k, "Hay");
            k = new MeshKit();
            k.Use(Mats.Tex("HayGreen", "thatch_roof_angled", new Color(.75f, 1.05f, .35f), 1.2f, .02f, 1.2f));
            k.Sphere(V(0, .55f, 0), V(1.22f, 1.2f, .95f), 10, 16, .5f, 1);
            var wet = Part(go.transform, k, "Grass");
            return (go, new[] { dry, wet });
        }

        /// <summary>parts: one bundle per stored hay.</summary>
        public static (GameObject, Transform[]) HayBarn(int capacity)
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            foreach (float x in new[] { -1.9f, 1.9f }) foreach (float z in new[] { -1.5f, 1.5f }) k.Cyl(V(x, -.2f, z), V(x, 2.8f, z), .13f, .11f, 8);
            k.Use(Mats.Wood);
            for (int i = 0; i < 12; i++)
            {
                k.Box(V(-1.9f + i * .345f, 1.2f, -1.5f), V(.31f, 2.4f, .06f));
                if (i < 9) for (int s = -1; s <= 1; s += 2) k.Box(V(s * 1.9f, 1.2f, -1.4f + i * .35f), V(.06f, 2.4f, .31f));
            }
            k.Box(V(0, .08f, 0), V(3.8f, .12f, 3));
            Buildings.ThatchRoof(k, 4, 3.3f, 2.75f, 1.6f, 3, .5f);
            var go = k.ToObject("HayBarn");
            var parts = new List<Transform>();
            for (int i = 0; i < capacity; i++)
            {
                k = new MeshKit();
                k.Use(Hay);
                k.Sphere(Vector3.zero, V(.46f, .34f, .5f), 6, 10);
                k.Use(Mats.Wicker);
                k.Lathe(Vector3.zero, new Vector2[] { new(.2f, 0) , new(.21f, .01f) }, 8);
                int per = 4;
                var t = Part(go.transform, k, "Bundle", V(-1.35f + i % per * .9f, .42f + i / per / 2 * .58f, -.75f + i / per % 2 * .95f));
                t.localRotation = Quaternion.Euler(0, i * 47, 0);
                parts.Add(t);
            }
            return (go, parts.ToArray());
        }

        /// <summary>parts: working sign (milk), ready sign (cream).</summary>
        public static (GameObject, Transform[]) MilkBarrel()
        {
            var k = new MeshKit();
            Barrel(k, Vector3.zero, .55f, 1.1f);
            k.Use(Mats.WoodDark);
            k.Cyl(V(.2f, .9f, .05f), V(.36f, 1.75f, .1f), .035f, .03f, 6);
            var go = k.ToObject("MilkBarrel");
            k = new MeshKit();
            k.Use(Mats.Flat("MilkWhite", Mats.Rgb(240, 238, 228), .5f, 0, 0));
            k.Cyl(V(0, 1.1f, 0), V(0, 1.13f, 0), .42f, .42f, 16);
            var work = Part(go.transform, k, "Milk");
            k = new MeshKit();
            k.Use(Mats.Flat("Cream", Mats.Rgb(250, 238, 196), .4f, 0, 0));
            k.Sphere(V(0, 1.1f, 0), V(.43f, .16f, .43f), 6, 14, .5f, 1);
            return (go, new[] { work, Part(go.transform, k, "Cream") });
        }

        public static (GameObject, Transform[]) CheesePress()
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            k.Box(V(0, .5f, 0), V(1.3f, .12f, .9f));
            foreach (float x in new[] { -.55f, .55f }) foreach (float z in new[] { -.35f, .35f }) k.Box(V(x, .22f, z), V(.1f, .5f, .1f));
            k.Use(Mats.WoodDark);
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * .5f, 1.1f, 0), V(.12f, 1.1f, .14f));
            k.Box(V(0, 1.65f, 0), V(1.3f, .18f, .2f));
            k.Use(Mats.Steel);
            k.Cyl(V(0, 1.05f, 0), V(0, 1.95f, 0), .05f, .05f, 8);
            k.Cyl(V(-.35f, 1.92f, 0), V(.35f, 1.92f, 0), .03f, .03f, 6);
            var go = k.ToObject("CheesePress");
            k = new MeshKit();
            k.Use(Linen);
            k.Cyl(V(0, .56f, 0), V(0, .82f, 0), .34f, .32f, 14);
            k.Use(Mats.Wood);
            k.Box(V(0, .95f, 0), V(.75f, .14f, .6f));
            var work = Part(go.transform, k, "Pressing");
            k = new MeshKit();
            k.Push(V(0, .57f, 0), Quaternion.identity, Vector3.one * 2); ItemModels.Build(k, "cow_cheese"); k.Pop();
            return (go, new[] { work, Part(go.transform, k, "Cheese") });
        }

        /// <summary>parts: heap, empty hole.</summary>
        public static (GameObject, Transform[]) Compost()
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            for (int i = 0; i < 4; i++)
            {
                k.Push(Vector3.zero, i * 90);
                for (int j = 0; j < 3; j++) k.Cyl(V(-1.5f, .15f + j * .25f, 1.4f), V(1.5f, .15f + j * .25f, 1.4f), .09f, .09f, 6);
                k.Cyl(V(1.4f, -.2f, 1.4f), V(1.4f, 1, 1.4f), .1f, .08f, 7);
                k.Pop();
            }
            var go = k.ToObject("Compost");
            k = new MeshKit();
            k.Use(Soil);
            k.Sphere(Vector3.zero, V(1.35f, .75f, 1.35f), 8, 16, .5f, 1);
            k.Use(Hay);
            for (int i = 0; i < 14; i++) k.Box(V(Mathf.Cos(i * 2.4f) * .9f, .42f, Mathf.Sin(i * 2.4f) * .9f), V(.5f, .03f, .04f), Quaternion.Euler(20, i * 70, 25));
            var heap = Part(go.transform, k, "Heap");
            k = new MeshKit();
            k.Use(Soil);
            k.Sphere(Vector3.zero, V(1.35f, .18f, 1.35f), 5, 14, .5f, 1);
            return (go, new[] { heap, Part(go.transform, k, "Empty") });
        }

        public static GameObject Pier()
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            for (int i = 0; i < 22; i++)
            {
                float t = .88f + .24f * (i * 29 % 10 / 10f);
                k.Tint = new Color(t, t, t);
                k.Box(V((i * 13 % 5 - 2) * .02f, .35f, -.9f + i * .38f), V(3.2f, .1f, .35f));
            }
            k.Use(Mats.WoodDark);
            foreach (float x in new[] { -1.4f, 1.4f })
            {
                k.Box(V(x * .8f, .25f, 3.2f), V(.16f, .16f, 8.2f));
                foreach (float z in new[] { .4f, 3.2f, 6.6f }) k.Cyl(V(x, -3, z), V(x, 1.2f, z), .13f, .12f, 8);
                k.Cyl(V(x, 1.05f, .4f), V(x, 1.05f, 6.6f), .05f, .05f, 6);
            }
            k.Push(V(-1, .4f, 6.2f)); Barrel(k, Vector3.zero, .3f, .7f); k.Pop();
            return k.ToObject("Pier");
        }

        /// <summary>A walk-in house with a real floor. Returns the swinging door leaf. Front faces +Z.</summary>
        public static (GameObject, Transform) PlayerHouse(float w, float h, float d)
        {
            var k = new MeshKit();
            const float t = .3f, dw = 1.3f, dh = 2.5f, sill = 1.05f, head = 1.95f, ww = .85f;
            float fz = d / 2;
            k.Use(Mats.Wood);
            k.Box(V(0, .04f, 0), V(w, .12f, d));
            k.Use(Mats.Plaster);
            k.Box(V(0, h / 2, -fz), V(w, h, t));
            for (int s = -1; s <= 1; s += 2)
            {
                // side wall with a window opening
                float x = s * w / 2;
                k.Use(Mats.Plaster);
                k.Box(V(x, sill / 2, 0), V(t, sill, d));
                k.Box(V(x, (head + h) / 2, 0), V(t, h - head, d));
                for (int q = -1; q <= 1; q += 2) k.Box(V(x, (sill + head) / 2, q * (ww / 2 + (d - ww) / 4)), V(t, head - sill, (d - ww) / 2));
                // front halves with a window opening
                float cx = s * (dw / 2 + w / 2) / 2, sw = w / 2 - dw / 2;
                k.Box(V(cx, sill / 2, fz), V(sw, sill, t));
                k.Box(V(cx, (head + h) / 2, fz), V(sw, h - head, t));
                for (int q = -1; q <= 1; q += 2) k.Box(V(cx + q * (ww / 2 + (sw - ww) / 4), (sill + head) / 2, fz), V((sw - ww) / 2, head - sill, t));
                Frame(k, V(cx, (sill + head) / 2, fz), 0, ww, head - sill);
                Frame(k, V(x, (sill + head) / 2, 0), s * 90, ww, head - sill);
            }
            k.Use(Mats.Plaster);
            k.Box(V(0, (dh + h) / 2, fz), V(dw, h - dh, t));
            // ceiling and beams
            k.Use(Mats.Wood);
            k.Box(V(0, h + .05f, 0), V(w, .1f, d));
            k.Use(Mats.WoodDark);
            for (int i = -2; i <= 2; i++) k.Box(V(i * w * .22f, h - .08f, 0), V(.2f, .2f, d));
            k.Use(Mats.Blue);
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * (dw / 2 + .04f), dh / 2, fz), V(.12f, dh, t + .1f));
            k.Box(V(0, dh + .06f, fz), V(dw + .3f, .14f, t + .12f));
            k.Use(Mats.Stone);
            k.Box(V(0, -.04f, fz + .6f), V(1.8f, .2f, .9f));
            // ochre bench outside, leaving the doorway clear
            k.Use(Mats.Ochre);
            k.Box(V(0, .1f, -fz - .3f), V(w + 1.0f, .7f, .4f));
            for (int s = -1; s <= 1; s += 2)
            {
                k.Use(Mats.Ochre);
                k.Box(V(s * (w / 2 + .3f), .1f, 0), V(.4f, .7f, d + .6f));
                k.Box(V(s * (dw / 2 + .6f + (w / 2 - dw / 2 - .4f) / 2), .1f, fz + .3f), V(w / 2 - dw / 2 - .4f, .7f, .4f));
                Buildings.Vine(k, V(s * 2.2f, .75f, fz + .16f), 1.6f, .12f);
            }
            Buildings.Vine(k, V(0, h - .35f, fz + .16f), w * .9f, .17f);
            Buildings.ThatchRoof(k, w, d, h + .15f, 3.1f, 4, .8f);
            k.Use(Mats.Plaster);
            k.Box(V(2.3f, h + 1.9f, -1.5f), V(.65f, 2.2f, .65f));
            k.Box(V(2.3f, h + 3f, -1.5f), V(.82f, .18f, .82f));
            // rug, table, icon corner with embroidered towel
            for (int i = 0; i < 9; i++) { k.Use(new[] { Mats.Red, Linen, Mats.Blue, Mats.Yellow }[i % 4]); k.Box(V(0, .11f, -1.2f + i * .28f), V(1.6f, .015f, .28f)); }
            k.Use(Mats.Wood);
            k.Box(V(2.6f, .85f, 2.2f), V(1.2f, .08f, 1.6f));
            foreach (float x in new[] { 2.1f, 3.1f }) foreach (float z in new[] { 1.6f, 2.8f }) k.Box(V(x, .45f, z), V(.1f, .8f, .1f));
            k.Box(V(1.65f, .5f, 2.2f), V(.36f, .08f, 1.5f));
            foreach (float z in new[] { 1.6f, 2.8f }) k.Box(V(1.65f, .28f, z), V(.3f, .4f, .08f));
            k.Use(Linen);
            k.Box(V(2.6f, .9f, 2.2f), V(.7f, .02f, 1.64f));
            k.Push(V(2.6f, .91f, 2.4f)); ItemModels.Build(k, "bread"); k.Pop();
            k.Push(V(2.5f, .91f, 1.9f)); ItemModels.Build(k, "milk"); k.Pop();
            k.Use(Mats.Gold);
            k.Box(V(-3.55f, 2.3f, -3.4f), V(.5f, .6f, .06f), Quaternion.Euler(0, 45, 0));
            k.Use(Linen);
            for (int s = -1; s <= 1; s += 2) k.Box(V(-3.48f + s * .24f, 2.1f, -3.4f + s * .24f * -1), V(.2f, 1, .03f), Quaternion.Euler(0, 45, 0));
            var go = k.ToObject("PlayerHouse");
            // door leaf hinged on its left edge
            k = new MeshKit();
            k.Use(Mats.WoodDark);
            k.Box(V(dw / 2, dh / 2, 0), V(dw - .04f, dh, .08f));
            k.Use(Mats.Wood);
            foreach (float y in new[] { .4f, 1.7f }) k.Box(V(dw / 2, y, .05f), V(dw - .1f, .14f, .05f));
            k.Use(Mats.Steel);
            k.Sphere(V(dw - .15f, 1.05f, .08f), Vector3.one * .05f, 6, 8);
            var leaf = Part(go.transform, k, "Door", V(-dw / 2, .1f, fz));
            return (go, leaf);
        }

        static void Frame(MeshKit k, Vector3 c, float yaw, float w, float h)
        {
            k.Push(c, yaw);
            k.Use(Mats.Blue);
            for (int s = -1; s <= 1; s += 2) { k.Box(V(s * w / 2, 0, .05f), V(.1f, h + .14f, .36f)); k.Box(V(0, s * h / 2, .05f), V(w + .14f, .1f, .36f)); }
            k.Box(Vector3.zero, V(.05f, h, .06f));
            k.Box(V(0, .1f, 0), V(w, .05f, .06f));
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * (w / 2 + .27f), 0, .2f), V(.42f, h + .04f, .05f));
            k.Pop();
        }

        public static GameObject Bed()
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            k.Box(V(0, .3f, 0), V(1.2f, .14f, 2.1f));
            foreach (float x in new[] { -.55f, .55f }) foreach (float z in new[] { -1, 1f }) k.Box(V(x, .4f, z), V(.12f, .8f, .12f));
            k.Box(V(0, .7f, -1), V(1.2f, .6f, .08f));
            k.Use(Linen);
            k.Box(V(0, .43f, 0), V(1.1f, .16f, 2));
            k.Sphere(V(0, .58f, -.7f), V(.42f, .13f, .22f), 6, 12);
            k.Use(Mats.Red);
            k.Box(V(0, .48f, .35f), V(1.16f, .14f, 1.3f));
            k.Use(Mats.Yellow);
            for (int i = -1; i <= 1; i++) k.Box(V(0, .555f, .35f + i * .38f), V(1.17f, .01f, .06f));
            return k.ToObject("Bed");
        }

        public static GameObject Chest()
        {
            var k = new MeshKit();
            k.Use(Mats.Blue);
            k.Box(V(0, .36f, 0), V(1.3f, .55f, .7f));
            k.Push(V(0, .62f, 0), Quaternion.Euler(0, 0, 90), Vector3.one);
            k.Use(Mats.Blue);
            k.Cyl(V(0, -.67f, 0), V(0, .67f, 0), .36f, .36f, 16);
            k.Pop();
            k.Use(Mats.Steel);
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * .45f, .42f, 0), V(.08f, .62f, .74f));
            k.Box(V(0, .6f, .36f), V(.16f, .2f, .04f));
            Buildings.Vine(k, V(0, .34f, .36f), .8f, .1f);
            k.Use(Mats.WoodDark);
            foreach (float x in new[] { -.55f, .55f }) k.Box(V(x, .05f, 0), V(.14f, .1f, .7f));
            return k.ToObject("Chest");
        }

        public static GameObject Stove()
        {
            var k = new MeshKit();
            k.Use(Mats.Plaster);
            k.Box(V(0, .5f, 0), V(2, 1, 1.8f));
            k.Box(V(0, 1.35f, -.15f), V(2, .9f, 1.5f));
            k.Box(V(0, 2.45f, -.5f), V(1.0f, 1.6f, .8f));
            k.Use(Mats.Black);
            k.Box(V(0, 1.22f, .61f), V(.8f, .45f, .03f));
            k.Sphere(V(0, 1.44f, .6f), V(.4f, .25f, .03f), 6, 12);
            k.Use(Mats.Get("Ember", m => { m.SetColor("_BaseColor", Mats.Rgb(60, 20, 10)); m.SetColor("_EmissionColor", new Color(1.6f, .42f, .06f)); m.SetFloat("_SnowAmt", 0); }));
            k.Box(V(0, 1.05f, .63f), V(.5f, .08f, .04f));
            k.Use(Mats.Red);
            k.Box(V(0, .97f, .9f), V(2.02f, .08f, .04f));
            Buildings.Vine(k, V(0, .55f, .91f), 1.7f, .12f);
            k.Use(Mats.Clay);
            k.Lathe(V(.7f, 1, .7f), new Vector2[] { new(.09f, 0), new(.16f, .1f), new(.15f, .2f), new(.09f, .27f), new(.12f, .31f) }, 12, true);
            return k.ToObject("Stove");
        }

        public static GameObject WeaponRack()
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * 1.05f, 1, 0), V(.12f, 2, .14f));
            k.Use(Mats.Wood);
            foreach (float y in new[] { .55f, 1.55f }) k.Box(V(0, y, 0), V(2.1f, .14f, .1f));
            k.Box(V(0, 2.05f, .1f), V(2.5f, .08f, .5f));
            string[] w = { "sword", "cossack_saber", "axe", "hetman_saber" };
            for (int i = 0; i < w.Length; i++) { k.Push(V(-.75f + i * .5f, .75f, .1f), Quaternion.identity, Vector3.one * 1.05f); ItemModels.Build(k, w[i]); k.Pop(); }
            return k.ToObject("WeaponRack");
        }

        static GameObject Site(string name, float w, float d)
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            foreach (float x in new[] { -w, w }) foreach (float z in new[] { -d, d }) k.Cyl(V(x, -.2f, z), V(x, .7f, z), .06f, .05f, 6);
            k.Use(Mats.Wicker);
            k.Cyl(V(-w, .5f, -d), V(w, .5f, -d), .015f, .015f, 4); k.Cyl(V(w, .5f, -d), V(w, .5f, d), .015f, .015f, 4);
            k.Cyl(V(w, .5f, d), V(-w, .5f, d), .015f, .015f, 4); k.Cyl(V(-w, .5f, d), V(-w, .5f, -d), .015f, .015f, 4);
            k.Use(Mats.Wood);
            for (int i = 0; i < 5; i++) k.Cyl(V(-.8f, .12f + i / 3 * .22f, -.3f + (i % 3) * .26f + i / 3 * .13f), V(.8f, .12f + i / 3 * .22f, -.3f + (i % 3) * .26f + i / 3 * .13f), .12f, .12f, 7);
            return k.ToObject(name);
        }

        /// <summary>parts: site, built.</summary>
        public static (GameObject, Transform[]) Hives()
        {
            var k = new MeshKit();
            for (int i = 0; i < 4; i++)
            {
                var b = V(-2.1f + i * 1.4f, 0, i % 2 * .5f);
                k.Use(Mats.Wood);
                k.Cyl(b, b + V(0, .5f, 0), .06f, .06f, 6);
                k.Box(b + V(0, .5f, 0), V(.9f, .08f, .9f));
                k.Use(Hay);
                for (int j = 0; j < 7; j++) { float r = .42f * Mathf.Sqrt(1 - j * j / 56f); k.Lathe(b + V(0, .58f + j * .12f, 0), new Vector2[] { new(r - .05f, -.06f), new(r, 0), new(r - .05f, .06f) }, 14); }
                k.Sphere(b + V(0, 1.4f, 0), V(.2f, .1f, .2f), 5, 10);
                k.Use(Mats.Black);
                k.Sphere(b + V(0, .72f, .4f), V(.09f, .07f, .03f), 5, 8);
            }
            var built = k.ToObject("Built");
            var site = Site("Site", 2.5f, 1.2f);
            return (Root("Hives", site, built), new[] { site.transform, built.transform });
        }

        /// <summary>parts: site, built, sails.</summary>
        public static (GameObject, Transform[]) Mill()
        {
            var k = new MeshKit();
            k.Use(Mats.Stone);
            k.Lathe(Vector3.zero, new Vector2[] { new(2.6f, -.3f), new(2.5f, 1), new(0, 1.02f) }, 8);
            k.Use(Mats.Wood);
            k.Lathe(Vector3.zero, new Vector2[] { new(2.4f, 1), new(1.7f, 6.2f) }, 8);
            k.Use(Mats.WoodDark);
            for (int i = 0; i < 8; i++) { float a = i * Mathf.PI / 4; k.Cyl(V(Mathf.Cos(a) * 2.42f, 1, Mathf.Sin(a) * 2.42f), V(Mathf.Cos(a) * 1.72f, 6.2f, Mathf.Sin(a) * 1.72f), .09f, .08f, 6); }
            k.Use(Mats.Shingle);
            k.Lathe(V(0, 6.2f, 0), new Vector2[] { new(2.1f, 0), new(1.5f, .8f), new(.5f, 1.9f), new(0, 2.2f) }, 8);
            PlankDoor(k, V(0, 1.9f, 2.2f), 1.1f, 1.9f);
            k.Use(Mats.Stone);
            k.Box(V(0, .4f, 2.9f), V(1.6f, .8f, .8f));
            k.Use(Mats.WoodDark);
            k.Cyl(V(0, 6.4f, 1), V(0, 6.4f, 2.6f), .16f, .14f, 8);
            var built = k.ToObject("Built");
            k = new MeshKit();
            for (int i = 0; i < 4; i++)
            {
                k.Push(Vector3.zero, Quaternion.Euler(0, 0, i * 90), Vector3.one);
                k.Use(Mats.WoodDark);
                k.Box(V(0, 2.1f, 0), V(.14f, 4.2f, .12f));
                for (int j = 0; j < 8; j++) k.Box(V(.45f, .9f + j * .42f, 0), V(.9f, .05f, .05f));
                k.Use(Linen);
                k.Quad(V(.06f, .8f, -.04f), V(.9f, .8f, -.04f), V(.9f, 4.1f, -.04f), V(.06f, 4.1f, -.04f), Vector3.forward, true);
                k.Pop();
            }
            var sails = Part(built.transform, k, "Sails", V(0, 6.4f, 2.55f));
            var site = Site("Site", 2.4f, 2.4f);
            return (Root("Mill", site, built), new[] { site.transform, built.transform, sails });
        }

        /// <summary>parts: site, built, shuttle.</summary>
        public static (GameObject, Transform[]) Loom()
        {
            var k = new MeshKit();
            k.Use(Mats.Wood);
            foreach (float x in new[] { -.9f, .9f }) { foreach (float z in new[] { -.8f, .8f }) k.Box(V(x, .85f, z), V(.14f, 1.7f, .14f)); k.Box(V(x, 1.65f, 0), V(.12f, .14f, 1.8f)); k.Box(V(x, .5f, 0), V(.12f, .12f, 1.7f)); }
            k.Cyl(V(-1, .8f, .8f), V(1, .8f, .8f), .12f, .12f, 10);
            k.Cyl(V(-1, .9f, -.8f), V(1, .9f, -.8f), .14f, .14f, 10);
            k.Box(V(0, 1.55f, 0), V(1.9f, .1f, .12f));
            k.Use(Linen);
            k.Quad(V(-.75f, .92f, .8f), V(.75f, .92f, .8f), V(.75f, .98f, .1f), V(-.75f, .98f, .1f), Vector3.up, true);
            for (int i = 0; i < 16; i++) k.Cyl(V(-.75f + i * .1f, .98f, .1f), V(-.75f + i * .1f, 1.04f, -.8f), .006f, .006f, 3);
            k.Use(Mats.Red);
            for (int i = 0; i < 3; i++) k.Box(V(0, .935f + i * .006f, .7f - i * .12f), V(1.5f, .012f, .04f));
            k.Use(Mats.WoodDark);
            k.Box(V(0, .4f, 1.4f), V(1.2f, .08f, .4f));
            foreach (float x in new[] { -.5f, .5f }) k.Box(V(x, .2f, 1.4f), V(.08f, .4f, .3f));
            // small shelter
            foreach (float x in new[] { -1.8f, 1.8f }) foreach (float z in new[] { -1.4f, 1.9f }) k.Cyl(V(x, -.2f, z), V(x, 2.4f, z), .1f, .09f, 7);
            k.Push(V(0, 0, .25f)); Buildings.ThatchRoof(k, 3.8f, 3.6f, 2.6f, 1.3f, 2, .35f); k.Pop();
            var built = k.ToObject("Built");
            k = new MeshKit();
            k.Use(Mats.WoodDark);
            k.Sphere(Vector3.zero, V(.22f, .04f, .06f), 5, 8);
            var shuttle = Part(built.transform, k, "Shuttle", V(0, 1.03f, .05f));
            var site = Site("Site", 1.6f, 1.6f);
            return (Root("Loom", site, built), new[] { site.transform, built.transform, shuttle });
        }

        public static GameObject Tent(Color c)
        {
            var k = new MeshKit();
            k.Use(Mats.Flat("Tent" + ColorUtility.ToHtmlStringRGB(c), c, .03f));
            k.Quad(V(-1.6f, 0, -1.8f), V(-1.6f, 0, 1.8f), V(0, 2.2f, 1.8f), V(0, 2.2f, -1.8f), Vector3.left, true);
            k.Quad(V(1.6f, 0, -1.8f), V(1.6f, 0, 1.8f), V(0, 2.2f, 1.8f), V(0, 2.2f, -1.8f), Vector3.right, true);
            k.Tri(V(-1.6f, 0, -1.8f), V(1.6f, 0, -1.8f), V(0, 2.2f, -1.8f), Vector3.back, true);
            k.Tri(V(-1.6f, 0, 1.8f), V(-.3f, 0, 2.1f), V(0, 2.2f, 1.8f), Vector3.forward, true);
            k.Use(Mats.WoodDark);
            k.Cyl(V(0, 0, 1.8f), V(0, 2.5f, 1.8f), .06f, .05f, 6);
            return k.ToObject("Tent");
        }

        public static GameObject Campfire()
        {
            var k = new MeshKit();
            k.Use(Mats.Stone);
            for (int i = 0; i < 9; i++) { float a = i * .7f; k.Sphere(V(Mathf.Cos(a) * .7f, .08f, Mathf.Sin(a) * .7f), V(.2f, .15f, .18f), 5, 7); }
            k.Use(Mats.WoodDark);
            for (int i = 0; i < 5; i++) { float a = i * 1.26f; k.Cyl(V(Mathf.Cos(a) * .5f, .05f, Mathf.Sin(a) * .5f), V(0, .45f, 0), .07f, .05f, 6); }
            k.Use(Mats.Get("Flame", m => { m.SetColor("_BaseColor", Mats.Rgb(255, 140, 30)); m.SetColor("_EmissionColor", new Color(4, 1.4f, .2f)); m.SetFloat("_SnowAmt", 0); m.SetFloat("_Wind", 4); }));
            for (int i = 0; i < 3; i++) k.Lathe(V(Mathf.Cos(i * 2.1f) * .12f, .12f, Mathf.Sin(i * 2.1f) * .12f), new Vector2[] { new(.14f, 0), new(.17f, .2f), new(0, .8f - i * .15f) }, 7, true);
            return k.ToObject("Campfire");
        }

        // ------------------------------------------------------------------ crops

        static void Stalk(MeshKit k, System.Random r, Vector3 p, float h, Color lo, Color hi, float w = .02f)
        {
            float a = (float)r.NextDouble() * 6.28f, l = h * .12f;
            Vector3 x = V(Mathf.Cos(a) * w, 0, Mathf.Sin(a) * w), lean = V((float)r.NextDouble() - .5f, 0, (float)r.NextDouble() - .5f) * l * 2;
            k.Use(Mats.GrassBlade);
            k.Blade(p - x, p + x, p + x * .8f + V(0, h * .6f, 0) + lean * .4f, p - x * .8f + V(0, h * .6f, 0) + lean * .4f, p + V(0, h, 0) + lean, lo, hi);
        }

        static Material CropHead(string crop) => crop switch
        {
            "wheat" => Mats.Plant("HeadWheat", Mats.Rgb(230, 176, 70), 2, false), "barley" => Mats.Plant("HeadBarley", Mats.Rgb(214, 190, 110), 2, false),
            "oats" => Mats.Plant("HeadOats", Mats.Rgb(206, 196, 128), 2, false), "millet" => Mats.Plant("HeadMillet", Mats.Rgb(212, 150, 40), 2, false),
            "alfalfa" => Mats.Plant("HeadAlfalfa", Mats.Rgb(128, 78, 180), 2, false), _ => Mats.Plant("HeadPoppy", Mats.Rgb(206, 34, 28), 2, false),
        };

        /// <summary>parts: ripe crop, stubble. The bed is w by d.</summary>
        public static (GameObject, Transform[]) Crop(string crop, float w, float d, int seed)
        {
            var r = new System.Random(seed);
            float F(float a, float b) => a + (b - a) * (float)r.NextDouble();
            // ridged soil
            var k = new MeshKit();
            k.Use(Soil);
            int rows = Mathf.RoundToInt(d / .75f);
            for (int i = 0; i < rows; i++)
            {
                float z = -d / 2 + (i + .5f) * d / rows;
                k.Quad(V(-w / 2, -.05f, z - d / rows / 2), V(w / 2, -.05f, z - d / rows / 2), V(w / 2, .13f, z), V(-w / 2, .13f, z), V(0, 1, -.4f));
                k.Quad(V(-w / 2, .13f, z), V(w / 2, .13f, z), V(w / 2, -.05f, z + d / rows / 2), V(-w / 2, -.05f, z + d / rows / 2), V(0, 1, .4f));
            }
            var go = k.ToObject("Field_" + crop);
            var ripe = new GameObject("Ripe");
            ripe.transform.SetParent(go.transform, false);
            if (crop == "sunflower")
            {
                for (int i = 0; i < 9 * 6; i++)
                {
                    var s = Buildings.Sunflower(seed + i % 5);
                    s.transform.SetParent(ripe.transform, false);
                    s.transform.localPosition = V(-w / 2 + .6f + i % 9 * (w - 1.2f) / 8 + F(-.15f, .15f), .05f, -d / 2 + .6f + i / 9 * (d - 1.2f) / 5 + F(-.15f, .15f));
                    s.transform.localRotation = Quaternion.Euler(0, F(-30, 30), 0);
                    s.transform.localScale = Vector3.one * F(.85f, 1.1f);
                }
            }
            else
            {
                Color gl = new(.06f, .12f, .02f), gh = new(.2f, .36f, .06f), yl = new(.28f, .22f, .05f), yh = new(.62f, .46f, .14f);
                for (int cx = 0; cx < 3; cx++)
                {
                    k = new MeshKit();
                    float pw = w / 3;
                    int n = crop is "hemp" ? 260 : crop is "poppy" ? 420 : crop is "alfalfa" ? 1100 : 900;
                    for (int i = 0; i < n; i++)
                    {
                        var p = V(F(-pw / 2, pw / 2), .03f, F(-d / 2 + .15f, d / 2 - .15f));
                        float h;
                        switch (crop)
                        {
                            case "hemp":
                                h = F(1.7f, 2.3f);
                                Stalk(k, r, p, h, gl, gh, .025f);
                                for (int j = 0; j < 7; j++) { var q = p + V(0, h * (.25f + j * .1f), 0); k.Tint = Color.Lerp(gl, gh, .5f + j * .08f); float a = F(0, 6.28f), l = .28f - j * .02f; k.Use(Mats.GrassBlade); k.Tint = Color.Lerp(gl, gh, .5f + j * .08f); k.Tri(q, q + V(Mathf.Cos(a) * l + .03f, -.05f, Mathf.Sin(a) * l), q + V(Mathf.Cos(a) * l, .08f, Mathf.Sin(a) * l + .05f), Vector3.up, true); }
                                break;
                            case "poppy":
                                h = F(.6f, .95f);
                                Stalk(k, r, p, h, gl, gh, .012f);
                                if (i % 2 == 0) { k.Use(CropHead(crop)); k.Sphere(p + V(0, h, 0), V(.085f, .06f, .085f), 4, 7); k.Use(Mats.Plant("PoppyHeart", Mats.Rgb(30, 26, 24), 2, false)); k.Sphere(p + V(0, h + .04f, 0), V(.03f, .03f, .03f), 3, 5); }
                                break;
                            case "alfalfa":
                                h = F(.35f, .6f);
                                Stalk(k, r, p, h, gl, gh, .04f);
                                if (i % 4 == 0) { k.Use(CropHead(crop)); k.Sphere(p + V(0, h, 0), V(.04f, .06f, .04f), 3, 5); }
                                break;
                            default:
                                h = crop == "millet" ? F(.9f, 1.2f) : F(.8f, 1.1f);
                                Stalk(k, r, p, h, yl, yh, .016f);
                                k.Use(CropHead(crop));
                                k.Push(p + V(0, h, 0), Quaternion.Euler(F(-25, 25), F(0, 360), F(-25, 25)), Vector3.one);
                                float hw = crop == "oats" ? .05f : crop == "millet" ? .04f : .024f;
                                k.Sphere(V(0, .05f, 0), V(hw, .11f, hw), 3, 4);
                                k.Pop();
                                break;
                        }
                    }
                    Part(ripe.transform, k, "Plants", V((cx - 1) * pw, 0, 0)).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            k = new MeshKit();
            for (int i = 0; i < 400; i++) Stalk(k, r, V(F(-w / 2, w / 2), .03f, F(-d / 2, d / 2)), F(.08f, .16f), new(.3f, .24f, .08f), new(.5f, .4f, .16f), .015f);
            var stub = Part(go.transform, k, "Stubble");
            return (go, new[] { ripe.transform, stub });
        }

        public static Transform TallGrass(int seed)
        {
            var r = new System.Random(seed);
            float F(float a, float b) => a + (b - a) * (float)r.NextDouble();
            var k = new MeshKit();
            for (int i = 0; i < 420; i++)
            {
                float a = F(0, 6.28f), rad = Mathf.Sqrt(F(0, 1)) * 1.9f;
                Stalk(k, r, V(Mathf.Cos(a) * rad, -.05f, Mathf.Sin(a) * rad), F(.6f, 1.25f) * (1.1f - rad * .25f), new(.05f, .11f, .015f), new(.24f, .4f, .07f), .022f);
            }
            var go = k.ToObject("TallGrass");
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        /// <summary>One clump of ground grass for the terrain.</summary>
        public static GameObject GrassTuft(int seed)
        {
            var r = new System.Random(seed);
            float F(float a, float b) => a + (b - a) * (float)r.NextDouble();
            var k = new MeshKit();
            for (int i = 0; i < 16; i++)
            {
                float a = F(0, 6.28f), rad = Mathf.Sqrt(F(0, 1)) * .45f;
                var dry = F(0, 1) < .18f;
                Stalk(k, r, V(Mathf.Cos(a) * rad, -.03f, Mathf.Sin(a) * rad), F(.16f, .42f), new(.035f, .085f, .012f), dry ? new Color(.34f, .32f, .08f) : new Color(.15f, .29f, .035f), F(.018f, .032f));
            }
            return k.ToObject("GrassTuft" + seed);
        }

        public static GameObject FlowerTuft(int seed, Color c)
        {
            var r = new System.Random(seed);
            float F(float a, float b) => a + (b - a) * (float)r.NextDouble();
            var k = new MeshKit();
            for (int i = 0; i < 5; i++)
            {
                var p = V(F(-.4f, .4f), 0, F(-.4f, .4f));
                float h = F(.2f, .38f);
                Stalk(k, r, p, h, new(.035f, .085f, .012f), new(.12f, .25f, .03f), .01f);
                k.Use(Mats.GrassBlade);
                for (int j = 0; j < 5; j++)
                {
                    float a = j * 1.256f;
                    k.Tint = c;
                    var q = p + V(0, h, 0);
                    k.Tri(q, q + V(Mathf.Cos(a - .4f) * .06f, .02f, Mathf.Sin(a - .4f) * .06f), q + V(Mathf.Cos(a + .4f) * .06f, .02f, Mathf.Sin(a + .4f) * .06f), Vector3.up);
                }
            }
            return k.ToObject("FlowerTuft" + seed);
        }

        // ------------------------------------------------------------------ trees

        /// <summary>Dots of fruit on a crown of the given centre and radius.</summary>
        public static GameObject Fruit(Color c, Vector3 centre, Vector3 radius, float size, int n, int seed)
        {
            var r = new System.Random(seed);
            var k = new MeshKit();
            k.Use(Mats.Flat("Fruit" + ColorUtility.ToHtmlStringRGB(c), c, .45f, 0, 0));
            for (int i = 0; i < n; i++)
            {
                float y = 1 - 2 * (i + .5f) / n, a = i * 2.39996f, s = Mathf.Sqrt(1 - y * y), j = .86f + .2f * (float)r.NextDouble();
                k.Sphere(centre + V(Mathf.Cos(a) * s * radius.x, y * radius.y, Mathf.Sin(a) * s * radius.z) * j, Vector3.one * size, 5, 7);
            }
            return k.ToObject("Fruit");
        }

        static GameObject stump;
        /// <summary>Copies of one forest stump.</summary>
        public static GameObject SharedStump()
        {
            if (!stump) stump = Stump(.3f);
            var g = Object.Instantiate(stump);
            g.name = "Stump";
            stump.SetActive(false);
            g.SetActive(false);
            return g;
        }

        public static GameObject Cabin(float w, float h, float d)
        {
            var k = new MeshKit();
            LogWalls(k, w, h, d);
            float fz = d / 2 + .17f;
            PlankDoor(k, V(0, 1.05f, fz), 1.1f, 2);
            for (int s = -1; s <= 1; s += 2)
            {
                Buildings.Window(k, V(s * w * .31f, 1.45f, fz - .02f), .7f, .7f);
                k.Push(V(s * (w / 2 + .16f), 0, 0), s * 90); Buildings.Window(k, V(0, 1.45f, 0), .7f, .7f); k.Pop();
            }
            Buildings.ThatchRoof(k, w, d, h + .2f, 2.5f, 3, .7f, Mats.Shingle);
            k.Use(Mats.Stone);
            k.Box(V(1.6f, 4.4f, -.8f), V(.7f, 3, .7f));
            k.Box(V(0, -.05f, fz + .4f), V(1.6f, .2f, .9f));
            // firewood stack
            for (int i = 0; i < 15; i++) { k.Use(Mats.WoodDark); var p = V(-w / 2 - .9f, .12f + i / 5 * .23f, -1.2f + i % 5 * .25f + i / 5 % 2 * .12f); k.Cyl(p - Vector3.right * .4f, p + Vector3.right * .4f, .12f, .12f, 7); }
            return k.ToObject("Cabin");
        }

        public static GameObject Stump(float r)
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            k.Lathe(Vector3.zero, new Vector2[] { new(r * 1.5f, -.2f), new(r * 1.1f, .1f), new(r, .4f) }, 10);
            k.Use(Mats.Wicker);
            k.Cyl(V(0, .39f, 0), V(0, .41f, 0), r, r, 10);
            return k.ToObject("Stump");
        }

        // ------------------------------------------------------------------ animals

        /// <summary>parts: head, left leg, right leg.</summary>
        public static (GameObject, Transform, Transform, Transform) Hen(Color c, float s, bool comb)
        {
            string key = "Hen" + ColorUtility.ToHtmlStringRGB(c);
            var body = Mats.Flat(key, c, .05f, 0, 0);
            var dark = Mats.Flat(key + "D", c * .7f, .05f, 0, 0);
            var k = new MeshKit();
            k.Use(body);
            k.Sphere(V(0, .30f, 0), V(.15f, .16f, .21f), 8, 12);
            k.Sphere(V(0, .38f, .13f), V(.09f, .13f, .09f), 6, 10);
            k.Use(dark);
            for (int i = 0; i < 2; i++) k.Sphere(V(i == 0 ? -.14f : .14f, .31f, -.02f), V(.04f, .10f, .16f), 6, 8);
            if (comb) for (int i = -2; i <= 2; i++) { k.Push(V(i * .025f, .40f, -.16f), Quaternion.Euler(-38, i * 12, 0), Vector3.one); k.Sphere(V(0, .06f, -.04f), V(.03f, .14f, .07f), 5, 7); k.Pop(); }
            var go = k.ToObject("Hen");
            k = new MeshKit();
            k.Use(body);
            k.Sphere(V(0, .08f, .02f), V(.065f, .075f, .07f), 6, 9);
            k.Use(Mats.Yellow);
            k.Cyl(V(0, .07f, .08f), V(0, .055f, .14f), .022f, .002f, 6);
            k.Use(Mats.Black);
            for (int i = -1; i <= 1; i += 2) k.Sphere(V(i * .055f, .09f, .05f), Vector3.one * .012f, 4, 6);
            if (comb)
            {
                k.Use(Mats.Red);
                for (int i = 0; i < 3; i++) k.Sphere(V(0, .155f - i * .008f, .05f - i * .035f), V(.012f, .035f, .025f), 4, 6);
                k.Sphere(V(0, .02f, .09f), V(.018f, .03f, .015f), 4, 6);
            }
            var head = Part(go.transform, k, "Head", V(0, .44f, .15f));
            var legs = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                k = new MeshKit();
                k.Use(Mats.Yellow);
                k.Cyl(Vector3.zero, V(0, -.18f, 0), .014f, .012f, 5);
                k.Box(V(0, -.18f, .03f), V(.06f, .012f, .09f));
                legs[i] = Part(go.transform, k, "Leg", V(i == 0 ? -.06f : .06f, .19f, 0));
            }
            go.transform.localScale = Vector3.one * s;
            return (go, head, legs[0], legs[1]);
        }

        public static GameObject Egg()
        {
            var k = new MeshKit();
            k.Use(Hay);
            k.Lathe(Vector3.zero, new Vector2[] { new(.12f, 0), new(.22f, .06f), new(.18f, .09f), new(.08f, .03f) }, 10, true);
            k.Use(Mats.Flat("EggShell", Mats.Rgb(240, 222, 196), .3f, 0, 0));
            k.Sphere(V(0, .1f, 0), V(.06f, .08f, .06f), 6, 9);
            return k.ToObject("Egg");
        }

        public static GameObject Droppings(Color c, float s)
        {
            var k = new MeshKit();
            k.Use(Mats.Flat("Dung" + ColorUtility.ToHtmlStringRGB(c), c, .1f));
            k.Sphere(Vector3.zero, V(.3f, .1f, .28f) * s, 5, 10, .5f, 1);
            k.Sphere(V(.05f, .07f, 0) * s, V(.19f, .09f, .18f) * s, 5, 9, .4f, 1);
            k.Sphere(V(.02f, .14f, .02f) * s, V(.09f, .06f, .09f) * s, 4, 7);
            return k.ToObject("Droppings");
        }

        /// <summary>The returned part is the body that hops.</summary>
        public static (GameObject, Transform) Hare()
        {
            var fur = Mats.Flat("HareFur", Mats.Rgb(150, 118, 84), .05f, 0, 0);
            var root = new GameObject("Hare");
            var k = new MeshKit();
            k.Use(fur);
            k.Sphere(V(0, .22f, -.05f), V(.13f, .15f, .22f), 8, 12);
            k.Sphere(V(0, .24f, -.16f), V(.14f, .16f, .14f), 7, 10);
            k.Sphere(V(0, .36f, .17f), V(.085f, .085f, .11f), 7, 10);
            for (int s = -1; s <= 1; s += 2)
            {
                k.Push(V(s * .04f, .42f, .12f), Quaternion.Euler(-18, 0, -s * 10), Vector3.one);
                k.Use(fur); k.Sphere(V(0, .12f, 0), V(.028f, .14f, .018f), 6, 8);
                k.Pop();
                k.Use(fur);
                k.Sphere(V(s * .1f, .07f, -.14f), V(.05f, .06f, .14f), 5, 8);
                k.Cyl(V(s * .06f, .18f, .12f), V(s * .06f, 0, .15f), .03f, .025f, 6);
                k.Use(Mats.Black);
                k.Sphere(V(s * .07f, .38f, .2f), Vector3.one * .017f, 4, 6);
            }
            k.Use(Linen);
            k.Sphere(V(0, .26f, -.3f), Vector3.one * .06f, 5, 7);
            var b = k.ToObject("Body", root.transform);
            return (root, b.transform);
        }

        /// <summary>wings: left, right.</summary>
        public static (GameObject, Transform, Transform) SkyBird(Color c)
        {
            var m = Mats.Flat("Bird" + ColorUtility.ToHtmlStringRGB(c), c, .05f, 0, 0);
            var k = new MeshKit();
            k.Use(m);
            k.Sphere(Vector3.zero, V(.12f, .1f, .35f), 6, 8);
            k.Quad(V(-.06f, 0, -.3f), V(.06f, 0, -.3f), V(.16f, 0, -.6f), V(-.16f, 0, -.6f), Vector3.up, true);
            var go = k.ToObject("SkyBird");
            var w = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                float s = i == 0 ? -1 : 1;
                k = new MeshKit();
                k.Use(m);
                k.Quad(V(0, 0, .15f), V(s * .5f, .03f, .2f), V(s * .55f, .02f, -.1f), V(0, 0, -.15f), Vector3.up, true);
                k.Tri(V(s * .5f, .03f, .2f), V(s * 1.0f, 0, -.1f), V(s * .55f, .02f, -.1f), Vector3.up, true);
                w[i] = Part(go.transform, k, "Wing", V(s * .08f, .03f, 0));
            }
            return (go, w[0], w[1]);
        }
    }
}
