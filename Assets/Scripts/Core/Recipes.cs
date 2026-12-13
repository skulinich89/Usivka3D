using System.Linq;

namespace Sloboda.Core
{
    public sealed class Recipe
    {
        public string Result;
        public int Qty = 1, BuildLevel;
        public bool Cooked, IsNew;
        public (string id, int qty)[] Cost;
        public string Label => string.Join(" + ", Cost.Select(c => $"{c.qty} {Items.Name(c.id)}")) + $" → {Items.Name(Result)}" + (Qty > 1 ? $" ×{Qty}" : "");
    }

    public static class Recipes
    {
        static Recipe Craft(string result, int qty, params (string, int)[] cost) => new() { Result = result, Qty = qty, Cost = cost };
        static Recipe Cook(string result, params (string, int)[] cost) => new() { Result = result, Cooked = true, Cost = cost };
        static Recipe New(Recipe r) { r.IsNew = true; return r; }

        public static readonly Recipe[] Crafting =
        {
            Craft("hay", 2, ("grass", 3)),
            Craft("scythe", 1, ("wood", 2), ("iron_scrap", 1)),
            Craft("sickle", 1, ("wood", 1), ("iron_scrap", 1)),
            Craft("shovel", 1, ("wood", 2)),
            Craft("axe", 1, ("wood", 3)),
            Craft("bucket", 1, ("wood", 2)),
            Craft("fishing_rod", 1, ("wood", 2), ("hay", 1)),
            Craft("knife", 1, ("wood", 1), ("iron_scrap", 1)),
            New(Craft("wax_candle", 2, ("wax", 1))),
            New(Craft("fur_hat", 1, ("hare_pelt", 2), ("fox_pelt", 1))),
            New(Craft("fur_coat", 1, ("wolf_pelt", 3), ("linen", 2))),
        };

        public static readonly Recipe[] Cooking =
        {
            Cook("fried_egg", ("wood", 1), ("egg", 1)),
            Cook("baked_fish", ("wood", 1), ("fish", 1)),
            Cook("poppy_bun", ("wood", 1), ("wheat", 1), ("poppy", 1)),
            Cook("kulesh", ("wood", 2), ("millet", 2), ("beef", 1)),
            Cook("borscht", ("wood", 2), ("apple", 2), ("beef", 1)),
            New(Cook("bread", ("wood", 1), ("flour", 2))),
        };
    }
}
