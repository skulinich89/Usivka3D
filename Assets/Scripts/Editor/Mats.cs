using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sloboda.EditorTools
{
    /// <summary>Material library. Every material is an asset in Assets/Generated/Materials, created on first use.</summary>
    public static class Mats
    {
        public const string Dir = "Assets/Generated/Materials";
        static readonly Dictionary<string, Material> cache = new();

        public static Color Rgb(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);

        public static Material Get(string name, System.Action<Material> init)
        {
            if (cache.TryGetValue(name, out var m) && m) return m;
            Directory.CreateDirectory(Dir);
            var path = $"{Dir}/{name}.mat";
            var shader = Shader.Find("Sloboda/Lit");
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = !m;
            if (fresh) m = new Material(shader) { name = name };
            else m.shader = shader;
            m.enableInstancing = true;
            init(m);
            if (fresh) AssetDatabase.CreateAsset(m, path);
            else EditorUtility.SetDirty(m);
            return cache[name] = m;
        }

        public static Material Flat(string name, Color c, float smooth = .08f, float metal = 0, float snow = 1) => Get(name, m =>
        {
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_SnowAmt", snow);
        });

        public static Material Plant(string name, Color c, float wind = 2, bool twoSided = true) => Get(name, m =>
        {
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Wind", wind);
            m.SetFloat("_Cull", twoSided ? 0 : 2);
            m.SetFloat("_SnowAmt", .4f);
        });

        public static Material Tex(string name, string tex, Color tint, float metres, float smooth = .08f, float bump = 1) => Get(name, m =>
        {
            m.SetTexture("_BaseMap", Load(tex + "_diff", false));
            m.SetTexture("_BumpMap", Load(tex + "_nor", true));
            m.SetTextureScale("_BaseMap", Vector2.one / metres);
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_BumpScale", bump);
            m.EnableKeyword("_NORMALMAP");
            m.SetFloat("_UseNormal", 1);
        });

        public static Texture2D Load(string file, bool normal)
        {
            var p = $"Assets/Art/Textures/{file}.jpg";
            if (normal && AssetImporter.GetAtPath(p) is TextureImporter ti && ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }

        public static Material Plaster => Tex("Plaster", "white_plaster_02", new Color(1.75f, 1.72f, 1.64f), 2.2f, .05f, .5f);
        public static Material Thatch => Tex("Thatch", "thatch_roof_angled", new Color(1.75f, 1.48f, .98f), 1.8f, .03f, 1.3f);
        public static Material Wood => Tex("Wood", "weathered_brown_planks", new Color(1.5f, 1.2f, .85f), 1.2f);
        public static Material WoodDark => Tex("WoodDark", "weathered_brown_planks", Rgb(215, 165, 120), 1.2f);
        public static Material Wicker => Tex("Wicker", "weathered_brown_planks", new Color(1.9f, 1.5f, 1.05f), .5f);
        public static Material Shingle => Tex("Shingle", "weathered_brown_planks", Rgb(150, 104, 76), 1f);
        public static Material Stone => Tex("Stone", "stone_wall", Rgb(225, 220, 210), 2f);
        public static Material Ochre => Flat("Ochre", Rgb(150, 92, 58));
        public static Material Clay => Flat("Clay", Rgb(168, 88, 52), .25f);
        public static Material Blue => Flat("PaintBlue", Rgb(52, 104, 168), .2f);
        public static Material Red => Flat("PaintRed", Rgb(178, 38, 36), .15f);
        public static Material Yellow => Flat("PaintYellow", Rgb(236, 180, 40), .15f);
        public static Material Green => Flat("PaintGreen", Rgb(62, 112, 52), .1f);
        public static Material Black => Flat("Black", Rgb(34, 30, 28), .1f);
        public static Material Steel => Flat("Steel", Rgb(188, 192, 198), .5f, .2f);
        public static Material Gold => Flat("Gold", Rgb(236, 176, 52), .6f, .3f);
        public static Material Glass => Get("Glass", m =>
        {
            m.SetColor("_BaseColor", Rgb(60, 84, 104));
            m.SetFloat("_Smoothness", .85f);
            m.SetColor("_EmissionColor", new Color(2.6f, 1.5f, .55f));
            m.SetFloat("_NightGlow", 1);
        });
        public static Material GrassBlade => Get("GrassBlade", m =>
        {
            m.SetFloat("_Wind", 4f);
            m.SetFloat("_UpNormal", 1);
            m.SetFloat("_Cull", 0);
            m.SetFloat("_SeasonAmt", .35f);
        });
    }
}
