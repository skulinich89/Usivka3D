using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sloboda.Core;

namespace Sloboda.Tests
{
    public class RuleTests
    {
        GameModel g;
        Player p;
        List<string> said;

        [SetUp]
        public void Setup()
        {
            g = new GameModel(7);
            p = g.Player;
            said = new List<string>();
            g.Events.Notify += said.Add;
        }

        void Wait(float s) { for (; s > 0; s -= .5f) g.Tick(.5f); }
        Quest Take(string giver, string id)
        {
            for (int i = 0; i < 10 && g.Quests.Offer(giver, g.Clock.Season).quest.Id != id; i++) g.Quests.Offer(giver, g.Clock.Season, 1);
            var q = g.Quests.Accept(giver, g.Clock.Season);
            Assert.That(q.Id, Is.EqualTo(id));
            return q;
        }

        // ---- clock ----
        [Test]
        public void StartsSummerMorning()
        {
            Assert.That(g.Clock.Season, Is.EqualTo(Season.Summer));
            Assert.That(g.Clock.Hour, Is.EqualTo(8.4f).Within(.01f));
            Assert.That(g.Clock.IsFairOpen);
        }

        [Test]
        public void SeasonLastsSevenHours()
        {
            g.Clock.Update(GameClock.SeasonSeconds - 1);
            Assert.That(g.Clock.Season, Is.EqualTo(Season.Summer));
            g.Clock.Update(1);
            Assert.That(g.Clock.Season, Is.EqualTo(Season.Autumn));
        }

        [Test]
        public void SleepPassesNightAndTimers()
        {
            var barrel = new MilkBarrel(g);
            p.Add("milk");
            barrel.Interact();
            g.Clock.AdvanceHours(13);
            p.Hp = 10;
            new Bed(g).Interact();
            Assert.That(g.Clock.Hour, Is.EqualTo(6.5f).Within(.05f));
            Assert.That(p.Hp, Is.EqualTo(p.MaxHp));
            Assert.That(barrel.State, Is.EqualTo(Workstation.Phase.Ready));
        }

        // ---- player ----
        [Test]
        public void DamageFormulas()
        {
            Assert.That(p.AttackDamage, Is.EqualTo(16 + 1 * 3));
            Assert.That(p.TakeDamage(12), Is.EqualTo(11));
            p.Add("chainmail");
            Assert.That(p.Armor, Is.EqualTo(17));
            Assert.That(p.TakeDamage(12), Is.EqualTo(4));
            Assert.That(p.TakeDamage(3), Is.EqualTo(2), "never below 2");
            p.Add("pistol");
            Assert.That(p.Weapon, Is.EqualTo("pistol"), "stronger weapon is equipped");
            Assert.That(p.AttackDamage, Is.EqualTo(52 + (1 + 3) * 4));
        }

        [Test]
        public void SkillLevelsEvery25Xp()
        {
            p.GainXp(Skills.Farming, 24);
            Assert.That(p.Level(Skills.Farming), Is.EqualTo(1));
            p.GainXp(Skills.Farming, 1);
            Assert.That(p.Level(Skills.Farming), Is.EqualTo(2));
            Assert.That(said.Single(), Does.Contain("Фермерство"));
        }

        [Test]
        public void EatingHealsAndCaps()
        {
            p.Hp = 95;
            p.UseOrEquip("apple");
            Assert.That(p.Hp, Is.EqualTo(100));
            Assert.That(p.Inventory["apple"], Is.EqualTo(2));
            Assert.That(p.UseOrEquip("wood"), Does.Contain("ресурс"));
            Assert.That(p.Inventory["wood"], Is.EqualTo(5));
        }

        [Test]
        public void ScrollWrapsAndEquipsWeapons()
        {
            p.Add("sword");
            p.Scroll(-1);
            Assert.That(p.Selected, Is.EqualTo("sword"));
            p.Scroll(1);
            Assert.That(p.Selected, Is.EqualTo("knife"));
            Assert.That(p.Weapon, Is.EqualTo("knife"));
        }

        [Test]
        public void LosingTheWeaponLeavesFists()
        {
            p.Store(p.Chest, "knife", 1);
            Assert.That(p.Weapon, Is.Null);
            Assert.That(p.AttackDamage, Is.EqualTo(12 + 3));
        }

