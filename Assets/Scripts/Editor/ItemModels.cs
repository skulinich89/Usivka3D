using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sloboda.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Sloboda.EditorTools
{
    /// <summary>A small model for every item, used in the hand, on stalls and for inventory icons. Roughly life-size, standing on y = 0.</summary>
    public static class ItemModels
    {
        static Vector3 V(float x, float y, float z) => new(x, y, z);
        static Material M(string n, int r, int g, int b, float smooth = .15f, float metal = 0) => Mats.Flat("I_" + n, Mats.Rgb(r, g, b), smooth, metal, 0);
        static Material Linen => Mats.Flat("Linen", Mats.Rgb(240, 234, 220), .05f, 0, 0);
        static Material Leaf => M("Leaf", 70, 130, 46);

        public static void Build(MeshKit k, string id)
        {
            switch (id)
            {
                case "wood":
                    for (int i = 0; i < 3; i++)
                    {
                        var p = V(i == 2 ? 0 : (i - .5f) * .17f, i == 2 ? .22f : .08f, 0);
                        k.Use(Mats.WoodDark); k.Cyl(p + V(0, 0, -.25f), p + V(0, 0, .25f), .085f, .085f, 10, false);
                        k.Use(M("CutWood", 214, 168, 112)); k.Cyl(p + V(0, 0, -.25f), p + V(0, 0, .25f), .083f, .083f, 10);
                    }
                    break;
                case "grass": Sheaf(k, M("Grass", 84, 150, 48), .03f, null); break;
                case "alfalfa": Sheaf(k, M("Alfalfa", 74, 132, 54), .03f, M("AlfalfaF", 128, 78, 180)); break;
                case "hemp": Sheaf(k, M("Hemp", 70, 112, 48), .03f, null, 1.2f); break;
                case "straw": Sheaf(k, M("Straw", 222, 188, 96), .03f, null); break;
                case "hay": Sheaf(k, M("Hay", 190, 158, 70), .05f, null); break;
                case "flax": Sheaf(k, M("Flax", 120, 150, 80), .02f, M("FlaxF", 84, 120, 210)); break;
                case "wheat": Sheaf(k, M("Wheat", 220, 172, 74), .02f, M("WheatH", 238, 186, 70)); break;
                case "barley": Sheaf(k, M("Barley", 206, 184, 106), .02f, M("BarleyH", 226, 206, 128)); break;
                case "oats": Sheaf(k, M("Oats", 190, 186, 112), .02f, M("OatsH", 214, 208, 148)); break;
                case "st_johns_wort": Sheaf(k, M("Wort", 84, 134, 54), .02f, M("WortF", 246, 206, 40)); break;
                case "grain": SackOf(k, M("GrainTop", 226, 182, 84)); break;
                case "millet": SackOf(k, M("MilletTop", 236, 196, 60)); break;
                case "flour": SackOf(k, M("FlourTop", 246, 242, 232)); break;
                case "poppy": Flower(k, M("Poppy", 206, 34, 28), Mats.Black, 6, .09f); break;
                case "sunflower": Flower(k, M("SunP", 250, 188, 28), M("SunH", 74, 46, 24), 16, .06f); break;
                case "blackberry": Berries(k, 48, 26, 66); break;
                case "raspberry": Berries(k, 206, 44, 72); break;
                case "currant": Berries(k, 30, 24, 44); break;
                case "redcurrant": Berries(k, 208, 30, 30); break;
                case "cherry": Berries(k, 150, 18, 34); break;
                case "apple": Fruit(k, M("Apple", 200, 48, 36, .4f), .1f, 1); break;
                case "pear": Fruit(k, M("Pear", 196, 190, 70, .3f), .095f, 1.45f); break;
                case "plum": Fruit(k, M("Plum", 88, 46, 110, .3f), .085f, 1.15f); break;
                case "mushrooms":
                    for (int i = 0; i < 3; i++)
                    {
                        var p = V(Mathf.Cos(i * 2.1f) * .09f, 0, Mathf.Sin(i * 2.1f) * .09f);
                        float s = 1 - i * .2f;
                        k.Use(M("Stem", 236, 226, 204)); k.Cyl(p, p + V(0, .16f * s, 0), .045f * s, .035f * s, 9);
                        k.Use(M("Cap", 136, 82, 46, .3f)); k.Sphere(p + V(0, .15f * s, 0), V(.11f, .08f, .11f) * s, 7, 12, .45f, 1);
                    }
                    break;
                case "hare_pelt": Pelt(k, M("HareP", 156, 124, 90)); break;
                case "fox_pelt": Pelt(k, M("FoxP", 206, 100, 36)); break;
                case "wolf_pelt": Pelt(k, M("WolfP", 108, 106, 108)); break;
                case "iron_scrap":
                    k.Use(M("Iron", 110, 104, 100, .4f, .7f));
                    k.Box(V(0, .05f, 0), V(.26f, .06f, .14f), Quaternion.Euler(8, 20, 4));
                    k.Box(V(.05f, .11f, .02f), V(.2f, .05f, .08f), Quaternion.Euler(-12, 80, 16));
                    k.Use(M("Rust", 140, 74, 40)); k.Cyl(V(-.1f, .14f, .05f), V(.12f, .18f, -.06f), .03f, .02f, 7);
                    break;
                case "manure": Heap(k, M("Manure", 82, 60, 36)); break;
                case "chicken_droppings": Heap(k, M("ChDrop", 190, 180, 150)); break;
                case "humus": Heap(k, M("Humus", 50, 36, 26)); break;
                case "spoiled_food": Heap(k, M("Spoiled", 112, 122, 60)); break;
                case "water_bucket":
                    Props.Bucket(k, Vector3.zero, .8f);
                    k.Use(M("Water", 70, 140, 180, .9f)); k.Cyl(V(0, .25f, 0), V(0, .262f, 0), .16f, .16f, 12);
                    break;
                case "bucket": Props.Bucket(k, Vector3.zero, .8f); break;
                case "feathers":
                    for (int i = 0; i < 4; i++)
                    {
                        k.Push(V(0, .02f, 0), Quaternion.Euler(0, 0, -36 + i * 24), Vector3.one);
                        k.Use(i % 2 == 0 ? Linen : M("Feather", 206, 150, 90)); k.Sphere(V(0, .2f, i * .01f), V(.04f, .16f, .008f), 6, 8);
                        k.Use(Mats.Wicker); k.Cyl(Vector3.zero, V(0, .36f, 0), .006f, .004f, 4);
                        k.Pop();
                    }
                    break;
                case "wax": k.Use(M("Wax", 232, 188, 78, .4f)); k.Box(V(0, .06f, 0), V(.28f, .12f, .18f)); k.Box(V(.04f, .16f, 0), V(.18f, .08f, .14f), Quaternion.Euler(0, 25, 0)); break;
                case "wax_candle":
                    for (int i = -1; i <= 1; i++)
                    {
                        float h = .26f - Mathf.Abs(i) * .05f;
                        k.Use(M("Candle", 240, 220, 160, .3f)); k.Cyl(V(i * .08f, 0, 0), V(i * .08f, h, 0), .028f, .026f, 9);
                        k.Use(M("Wick", 40, 34, 30)); k.Cyl(V(i * .08f, h, 0), V(i * .08f, h + .025f, 0), .004f, .004f, 4);
                        k.Use(M("Flame", 255, 170, 40)); k.Sphere(V(i * .08f, h + .05f, 0), V(.014f, .032f, .014f), 5, 7);
                    }
                    break;
                case "linen":
                    k.Use(Linen); k.Push(V(0, .1f, 0), Quaternion.Euler(0, 0, 90), Vector3.one); k.Cyl(V(0, -.2f, 0), V(0, .2f, 0), .1f, .1f, 14); k.Pop();
                    k.Box(V(0, .02f, .12f), V(.4f, .02f, .2f));
                    k.Use(Mats.Red); foreach (float x in new[] { -.16f, .16f }) k.Box(V(x, .034f, .12f), V(.02f, .006f, .2f));
                    break;
                case "fish": case "baked_fish": FishModel(k, id == "fish" ? M("Fish", 128, 150, 160, .5f, .2f) : M("FishB", 170, 106, 50, .3f), id == "fish"); break;
                case "milk": Jug(k, M("MilkTop", 250, 248, 240)); break;
                case "sour_milk": Jug(k, M("SourTop", 240, 236, 210)); break;
                case "sour_cream": Bowl(k, M("SCream", 252, 246, 226), 0); break;
                case "honey": Jug(k, M("HoneyTop", 226, 150, 30, .6f)); break;
                case "kulesh": Bowl(k, M("Kulesh", 222, 186, 92), 1); break;
                case "borscht": Bowl(k, M("Borscht", 164, 26, 34, .5f), 2); break;
                case "omelet": case "fried_egg": Bowl(k, M("Omelet", 250, 220, 110), id == "omelet" ? 0 : 3); break;
                case "cow_cheese": case "cheese":
                    k.Use(M("Cheese", 240, 198, 84, .3f));
                    k.Cyl(V(0, 0, 0), V(0, id == "cheese" ? .1f : .13f, 0), .16f, .155f, 18);
                    k.Use(M("CheeseHole", 206, 160, 60)); for (int i = 0; i < 4; i++) k.Sphere(V(Mathf.Cos(i * 1.9f) * .09f, id == "cheese" ? .1f : .13f, Mathf.Sin(i * 1.9f) * .09f), V(.022f, .006f, .022f), 4, 7);
                    break;
                case "beef": case "chicken_meat":
                    k.Use(M("Roast" + id, id == "beef" ? 126 : 190, id == "beef" ? 62 : 118, 40, .4f));
                    k.Sphere(V(0, .1f, 0), V(.15f, .1f, .11f), 8, 12);
                    k.Use(M("Bone", 238, 230, 210)); k.Cyl(V(.12f, .11f, 0), V(.27f, .15f, 0), .022f, .018f, 7);
                    foreach (float z in new[] { -.02f, .02f }) k.Sphere(V(.28f, .155f, z), Vector3.one * .027f, 5, 7);
                    break;
                case "egg": for (int i = 0; i < 3; i++) { k.Use(M("Egg", 240, 218, 188, .3f)); k.Sphere(V((i - 1) * .1f, .07f, i == 1 ? .06f : 0), V(.05f, .068f, .05f), 8, 12); } break;
                case "bread":
                    k.Use(M("Bread", 164, 98, 44)); k.Sphere(Vector3.zero, V(.18f, .14f, .16f), 8, 16, .5f, 1);
                    k.Use(M("BreadC", 222, 174, 110)); for (int i = -1; i <= 1; i++) k.Box(V(i * .07f, .125f - Mathf.Abs(i) * .018f, 0), V(.02f, .015f, .14f), Quaternion.Euler(0, 25, 0));
                    break;
                case "poppy_bun":
                    k.Use(M("Bun", 206, 146, 70, .3f)); k.Lathe(V(0, .05f, 0), new Vector2[] { new(.05f, 0), new(.1f, -.05f), new(.16f, 0), new(.1f, .06f), new(.05f, 0) }, 16);
                    k.Use(Mats.Black); for (int i = 0; i < 24; i++) k.Sphere(V(Mathf.Cos(i * 2.4f) * (.08f + i % 3 * .025f), .105f - i % 3 * .012f, Mathf.Sin(i * 2.4f) * (.08f + i % 3 * .025f)), Vector3.one * .008f, 3, 4);
                    break;
                case "scythe":
                    Handle(k, -.75f, .75f);
                    k.Cyl(V(0, .05f, 0), V(.16f, .08f, 0), .016f, .016f, 6);
                    Curve(k, V(0, .74f, 0), V(.2f, .82f, .02f), V(.62f, .66f, .05f), .05f);
                    break;
                case "sickle":
                    Handle(k, -.02f, .16f);
                    k.Use(Mats.Steel);
                    var pts = new List<Vector3>();
                    for (int i = 0; i <= 12; i++) { float a = Mathf.Lerp(200, -40, i / 12f) * Mathf.Deg2Rad; pts.Add(V(.16f + Mathf.Cos(a) * .16f, .33f + Mathf.Sin(a) * .17f, 0)); }
                    Blade(k, pts, .035f);
                    break;
                case "fishing_rod":
                    k.Use(Mats.Wood); k.Cyl(V(0, -.2f, 0), V(0, 1.6f, .05f), .016f, .005f, 6);
                    k.Use(Mats.Wicker); k.Cyl(V(0, -.2f, 0), V(0, .15f, 0), .022f, .02f, 8);
                    k.Use(Linen); k.Cyl(V(0, 1.6f, .05f), V(0, .9f, .12f), .002f, .002f, 3);
                    k.Use(Mats.Red); k.Sphere(V(0, .88f, .12f), Vector3.one * .022f, 6, 8);
                    break;
                case "shovel":
                    Handle(k, -.6f, .5f);
                    k.Use(Mats.Steel); k.Push(V(0, .64f, 0), Quaternion.Euler(8, 0, 0), Vector3.one); k.Sphere(Vector3.zero, V(.11f, .18f, .014f), 8, 14); k.Pop();
                    break;
                case "axe":
                    Handle(k, -.18f, .46f);
                    k.Use(Mats.Steel);
                    k.Box(V(0, .42f, 0), V(.05f, .09f, .09f));
                    k.Quad(V(.012f, .38f, .04f), V(.012f, .46f, .04f), V(0, .5f, .2f), V(0, .33f, .2f), Vector3.right, true);
                    k.Quad(V(-.012f, .38f, .04f), V(-.012f, .46f, .04f), V(0, .5f, .2f), V(0, .33f, .2f), Vector3.left, true);
                    break;
                case "knife":
                    Handle(k, -.06f, .08f, .018f);
                    k.Use(Mats.Steel); Blade(k, new List<Vector3> { V(0, .08f, 0), V(0, .18f, 0), V(0, .26f, 0), V(0, .33f, .015f) }, .035f);
                    break;
                case "sword":
                    Handle(k, -.1f, .1f, .018f);
                    k.Use(Mats.Gold); k.Box(V(0, .11f, 0), V(.22f, .03f, .035f), Quaternion.Euler(0, 90, 0)); k.Sphere(V(0, -.12f, 0), Vector3.one * .03f, 6, 8);
                    k.Use(Mats.Steel); Blade(k, new List<Vector3> { V(0, .12f, 0), V(0, .5f, 0), V(0, .8f, 0), V(0, .93f, 0) }, .05f);
                    break;
                case "cossack_saber": Saber(k, Mats.Gold, Mats.Black); break;
                case "hetman_saber": Saber(k, Mats.Gold, Mats.Red); k.Use(M("Ruby", 200, 20, 40, .8f)); k.Sphere(V(0, -.13f, .02f), Vector3.one * .024f, 6, 8); break;
                case "pistol":
                    k.Use(Mats.WoodDark); k.Cyl(V(0, -.1f, -.06f), V(0, .03f, .02f), .028f, .026f, 8); k.Cyl(V(0, .035f, .02f), V(0, .035f, .26f), .024f, .018f, 8);
                    k.Use(Mats.Steel); k.Cyl(V(0, .055f, 0), V(0, .06f, .34f), .018f, .016f, 10); k.Box(V(.022f, .05f, .04f), V(.012f, .04f, .07f)); k.Box(V(.022f, .09f, .02f), V(.01f, .06f, .015f), Quaternion.Euler(-30, 0, 0));
                    k.Use(Mats.Gold); k.Sphere(V(0, -.11f, -.07f), Vector3.one * .034f, 6, 8);
                    break;
                case "bullets": k.Use(M("Lead", 90, 92, 98, .6f, .7f)); for (int i = 0; i < 5; i++) k.Sphere(V(Mathf.Cos(i * 1.256f) * (i == 4 ? 0 : .06f), i == 4 ? .1f : .04f, Mathf.Sin(i * 1.256f) * (i == 4 ? 0 : .06f)), Vector3.one * .04f, 6, 9); break;
                case "gunpowder": Props.Sack(k, Vector3.zero, .22f, M("PowderBag", 104, 78, 52)); break;
                case "leather_vest": Vest(k, M("Leather", 134, 84, 46, .25f), Mats.WoodDark); break;
                case "chainmail": Vest(k, M("Mail", 150, 154, 162, .5f, .8f), Mats.Steel); break;
                case "fur_coat": Vest(k, M("CoatF", 112, 70, 40), M("FurTrim", 226, 210, 184)); break;
                case "cossack_boots":
                    for (int s = -1; s <= 1; s += 2)
                    {
                        k.Use(M("Boot", 168, 36, 30, .3f)); k.Cyl(V(s * .09f, .06f, -.03f), V(s * .09f, .34f, -.03f), .055f, .07f, 10); k.Sphere(V(s * .09f, .055f, .05f), V(.055f, .055f, .12f), 6, 10);
                        k.Use(Mats.Black); k.Box(V(s * .09f, .01f, .03f), V(.1f, .025f, .2f));
                    }
                    break;
                case "fur_hat":
                    k.Use(M("FurHat", 62, 46, 38)); k.Lathe(Vector3.zero, new Vector2[] { new(.15f, 0), new(.18f, .04f), new(.17f, .14f), new(.1f, .17f) }, 18);
                    for (int i = 0; i < 60; i++) k.Sphere(V(Mathf.Cos(i * 2.4f) * .172f, .02f + i % 10 * .013f, Mathf.Sin(i * 2.4f) * .172f), Vector3.one * .022f, 4, 5);
                    k.Use(Mats.Red); k.Sphere(V(0, .15f, 0), V(.13f, .08f, .13f), 7, 14, .5f, 1);
                    break;
                case "hunter_quiver":
                    k.Use(M("Quiver", 110, 66, 36)); k.Cyl(V(0, 0, 0), V(.06f, .4f, 0), .06f, .075f, 12);
                    for (int i = 0; i < 4; i++) { k.Use(Mats.Wicker); var p = V(.06f + Mathf.Cos(i * 1.6f) * .04f, .4f, Mathf.Sin(i * 1.6f) * .04f); k.Cyl(p, p + V(.03f, .16f, 0), .006f, .006f, 4); k.Use(i % 2 == 0 ? Mats.Red : Linen); k.Sphere(p + V(.025f, .14f, 0), V(.016f, .05f, .016f), 5, 6); }
                    break;
                default: Debug.LogWarning("SLOBODA no model for item " + id); k.Use(Mats.Wood); k.Box(V(0, .1f, 0), Vector3.one * .2f); break;
            }
        }

        static void Handle(MeshKit k, float y0, float y1, float r = .02f) { k.Use(Mats.Wood); k.Cyl(V(0, y0, 0), V(0, y1, 0), r, r * .9f, 8); }

        /// <summary>A flat blade along a path, edge towards +Z.</summary>
        static void Blade(MeshKit k, IList<Vector3> p, float w)
        {
            for (int i = 0; i + 1 < p.Count; i++)
            {
                float a = w * (1 - .55f * i / (p.Count - 1)), b = i + 2 == p.Count ? w * .08f : w * (1 - .55f * (i + 1) / (p.Count - 1));
                Vector3 n = Mathf.Abs(p[i].x - p[^1].x) > .1f ? Vector3.Cross(p[i + 1] - p[i], Vector3.forward).normalized : Vector3.right;
                if (n == Vector3.right) // straight blade: spine and edge in the YZ plane
                {
                    k.Quad(p[i] + V(.005f, 0, -a / 2), p[i + 1] + V(.005f, 0, -b / 2), p[i + 1] + V(0, 0, b / 2), p[i] + V(0, 0, a / 2), Vector3.right, true);
                    k.Quad(p[i] + V(-.005f, 0, -a / 2), p[i + 1] + V(-.005f, 0, -b / 2), p[i + 1] + V(0, 0, b / 2), p[i] + V(0, 0, a / 2), Vector3.left, true);
                }
                else
                {
                    k.Quad(p[i] + V(0, 0, .005f), p[i + 1] + V(0, 0, .005f), p[i + 1] + n * b, p[i] + n * a, Vector3.forward, true);
                    k.Quad(p[i] - V(0, 0, .005f), p[i + 1] - V(0, 0, .005f), p[i + 1] + n * b, p[i] + n * a, Vector3.back, true);
                }
            }
        }

        static void Curve(MeshKit k, Vector3 a, Vector3 b, Vector3 c, float w)
        {
            k.Use(Mats.Steel);
            var l = new List<Vector3>();
            for (int i = 0; i <= 8; i++) { float t = i / 8f; l.Add(Vector3.Lerp(Vector3.Lerp(a, b, t), Vector3.Lerp(b, c, t), t)); }
            Blade(k, l, w);
        }

        static void Saber(MeshKit k, Material guard, Material grip)
        {
            k.Use(grip); k.Cyl(V(0, -.1f, 0), V(0, .09f, 0), .02f, .018f, 8);
            k.Use(guard); k.Box(V(0, .1f, 0), V(.04f, .025f, .2f)); k.Sphere(V(0, -.11f, 0), V(.026f, .026f, .04f), 6, 8);
            k.Use(Mats.Steel);
            var l = new List<Vector3>();
            for (int i = 0; i <= 8; i++) { float t = i / 8f; l.Add(V(0, .11f + t * .8f, -Mathf.Sin(t * 1.9f) * .05f - t * t * .10f)); }
            Blade(k, l, .05f);
        }

        static void Sheaf(MeshKit k, Material stalk, float w, Material head, float tall = 1)
        {
            for (int i = 0; i < 26; i++)
            {
                float a = i * 2.4f, r = .015f + .055f * Mathf.Sqrt(i / 26f);
                Vector3 b = V(Mathf.Cos(a) * r * 1.3f, 0, Mathf.Sin(a) * r * 1.3f), m = V(Mathf.Cos(a) * r * .7f, .2f * tall, Mathf.Sin(a) * r * .7f), t = V(Mathf.Cos(a) * r * 2.4f, (.44f + i % 5 * .02f) * tall, Mathf.Sin(a) * r * 2.4f);
                k.Use(stalk); k.Cyl(b, m, w * .35f, w * .35f, 4); k.Cyl(m, t, w * .35f, w * .12f, 4);
                if (head) { k.Use(head); k.Sphere(t, V(.018f, .045f, .018f), 4, 5); }
            }
            k.Use(Mats.Wicker); k.Lathe(V(0, .2f * tall, 0), new Vector2[] { new(.045f, -.02f), new(.06f, 0), new(.045f, .02f) }, 10);
        }

        static void SackOf(MeshKit k, Material top)
        {
            k.Use(Mats.Flat("Burlap", Mats.Rgb(176, 142, 94), .03f, 0, 0));
            k.Lathe(Vector3.zero, new Vector2[] { new(0, 0), new(.14f, .01f), new(.17f, .12f), new(.15f, .24f), new(.17f, .28f), new(.13f, .27f) }, 14, true);
            k.Use(top); k.Sphere(V(0, .24f, 0), V(.135f, .06f, .135f), 6, 14, .5f, 1);
        }

        static void Flower(MeshKit k, Material petal, Material heart, int n, float w)
        {
            k.Use(Leaf); k.Cyl(Vector3.zero, V(0, .34f, 0), .012f, .01f, 6); k.Sphere(V(.06f, .16f, 0), V(.07f, .012f, .03f), 5, 8);
            k.Push(V(0, .36f, 0), Quaternion.Euler(55, 0, 0), Vector3.one);
            k.Use(petal); for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2 / n; k.Push(Vector3.zero, Quaternion.Euler(0, -a * Mathf.Rad2Deg, 0), Vector3.one); k.Sphere(V(.11f, 0, 0), V(.07f, .012f, w * .5f), 5, 8); k.Pop(); }
            k.Use(heart); k.Sphere(V(0, .012f, 0), V(.07f, .025f, .07f), 6, 10);
            k.Pop();
        }

        static void Berries(MeshKit k, int r, int g, int b)
        {
            var m = M($"Berry{r}_{g}_{b}", r, g, b, .5f);
            k.Use(Leaf); for (int i = 0; i < 3; i++) { k.Push(V(0, .05f, 0), Quaternion.Euler(12, i * 120, 0), Vector3.one); k.Sphere(V(0, 0, .13f), V(.06f, .01f, .09f), 5, 8); k.Pop(); }
            k.Use(m); for (int i = 0; i < 12; i++) { float a = i * 2.4f, rr = .025f + .03f * Mathf.Sqrt(i % 8); k.Sphere(V(Mathf.Cos(a) * rr, .07f + (i > 7 ? .07f : 0), Mathf.Sin(a) * rr), Vector3.one * .04f, 6, 8); }
        }

        static void Fruit(MeshKit k, Material m, float r, float tall)
        {
            k.Use(m); k.Lathe(V(0, r, 0), new Vector2[] { new(0, -r * .85f), new(r * .7f, -r * .75f), new(r, -r * .1f), new(r * .85f / tall, r * .5f * tall), new(r * .4f, r * .85f * tall), new(0, r * .8f * tall) }, 16);
            k.Use(Mats.WoodDark); k.Cyl(V(0, r + r * .75f * tall, 0), V(.02f, r + r * 1.15f * tall, 0), .008f, .006f, 5);
            k.Use(Leaf); k.Sphere(V(.055f, r + r * 1.0f * tall, 0), V(.05f, .008f, .025f), 5, 8);
        }

        static void Pelt(MeshKit k, Material m)
        {
            // half the outline of a stretched hide, nose to tail
            var o = new[] { V(0, 0, .34f), V(.05f, 0, .30f), V(.06f, 0, .22f), V(.20f, 0, .24f), V(.25f, 0, .17f), V(.14f, 0, .10f), V(.15f, 0, -.10f), V(.26f, 0, -.22f), V(.20f, 0, -.28f), V(.08f, 0, -.20f), V(.035f, 0, -.26f), V(.045f, 0, -.42f), V(0, 0, -.5f) };
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i + 1 < o.Length; i++)
                {
                    Vector3 a = V(o[i].x * s, .02f, o[i].z), b = V(o[i + 1].x * s, .02f, o[i + 1].z);
                    k.Use(m);
                    k.Tri(V(0, .05f, o[i].z), a, b, Vector3.up); k.Tri(V(0, .05f, o[i].z), b, V(0, .05f, o[i + 1].z), Vector3.up);
                    k.Use(Linen);
                    k.Quad(a, b, b - V(0, .02f, 0), a - V(0, .02f, 0), V(o[i].x * s, 0, o[i].z), true);
                }
            k.Use(m); k.Sphere(V(0, .05f, .26f), V(.05f, .04f, .07f), 6, 9);
            k.Use(Mats.Black); for (int s = -1; s <= 1; s += 2) k.Sphere(V(s * .025f, .085f, .28f), Vector3.one * .01f, 4, 5);
        }

        static void Heap(MeshKit k, Material m)
        {
            k.Use(m);
            k.Sphere(Vector3.zero, V(.19f, .12f, .18f), 6, 12, .5f, 1);
            for (int i = 0; i < 9; i++) k.Sphere(V(Mathf.Cos(i * 2.4f) * .12f, .05f + i % 3 * .03f, Mathf.Sin(i * 2.4f) * .12f), Vector3.one * .05f, 5, 7);
        }

        static void FishModel(MeshKit k, Material m, bool fresh)
        {
            k.Push(V(0, .08f, 0), Quaternion.identity, Vector3.one);
            k.Use(m); k.Sphere(Vector3.zero, V(.22f, .085f, .05f), 8, 16);
            k.Tri(V(-.18f, 0, 0), V(-.32f, .1f, 0), V(-.28f, 0, 0), Vector3.forward, true); k.Tri(V(-.18f, 0, 0), V(-.32f, -.1f, 0), V(-.28f, 0, 0), Vector3.forward, true);
            k.Tri(V(-.08f, .07f, 0), V(.06f, .08f, 0), V(-.06f, .15f, 0), Vector3.forward, true);
            k.Use(fresh ? Mats.Black : Linen); for (int s = -1; s <= 1; s += 2) k.Sphere(V(.15f, .02f, s * .033f), Vector3.one * .012f, 4, 6);
            k.Pop();
        }

        static void Jug(MeshKit k, Material top)
        {
            k.Use(Mats.Clay); k.Lathe(Vector3.zero, new Vector2[] { new(0, 0), new(.08f, 0), new(.13f, .09f), new(.12f, .18f), new(.065f, .27f), new(.085f, .33f), new(.07f, .33f) }, 16, true);
            k.Use(Linen); k.Lathe(V(0, .14f, 0), new Vector2[] { new(.129f, -.015f), new(.133f, 0), new(.129f, .015f) }, 16);
            k.Use(top); k.Cyl(V(0, .3f, 0), V(0, .315f, 0), .07f, .07f, 12);
        }

        static void Bowl(MeshKit k, Material fill, int extra)
        {
            k.Use(Mats.Clay); k.Lathe(Vector3.zero, new Vector2[] { new(0, 0), new(.08f, 0), new(.15f, .06f), new(.18f, .12f), new(.16f, .12f) }, 18, true);
            k.Use(fill); k.Sphere(V(0, .1f, 0), V(.162f, .022f, .162f), 5, 18, .5f, 1);
            if (extra == 2) { k.Use(Linen); k.Sphere(V(.02f, .122f, 0), V(.05f, .02f, .04f), 5, 9); k.Use(Leaf); for (int i = 0; i < 5; i++) k.Box(V(Mathf.Cos(i * 1.3f) * .1f, .12f, Mathf.Sin(i * 1.3f) * .1f), V(.03f, .006f, .008f), Quaternion.Euler(0, i * 50, 0)); }
            if (extra == 1) { k.Use(M("Salo", 226, 150, 130)); for (int i = 0; i < 6; i++) k.Box(V(Mathf.Cos(i * 1.1f) * .09f, .125f, Mathf.Sin(i * 1.1f) * .09f), Vector3.one * .026f, Quaternion.Euler(0, i * 40, 0)); }
            if (extra == 3) { k.Use(Linen); k.Sphere(V(0, .115f, 0), V(.12f, .015f, .11f), 5, 12); k.Use(Mats.Yellow); for (int s = -1; s <= 1; s += 2) k.Sphere(V(s * .045f, .13f, 0), V(.035f, .022f, .035f), 5, 9); }
        }

        static void Vest(MeshKit k, Material m, Material trim)
        {
            k.Push(Vector3.zero, Quaternion.identity, V(1, 1, .6f));
            k.Use(m); k.Lathe(Vector3.zero, new Vector2[] { new(.24f, 0), new(.19f, .16f), new(.2f, .3f), new(.21f, .4f) }, 20, true);
            k.Use(trim);
            k.Lathe(V(0, .16f, 0), new Vector2[] { new(.192f, -.03f), new(.21f, 0), new(.192f, .03f) }, 20);
            k.Lathe(V(0, .02f, 0), new Vector2[] { new(.235f, -.02f), new(.255f, 0), new(.235f, .025f) }, 20);
            k.Pop();
            for (int s = -1; s <= 1; s += 2)
            {
                k.Use(m);
                k.Box(V(s * .13f, .43f, 0), V(.13f, .14f, .2f), Quaternion.Euler(0, 0, -s * 22)); // shoulders
                k.Cyl(V(s * .2f, .42f, 0), V(s * .33f, .24f, 0), .075f, .065f, 10);
                k.Use(trim); k.Cyl(V(s * .32f, .255f, 0), V(s * .34f, .228f, 0), .07f, .07f, 10);
            }
            k.Use(trim); k.Box(V(0, .24f, .125f), V(.03f, .42f, .02f));
            for (int s = -1; s <= 1; s += 2) k.Box(V(s * .055f, .45f, .09f), V(.05f, .14f, .03f), Quaternion.Euler(20, 0, s * 25));
        }

        public static GameObject Make(string id)
        {
            var k = new MeshKit();
            Build(k, id);
            return k.ToObject(id);
        }

        // ------------------------------------------------------------------ icons

        const string IconDir = "Assets/Generated/Icons";

        /// <summary>Render a 128 px transparent icon for every item.</summary>
        public static void Icons()
        {
            Directory.CreateDirectory(IconDir);
            var camGo = new GameObject("IconCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.orthographic = true;
            cam.nearClipPlane = .01f;
            cam.farClipPlane = 20;
            cam.cullingMask = 1 << 5;
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            var lightGo = new GameObject("IconSun");
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 2;
            lightGo.transform.rotation = Quaternion.Euler(40, 200, 0);
            var fog = RenderSettings.fog;
            RenderSettings.fog = false;
            var rt = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            bool first = true;
            foreach (var id in Items.All.Keys)
            {
                var go = Make(id);
                go.layer = 5;
                bool longThing = id is "scythe" or "shovel" or "fishing_rod" or "sword" or "cossack_saber" or "hetman_saber" or "axe" or "knife" or "sickle";
                go.transform.rotation = longThing ? Quaternion.Euler(0, id is "scythe" or "sickle" or "shovel" ? 0 : -90, 0) : Quaternion.Euler(0, id == "pistol" ? -90 : 25, 0);
                // thicken long thin things so they read at icon size
                if (longThing) go.transform.localScale = id is "axe" or "knife" ? new Vector3(1.3f, 1, 1.3f) : new Vector3(2.2f, 1, 2.2f);
                if (longThing) go.transform.rotation = Quaternion.Euler(0, 0, -40) * go.transform.rotation;
                var b = go.GetComponent<Renderer>().bounds;
                var dir = longThing || id == "pistol" ? Vector3.back : id.Contains("pelt") ? new Vector3(0, -2, 1).normalized * -1 : new Vector3(0, .55f, -1).normalized;
                if (dir.z > 0) dir.z = -dir.z;
                cam.transform.position = b.center + dir * 5;
                cam.transform.LookAt(b.center);
                // smallest square that holds the model as seen from the camera
                float half = 0;
                foreach (var v in go.GetComponent<MeshFilter>().sharedMesh.vertices)
                {
                    var p = cam.transform.InverseTransformPoint(go.transform.TransformPoint(v));
                    half = Mathf.Max(half, Mathf.Abs(p.x), Mathf.Abs(p.y));
                }
                cam.orthographicSize = half * 1.08f;
                lightGo.transform.rotation = cam.transform.rotation * Quaternion.Euler(35, 25, 0);
                cam.targetTexture = rt;
                cam.Render();
                if (first) cam.Render(); // the very first render has no lighting yet
                first = false;
                RenderTexture.active = rt;
                var tex = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                tex.Apply();
                var small = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                var src = tex.GetPixels();
                var dst = new Color[128 * 128];
                for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                {
                    Color c = default;
                    float a = 0;
                    for (int q = 0; q < 4; q++) { var s = src[(y * 2 + q / 2) * 256 + x * 2 + q % 2]; c += s * s.a; a += s.a; }
                    dst[y * 128 + x] = a > 0 ? new Color(c.r / a, c.g / a, c.b / a, a / 4) : default;
                }
                small.SetPixels(dst);
                File.WriteAllBytes($"{IconDir}/{id}.png", small.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(small);
                var mesh = go.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(mesh);
            }
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(lightGo);
            RenderSettings.fog = fog;
            AssetDatabase.Refresh();
            foreach (var id in Items.All.Keys)
            {
                var ti = (TextureImporter)AssetImporter.GetAtPath($"{IconDir}/{id}.png");
                if (ti.alphaIsTransparency && !ti.mipmapEnabled) continue;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.SaveAndReimport();
            }
        }

        public static (string[], Texture2D[]) LoadIcons()
        {
            var ids = Items.All.Keys.ToArray();
            return (ids, ids.Select(i => AssetDatabase.LoadAssetAtPath<Texture2D>($"{IconDir}/{i}.png")).ToArray());
        }
    }
}
