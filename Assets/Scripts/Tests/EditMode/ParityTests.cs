using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Tests
{
    /// <summary>Checks the C# tables against the ones exported from the original Python game.</summary>
    public class ParityTests
    {
#pragma warning disable 0649
        [Serializable] class Data { public Item[] items; public Rec[] craft, cook; public F[] fish; public W[] weights; public Q[] quests; public S[] skills; }
        [Serializable] class Item
        {
            public string item_id, name, category, description;
            public int buy_price, sell_price, hp_restore, stamina_restore, bonus_max_hp, bonus_max_stamina, bonus_armor, bonus_fishing, bonus_hunting, bonus_archery, bonus_melee, weapon_damage;
            public bool is_ranged;
        }
        [Serializable] class Rec { public string result; public int qty, wood; public Ing[] ingredients; }
        [Serializable] class Ing { public string id; public int qty; }
        [Serializable] class F { public string id, name; public float min, max; public int price, rarity; }
        [Serializable] class W { public string season, id; public int w; }
        [Serializable] class Q { public string quest_id, title, giver, description, target_item, reward_item; public int required_count, reward_talers; }
        [Serializable] class S { public string id, name; }
#pragma warning restore 0649

        static Data Load() => JsonUtility.FromJson<Data>(File.ReadAllText("Assets/Scripts/Tests/EditMode/Fixtures/original.json"));

        [Test]
        public void ItemsMatch()
        {
            var d = Load();
            Assert.That(d.items.Length, Is.EqualTo(70));
            foreach (var e in d.items)
            {
                var i = Items.Get(e.item_id);
                Assert.That(i, Is.Not.Null, e.item_id);
                Assert.That(i.Name, Is.EqualTo(e.name));
                Assert.That(i.Description, Is.EqualTo(e.description));
                Assert.That(i.Category.ToString().ToLower(), Is.EqualTo(e.category), e.item_id);
                Assert.That(new[] { i.Buy, i.Sell, i.Hp, i.Stamina, i.MaxHp, i.MaxStamina, i.Armor, i.Fishing, i.Hunting, i.Archery, i.Melee, i.Damage },
                    Is.EqualTo(new[] { e.buy_price, e.sell_price, e.hp_restore, e.stamina_restore, e.bonus_max_hp, e.bonus_max_stamina, e.bonus_armor, e.bonus_fishing, e.bonus_hunting, e.bonus_archery, e.bonus_melee, e.weapon_damage }), e.item_id);
                Assert.That(i.Ranged, Is.EqualTo(e.is_ranged), e.item_id);
            }
        }

        static string Key(string result, int qty, System.Collections.Generic.IEnumerable<(string, int)> cost) =>
            $"{result}x{qty}:" + string.Join(",", cost.OrderBy(c => c.Item1, StringComparer.Ordinal).Select(c => c.Item1 + c.Item2));

        [Test]
        public void RecipesMatch()
        {
            var d = Load();
            string[] Py(Rec[] rs) => rs.Select(r => Key(r.result, r.qty, r.ingredients.Select(i => (i.id, i.qty)).Concat(r.wood > 0 ? new[] { ("wood", r.wood) } : new (string, int)[0]))).ToArray();
            string[] Cs(Recipe[] rs) => rs.Where(r => !r.IsNew).Select(r => Key(r.Result, r.Qty, r.Cost)).ToArray();
            Assert.That(Cs(Recipes.Crafting), Is.EqualTo(Py(d.craft)));
            Assert.That(Cs(Recipes.Cooking), Is.EqualTo(Py(d.cook)));
        }

        [Test]
        public void FishMatch()
        {
            var d = Load();
            Assert.That(Fish.All.Count, Is.EqualTo(d.fish.Length));
            foreach (var e in d.fish)
            {
                var f = Fish.All[e.id];
                Assert.That((f.Name, f.MinKg, f.MaxKg, f.PricePerKg, f.Rarity), Is.EqualTo((e.name, e.min, e.max, e.price, e.rarity)));
            }
            Assert.That(Fish.Weights.Sum(s => s.Value.Length), Is.EqualTo(d.weights.Length));
            foreach (var w in d.weights)
                Assert.That(Fish.Weights[Enum.Parse<Season>(w.season)].Single(x => x.id == w.id).w, Is.EqualTo(w.w));
        }

        [Test]
        public void QuestsMatch()
        {
            var d = Load();
            var g = new GameModel(1);
            for (int i = 0; i < 4; i++) { g.Quests.Offer(Npc.Hrytsko, g.Clock.Season); g.Clock.AdvanceSeason(); }
            Assert.That(g.Quests.All.Count(q => !q.IsNew), Is.EqualTo(d.quests.Length));
            foreach (var e in d.quests)
            {
                var q = g.Quests.All.Single(x => x.Id == e.quest_id);
                Assert.That((q.Title, q.Giver, q.Target, q.Required, q.Reward, q.RewardItem ?? ""), Is.EqualTo((e.title, e.giver, e.target_item, e.required_count, e.reward_talers, e.reward_item ?? "")));
                Assert.That(q.Description, Does.StartWith(e.description));
            }
        }

        [Test]
        public void SkillsMatch()
        {
            var d = Load();
            Assert.That(Skills.All.Select(s => s.id + s.name), Is.EqualTo(d.skills.Select(s => s.id + s.name)));
        }
    }
}