        [Test]
        public void CraftAndCook()
        {
            Assert.That(p.Make(Recipes.Crafting.First(r => r.Result == "bucket")));
            Assert.That(p.Inventory["bucket"], Is.EqualTo(2));
            Assert.That(p.Inventory["wood"], Is.EqualTo(3));
            p.Add("egg");
            Assert.That(p.Make(Recipes.Cooking.First(r => r.Result == "fried_egg")));
            Assert.That(p.Make(Recipes.Cooking.First(r => r.Result == "fried_egg")), Is.False);
        }

        // ---- fishing ----
        [Test]
        public void FishingZoneMatchesOriginal()
        {
            Assert.That(new FishingSession(Fish.All["roach"], 2, g.Rng).ZoneWidth, Is.EqualTo(.505f).Within(.001f));
            Assert.That(new FishingSession(Fish.All["crayfish"], 1, g.Rng).ZoneWidth, Is.EqualTo(.28f).Within(.001f));
            Assert.That(new FishingSession(Fish.All["roach"], 20, g.Rng).ZoneWidth, Is.EqualTo(.62f));
        }

        [Test]
        public void FishingNeedsRodAndCanBeWon()
        {
            p.Select("knife");
            Assert.That(g.StartFishing(), Is.False);
            p.Select("fishing_rod");
            var q = Take(Npc.Bohun, "sotnyk_fish");
            int caught = 0;
            for (int n = 0; n < 8; n++)
            {
                Assert.That(g.StartFishing());
                for (int i = 0; i < 3000 && g.Fishing != null; i++) g.TickFishing(.02f, g.Fishing.FishPos > g.Fishing.ZonePos);
                Assert.That(g.Fishing, Is.Null);
                caught = p.Inventory["fish"];
            }
            Assert.That(caught, Is.GreaterThanOrEqualTo(6));
            Assert.That(q.Completed);
        }

        // ---- quests ----
        [Test]
        public void QuestFlow()
        {
            var q = Take(Npc.Omelko, "forester_wood");
            p.Select("axe");
            var tree = new Flora(g, "Дуб", null, true);
            for (int i = 0; i < 4; i++) tree.Interact();
            Assert.That(q.Completed);
            var v = new Villager(g, Npc.Omelko, "Лісник");
            g.Dialogue.Open(v);
            Assert.That(q.TurnedIn);
            Assert.That(p.Talers, Is.EqualTo(50 + 26));
            Assert.That(g.Dialogue.Title, Does.Contain("КВЕСТ ЗДАНО"));
        }

        [Test]
        public void FinaleWaitsForTheOthers()
        {
            var offered = new HashSet<string>();
            for (int i = 0; i < 9; i++) offered.Add(g.Quests.Offer(Npc.Bohun, Season.Summer, 1).quest.Id);
            Assert.That(offered, Has.Count.EqualTo(3).And.No.Member("sotnyk_camp"));
            foreach (var q in g.Quests.All.Where(q => q.Giver == Npc.Bohun && !q.Finale)) q.TurnedIn = true;
            Assert.That(g.Quests.Offer(Npc.Bohun, Season.Summer).quest.Id, Is.EqualTo("sotnyk_camp"));
        }

        // ---- farm ----
        [Test]
        public void GrassToHayToBarnQuest()
        {
            var q = Take(Npc.Hrytsko, "shepherd_hay_barn");
            var grass = new GrassPatch(g);
            var dryer = new HayDryer(g);
            var barn = new HayBarn(g);
            dryer.Interact(); // starts full
            p.Select("scythe");
            for (int n = 0; n < 3; n++)
            {
                grass.Interact();
                Wait(60);
                dryer.Interact();
                Assert.That(dryer.State, Is.EqualTo(Workstation.Phase.Working));
                Wait(91);
                dryer.Interact();
            }
            Assert.That(p.Inventory["hay"], Is.EqualTo(4));
            for (int i = 0; i < 4; i++) barn.Interact();
            Assert.That(barn.Stored, Is.EqualTo(5));
            Assert.That(q.Completed);
        }

