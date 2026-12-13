using System;
using System.Collections.Generic;
using System.Linq;

namespace Sloboda.Core
{
    public sealed class FishSpecies
    {
        public string Id, Name;
        public float MinKg, MaxKg;
        public int PricePerKg, Rarity;
        public uint Body, Fin;
        public FishSpecies(string id, string name, float min, float max, int price, int rarity, uint body, uint fin)
        { Id = id; Name = name; MinKg = min; MaxKg = max; PricePerKg = price; Rarity = rarity; Body = body; Fin = fin; }
    }

    public sealed class CaughtFish { public FishSpecies Species; public float Kg; public int Price; }

    public static class Fish
    {
        public static readonly Dictionary<string, FishSpecies> All = new[]
        {
            new FishSpecies("loach", "В'юн річковий", .15f, .45f, 14, 2, 0x876C3E, 0x5F4B2A),
            new FishSpecies("pike", "Щука звичайна", 1.20f, 6.50f, 12, 4, 0x52704A, 0x915F41),
            new FishSpecies("gold_crucian", "Карась золотий", .40f, 1.80f, 18, 3, 0xDAA82A, 0xC35223),
            new FishSpecies("carp", "Короп дзеркальний", 1.50f, 8.00f, 11, 3, 0xA88448, 0x9B4E2D),
            new FishSpecies("tench", "Лин озерний", .60f, 2.90f, 15, 3, 0x445C36, 0x37482C),
            new FishSpecies("rudd", "Краснопірка", .20f, .85f, 9, 1, 0xAFB6B2, 0xCD342A),
            new FishSpecies("roach", "Плотва звичайна", .18f, .75f, 8, 1, 0xA8B0B6, 0xB95537),
            new FishSpecies("crayfish", "Рак річковий", .12f, .35f, 28, 5, 0xA53023, 0x91261C),
            new FishSpecies("crucian", "Карась сріблястий", .30f, 1.40f, 10, 1, 0xAFB2A5, 0x877D69),
        }.ToDictionary(f => f.Id);

        public static readonly Dictionary<Season, (string id, int w)[]> Weights = new()
        {
            [Season.Winter] = new[] { ("loach", 42), ("pike", 38), ("gold_crucian", 12), ("roach", 8) },
            [Season.Summer] = new[] { ("carp", 34), ("tench", 30), ("gold_crucian", 28), ("pike", 8) },
            [Season.Autumn] = new[] { ("crucian", 28), ("rudd", 28), ("roach", 32), ("crayfish", 12) },
            [Season.Spring] = new[] { ("crucian", 48), ("carp", 42), ("rudd", 10) },
        };

        public static FishSpecies Pick(Season s, Random rng)
        {
            var pool = Weights[s];
            int roll = rng.Next(pool.Sum(p => p.w));
            foreach (var (id, w) in pool) if ((roll -= w) < 0) return All[id];
            return All[pool[0].id];
        }

        public static CaughtFish Catch(FishSpecies s, Random rng)
        {
            float kg = (float)Math.Round(s.MinKg + rng.NextDouble() * (s.MaxKg - s.MinKg), 2);
            return new CaughtFish { Species = s, Kg = kg, Price = Math.Max(4, (int)Math.Round(kg * s.PricePerKg)) };
        }
    }

    /// <summary>Keep the fish inside the moving green zone until the progress bar fills.</summary>
    public sealed class FishingSession
    {
        public enum Result { Active, Caught, Escaped }

        public readonly FishSpecies Species;
        public readonly int Skill;
        public readonly float ZoneWidth;
        public float ZonePos = .5f, FishPos = .5f, Progress = .48f;
        float vel = .22f, turn = 1;
        readonly Random rng;

        public FishingSession(FishSpecies species, int skill, Random rng)
        {
            Species = species; Skill = skill; this.rng = rng;
            ZoneWidth = Math.Clamp(.46f - (species.Rarity - 1) * .045f + (skill - 1) * .045f, .22f, .62f);
        }

        public Result Update(float dt, bool pull)
        {
            ZonePos = pull ? Math.Min(1 - ZoneWidth / 2, ZonePos + dt * .85f) : Math.Max(ZoneWidth / 2, ZonePos - dt * .72f);
            if ((turn -= dt) <= 0)
            {
                turn = .7f + (float)rng.NextDouble() * .7f;
                vel = Math.Max(.12f, .18f + Species.Rarity * .09f - (Skill - 1) * .025f) * (rng.Next(2) == 0 ? -1 : 1);
            }
            FishPos += vel * dt;
            if (FishPos <= .1f) { FishPos = .1f; vel = Math.Abs(vel); }
            else if (FishPos >= .9f) { FishPos = .9f; vel = -Math.Abs(vel); }

            if (Math.Abs(FishPos - ZonePos) <= ZoneWidth / 2 + .02f) Progress += dt * (.36f + Skill * .04f);
            else Progress -= dt * Math.Max(.08f, .14f + Species.Rarity * .02f - Skill * .01f);
            return Progress >= 1 ? Result.Caught : Progress <= 0 ? Result.Escaped : Result.Active;
        }
    }
}