        [Test]
        public void MilkToCheese()
        {
            var cow = new Cow(g);
            p.Select("knife");
            cow.Interact();
            Assert.That(p.Inventory["milk"], Is.Zero);
            p.Select("bucket");
            cow.Interact();
            cow.Interact();
            Assert.That(p.Inventory["milk"], Is.EqualTo(1), "five minute cooldown");
            var barrel = new MilkBarrel(g);
            var press = new CheesePress(g);
            barrel.Interact();
            Wait(121);
            barrel.Interact();
            press.Interact();
            Wait(121);
            press.Interact();
            Assert.That((p.Inventory["cow_cheese"], p.Inventory["sour_cream"], p.Inventory["sour_milk"]), Is.EqualTo((1, 1, 0)));
        }

        [Test]
        public void CropsNeedMowerAndHumus()
        {
            var f = new CropField(g, "wheat");
            p.Select("axe");
            f.Interact();
            Assert.That(f.Ripe);
            p.Select("sickle");
            f.Interact();
            Assert.That((p.Inventory["wheat"], p.Inventory["straw"], p.Inventory["grain"]), Is.EqualTo((2, 2, 2)));
            f.Interact();
            Assert.That(f.Ripe, Is.False);
            new CompostPit(g).Interact();
            f.Interact();
            Assert.That(f.Ripe);
        }

        [Test]
        public void CompostTakes45Seconds()
        {
            var c = new CompostPit(g);
            c.Interact();
            p.Add("manure", 3);
            c.Interact();
            Wait(44);
            Assert.That(c.Ready, Is.Zero);
            Wait(2);
            Assert.That(c.Ready, Is.EqualTo(3));
        }

        [Test]
        public void EggHatchesAndChickGrowsWithinCaps()
        {
            new Egg(g);
            Wait(19);
            Assert.That(g.All<Chick>().Count(), Is.EqualTo(1));
            Wait(30);
            Assert.That(g.All<Chicken>().Count(), Is.EqualTo(1));
            for (int i = 0; i < 20; i++) new Chicken(g);
            g.Pass(3 * 2700);
            Assert.That(Coop.Birds(g), Is.LessThanOrEqualTo(21));
            Assert.That(g.All<CoopDirt>().Count(), Is.LessThanOrEqualTo(Coop.MaxDirt + 1));
        }

        [Test]
        public void ManureIsCapped()
        {
            for (int i = 0; i < 4; i++) new Cow(g);
            g.Pass(2000);
            Assert.That(g.All<Manure>().Count(), Is.EqualTo(Cow.MaxManure));
        }

        // ---- market ----
        [Test]
        public void StallStockIs20To100AndRefreshes()
        {
            var s = new MarketStall(g, "x", MarketStall.SmithPool);
            for (int i = 0; i < 50; i++)
            {
                s.Refresh();
                Assert.That(s.Stock.Values.Sum(), Is.InRange(20, 100));
                Assert.That(s.Stock.Count, Is.GreaterThanOrEqualTo(6));
            }
        }

        [Test]
        public void StallIsShutAtNight()
        {
            var s = new MarketStall(g, "x", MarketStall.FoodPool);
            bool opened = false;
            g.Events.TradeOpened += _ => opened = true;
            g.Clock.AdvanceHours(13);
            s.Interact();
            Assert.That(opened, Is.False);
        }

        // ---- combat ----
        [Test]
        public void BeastWindsUpThenHitsOnlyInRange()
        {
            var w = new Beast(g, BeastKind.Wolf);
            Assert.That(w.UpdateAttack(.1f, 2), "starts");
            Assert.That(p.Hp, Is.EqualTo(100));
            for (int i = 0; i < 5; i++) w.UpdateAttack(.1f, 2);
            Assert.That(p.Hp, Is.EqualTo(89));
            for (int i = 0; i < 11; i++) w.UpdateAttack(.1f, 2);
            Assert.That(w.Winding);
            for (int i = 0; i < 6; i++) w.UpdateAttack(.1f, 6);
            Assert.That(p.Hp, Is.EqualTo(89), "dodged");
        }

        [Test]
        public void BanditDropsTalersAndReturns()
        {
            var b = new Beast(g, BeastKind.Bandit);
            b.TakeHit(84);
            Assert.That(b.Active);
            b.TakeHit(1);
            Assert.That(b.Active, Is.False);
            Assert.That(p.Talers, Is.EqualTo(70));
            Wait(301);
            Assert.That(b.Active);
            Assert.That(b.Hp, Is.EqualTo(85));
        }

        [Test]
        public void DeathSendsHomeHealed()
        {
            bool died = false;
            g.Events.PlayerDied += () => died = true;
            p.Hp = 5;
            g.HurtPlayer("Вовк", 12);
            Assert.That(died);
            Assert.That(p.Hp, Is.EqualTo(100));
        }

        // ---- new content ----
        [Test]
        public void BuildingChainMakesEveryNewProduct()
        {
            p.Add("wood", 60); p.Add("straw", 2); p.Add("iron_scrap", 2); p.Add("hemp", 5); p.Add("grain", 3);
            var hives = new Beehives(g);
            var mill = new Mill(g);
            var loom = new Loom(g);
            mill.Interact();
            Assert.That(mill.Built, Is.False, "needs Building 2");
            hives.Interact();
            mill.Interact();
            loom.Interact();
            Assert.That(hives.Built && mill.Built && loom.Built);
            mill.Interact();
            loom.Interact();
            Wait(181);
            hives.Interact();
            mill.Interact();
            loom.Interact();
            Assert.That((p.Inventory["honey"], p.Inventory["wax"], p.Inventory["flour"], p.Inventory["linen"]), Is.EqualTo((1, 2, 2, 2)));
            Assert.That(p.Make(Recipes.Cooking.First(r => r.Result == "bread")));
            p.Add("wolf_pelt", 3); p.Add("hare_pelt", 2); p.Add("fox_pelt");
            Assert.That(p.Make(Recipes.Crafting.First(r => r.Result == "fur_coat")));
            Assert.That(p.Make(Recipes.Crafting.First(r => r.Result == "fur_hat")));
        }

        [Test]
        public void EveryIngredientAndQuestTargetCanBeObtained()
        {
            var sources = new HashSet<string>(MarketStall.FoodPool.Concat(MarketStall.SmithPool).Concat(Recipes.Crafting.Concat(Recipes.Cooking).Select(r => r.Result)))
            {
                "wood", "grass", "hay", "alfalfa", "wheat", "oats", "barley", "hemp", "sunflower", "poppy", "millet", "straw", "grain", "blackberry", "mushrooms", "st_johns_wort", "flax",
                "milk", "sour_milk", "sour_cream", "cow_cheese", "egg", "feathers", "chicken_meat", "fish", "manure", "chicken_droppings", "humus", "water_bucket",
                "wolf_pelt", "hare_pelt", "fox_pelt", "honey", "wax", "flour", "linen",
                "coop_cleaned", "chickens_fed", "cow_milked", "hay_stored", "wolf_hunted", "bandit_defeated", "fish_caught", "ataman_defeated",
            };
            foreach (var r in Recipes.Crafting.Concat(Recipes.Cooking))
                foreach (var (id, _) in r.Cost) Assert.That(sources, Has.Member(id));
            foreach (var q in g.Quests.All) Assert.That(sources, Has.Member(q.Target));
        }

        // ---- regression tests for the original bugs ----
        [Test]
        public void Bug_AmmoCannotBeSoldForProfit()
        {
            var s = new MarketStall(g, "x", MarketStall.SmithPool);
            foreach (var id in new[] { "bullets", "gunpowder" })
            {
                int before = p.Talers;
                s.Stock[id] = 5;
                Assert.That(s.Buy(id));
                Assert.That(p.Inventory[id], Is.EqualTo(5));
                while (s.Sell(id)) { }
                Assert.That(p.Inventory[id], Is.Zero);
                Assert.That(p.Talers, Is.LessThan(before));
            }
        }

        [Test]
        public void Bug_TradingNeverProfitsAtAnySkill()
        {
            for (int lvl = 0; lvl < 30; lvl++, p.GainXp(Skills.Trading, 25))
                foreach (var i in Items.All.Values.Where(i => i.Buy > 1))
                    Assert.That(g.SellPrice(i), Is.LessThan(g.BuyPrice(i)), $"{i.Id} at trading {p.Level(Skills.Trading)}");
        }

        [Test]
        public void Bug_TradingSkillImprovesPrices()
        {
            var saber = Items.Get("hetman_saber");
            int buy = g.BuyPrice(saber), sell = g.SellPrice(saber);
            Assert.That((buy, sell), Is.EqualTo((160, 95)), "level 1 has the original prices");
            p.GainXp(Skills.Trading, 25 * 5);
            Assert.That(g.BuyPrice(saber), Is.LessThan(buy));
            Assert.That(g.SellPrice(saber), Is.GreaterThan(sell));
        }

        [Test]
        public void Bug_GranaryReturnsResources()
        {
            p.Add("wheat", 4);
            Granary.DepositAll(g);
            Assert.That((p.Inventory["wheat"], g.Granary["wheat"]), Is.EqualTo((0, 4)));
            p.Retrieve(g.Granary, "wheat", 3);
            Assert.That((p.Inventory["wheat"], g.Granary["wheat"]), Is.EqualTo((3, 1)));
        }

        [Test]
        public void Bug_CombatAndHerdingSkillsGrow()
        {
            var w = new Beast(g, BeastKind.Wolf);
            g.Strike(w);
            Assert.That(p.Xp(Skills.Melee), Is.GreaterThan(0));
            p.Add("pistol");
            g.Strike(w);
            Assert.That(p.Xp(Skills.Archery), Is.GreaterThan(0));
            p.Select("bucket");
            new Cow(g).Interact();
            Assert.That(p.Xp(Skills.Herding), Is.GreaterThan(0));
        }

        [Test]
        public void Bug_HuntingSkillGivesMorePelts()
        {
            p.GainXp(Skills.Hunting, 25 * 10);
            for (int i = 0; i < 40; i++) new Beast(g, BeastKind.Hare).TakeHit(99);
            Assert.That(p.Inventory["hare_pelt"], Is.InRange(48, 75));
        }

        [Test]
        public void Bug_FruitDoesNotRegrowInWinter()
        {
            var t = new Flora(g, "Яблуня", "apple", true);
            g.Clock.AdvanceSeason();
            g.Clock.AdvanceSeason();
            Assert.That(g.Clock.Season, Is.EqualTo(Season.Winter));
            Wait(400);
            Assert.That(t.HasFruit, Is.False);
            g.Clock.AdvanceSeason();
            Assert.That(t.HasFruit);
        }

        [Test]
        public void Bug_WinterPearQuestCanBeBought()
        {
            g.Clock.AdvanceSeason();
            g.Clock.AdvanceSeason();
            var q = Take(Npc.Hrytsko, "shepherd_berries_winter");
            var s = new MarketStall(g, "x", MarketStall.FoodPool);
            s.Stock["pear"] = 5;
            s.Buy("pear");
            s.Buy("pear");
            Assert.That(q.Completed);
        }

        [Test]
        public void Bug_EveryDroppingNeedsAShovel()
        {
            var d = new CoopDirt(g);
            p.Select("knife");
            d.Interact();
            Assert.That(d.Active);
            p.Select("shovel");
            d.Interact();
            Assert.That(d.Active, Is.False);
        }

        [Test]
        public void Bug_WellReturnsTheBucket()
        {
            var w = new Well(g);
            for (int i = 0; i < 4; i++) w.Interact();
            Assert.That((p.Inventory["bucket"], p.Inventory["water_bucket"]), Is.EqualTo((1, 1)));
        }

        [Test]
        public void Bug_AttacksHaveACooldown()
        {
            Assert.That(g.BeginAttack(), Is.EqualTo(GameModel.AttackResult.Swing));
            Assert.That(g.BeginAttack(), Is.EqualTo(GameModel.AttackResult.Cooling));
            g.TickCombat(.6f);
            Assert.That(g.BeginAttack(), Is.EqualTo(GameModel.AttackResult.Swing));
            p.Add("pistol");
            g.TickCombat(1);
            Assert.That(g.BeginAttack(), Is.EqualTo(GameModel.AttackResult.NoAmmo));
        }

        [Test]
        public void NightKnockReachesQuestGiver()
        {
            var v = new Villager(g, Npc.Vivdia, "Птахівниця");
            var door = new HouseDoor(g, v);
            Villager talked = null;
            g.Events.Talked += x => talked = x;
            door.Interact();
            Assert.That(talked, Is.Null);
            g.Clock.AdvanceHours(14);
            door.Interact();
            Assert.That(talked, Is.SameAs(v));
        }
    }
}
