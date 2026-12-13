using System;
using System.Collections.Generic;
using System.Linq;

namespace Sloboda.Core
{
    /// <summary>A market stall: new random goods (20–100 units) every 20 game minutes.</summary>
    public sealed class MarketStall : Interactable
    {
        public const float RefreshGameSeconds = 20 * 60;
        public readonly string Title;
        readonly string[] pool;
        float elapsed;
        public readonly Dictionary<string, int> Stock = new();

        public static readonly string[] FoodPool = { "apple", "pear", "plum", "cherry", "raspberry", "currant", "redcurrant", "cheese", "milk", "beef", "chicken_meat", "egg", "omelet", "bread", "honey", "kulesh", "borscht" };
        /// <summary>The original smithy goods plus scrap iron, which was otherwise impossible to find.</summary>
        public static readonly string[] SmithPool = { "knife", "sword", "fishing_rod", "pistol", "shovel", "axe", "bullets", "gunpowder", "bucket", "leather_vest", "chainmail", "cossack_boots", "hunter_quiver", "iron_scrap" };

        public MarketStall(GameModel g, string title, string[] pool) : base(g)
        {
            Title = title;
            this.pool = pool;
            Refresh();
        }

        public void Refresh()
        {
            Stock.Clear();
            int total = G.Rng.Next(20, 101);
            var chosen = pool.OrderBy(_ => G.Rng.Next()).Take(G.Rng.Next(6, pool.Length + 1)).ToArray();
            foreach (var id in chosen) Stock[id] = 1;
            for (int i = chosen.Length; i < total; i++) Stock[chosen[G.Rng.Next(chosen.Length)]]++;
            Changed();
        }

        public override void Tick(float dt, float gameDt)
        {
            if ((elapsed += gameDt) < RefreshGameSeconds) return;
            elapsed %= RefreshGameSeconds;
            Refresh();
        }

        public override string Prompt => G.Clock.IsFairOpen
            ? $"[E] Відкрити товари ятки ({Stock.Values.Sum()} од. в наявності): {Title}"
            : $"{Title} (Ярмарок зачинено вночі, приходьте вдень)";

        public override void Interact()
        {
            if (G.Clock.IsFairOpen) G.Events.TradeOpened(this);
            else Say("Вночі ярмарок порожній! Приходьте вдень (06:00–19:30).");
        }

        /// <summary>What the player may sell: not the weapon in hand, and only whole packs.</summary>
        public IEnumerable<string> Sellable => Inv.Ids.Where(id => id != P.Weapon && Inv[id] >= Items.Get(id).Pack);

        public bool Buy(string id)
        {
            Stock.TryGetValue(id, out int left);
            if (left <= 0) { Say("Цей товар закінчився у ятці!"); return false; }
            var item = Items.Get(id);
            int price = G.BuyPrice(item);
            if (P.Talers < price) { Say($"Бракує талярів! Потрібно {price} тал."); return false; }
            P.Talers -= price;
            Stock[id] = left - 1;
            P.GainXp(Skills.Trading, 1);
            P.Add(id, item.Pack);
            Say($"Куплено: {item.Name} (-{price} тал.)!");
            G.Quests.OnBought(id);
            return true;
        }

        public bool Sell(string id)
        {
            var item = Items.Get(id);
            if (!Sellable.Contains(id)) return false;
            int price = G.SellPrice(item);
            P.Talers += price;
            Stock.TryGetValue(id, out int had);
            Stock[id] = had + 1;
            P.GainXp(Skills.Trading, 1);
            P.Take(id, item.Pack);
            Say($"Продано: {item.Name} (+{price} тал.)!");
            return true;
        }
    }

    public enum Place { Work, Home, Fair, Church }

    /// <summary>A named villager who gives quests and follows a daily routine.</summary>
    public sealed class Villager : Interactable
    {
        public readonly string Name, Role;
        readonly (float hour, Place place)[] routine;

        static readonly Dictionary<string, (float, Place)[]> Routines = new()
        {
            [Npc.Yaryna] = new[] { (0f, Place.Home), (5.8f, Place.Fair), (19.5f, Place.Home) },
            [Npc.Taras] = new[] { (0f, Place.Home), (5.8f, Place.Fair), (19.5f, Place.Home) },
            [Npc.Vivdia] = new[] { (0f, Place.Home), (6f, Place.Work), (10f, Place.Church), (12f, Place.Work), (20f, Place.Home) },
            [Npc.Hrytsko] = new[] { (0f, Place.Home), (5.5f, Place.Work), (12.5f, Place.Fair), (14f, Place.Work), (20f, Place.Home) },
            [Npc.Omelko] = new[] { (0f, Place.Home), (6f, Place.Work), (21f, Place.Home) },
            [Npc.Bohun] = new[] { (0f, Place.Home), (6f, Place.Work), (15f, Place.Fair), (17f, Place.Work), (21f, Place.Home) },
            [Npc.Onufriy] = new[] { (0f, Place.Home), (5.5f, Place.Work), (21f, Place.Home) },
            [Npc.Yarema] = new[] { (0f, Place.Home), (7f, Place.Work), (16f, Place.Church), (17.5f, Place.Work), (20f, Place.Home) },
        };

        public Villager(GameModel g, string name, string role) : base(g)
        {
            Name = name;
            Role = role;
            routine = Routines[name];
        }

        public Place Place => routine.Last(r => G.Clock.Hour >= r.hour).place;
        public override string Prompt => $"[E] Поговорити: {Name} ({Role})";
        public override void Interact() => G.Events.Talked(this);
    }

    /// <summary>A villager's front door: knock when they are home so their quests stay reachable at night.</summary>
    public sealed class HouseDoor : Interactable
    {
        public readonly Villager Owner;
        public HouseDoor(GameModel g, Villager owner) : base(g) => Owner = owner;
        bool Home => Owner.Place == Place.Home;
        public override string Prompt => Home ? $"[E] Постукати у двері: {Owner.Name}" : $"Хата: {Owner.Name} (зараз нікого немає вдома)";
        public override void Interact()
        {
            G.Events.Sound("knock");
            if (Home) G.Events.Talked(Owner);
            else Say("Ніхто не відповідає. Господар зараз у селі.");
        }
    }

    /// <summary>The conversation panel: one quest at a time, accepted, skipped or turned in.</summary>
    public sealed class Dialogue
    {
        readonly GameModel g;
        public Villager With { get; private set; }
        public string Title { get; private set; }
        public string Body { get; private set; }
        public bool HasOffer { get; private set; }
        public MarketStall Stall { get; private set; }
        public Action Changed = delegate { };

        public Dialogue(GameModel g) => this.g = g;

        public void Open(Villager v, MarketStall stall = null)
        {
            With = v;
            Stall = stall;
            var done = g.Quests.TurnIn(v.Name);
            if (done == null) { ShowOffer(0); return; }
            var reward = $"+{done.Reward} тал.";
            if (done.RewardItem != null) reward += $" та нагорода: «{Items.Name(done.RewardItem)}»";
            var (next, i, n) = g.Quests.Offer(v.Name, g.Clock.Season);
            HasOffer = next != null;
            Title = $"{v.Name} ({v.Role}) — КВЕСТ ЗДАНО! ({reward})";
            Body = $"Дякую за виконану роботу «{done.Title}»! Ось твоя заслужена нагорода." + (next != null ? $" Наступне завдання ({i}/{n}): «{next.Title}» — {next.Description}" : "");
            Changed();
        }

        void ShowOffer(int step)
        {
            var (q, i, n) = g.Quests.Offer(With.Name, g.Clock.Season, step);
            HasOffer = q != null;
            Title = q == null ? $"{With.Name} ({With.Role})" : $"{With.Name} ({With.Role}) — Завдання {i} із {n}" + (q.Accepted ? " [ВЖЕ ПРИЙНЯТО]" : "");
            Body = q == null ? "Усі мої завдання ти вже виконав та здав, козаче! Слава Україні!"
                : $"«{q.Title}»: {q.Description} (Нагорода: {q.Reward} тал.{(q.RewardItem != null ? " та «" + Items.Name(q.RewardItem) + "»" : "")})";
            Changed();
        }

        public void Next() { if (With != null) ShowOffer(1); }

        public void Accept()
        {
            if (With == null) return;
            var q = g.Quests.Accept(With.Name, g.Clock.Season);
            if (q == null) return;
            g.Events.Notify($"Прийнято квест: «{q.Title}»!");
            Close();
        }

        public void Trade()
        {
            if (Stall == null) return;
            var s = Stall;
            Close();
            s.Interact();
        }

        public void Close() { With = null; Stall = null; Changed(); }
    }

    public sealed class Granary : Interactable
    {
        public static readonly string[] Keys =
        {
            "wood", "hay", "grass", "alfalfa", "straw", "grain", "manure", "chicken_droppings", "spoiled_food", "humus", "water_bucket", "egg", "feathers", "fish",
            "wolf_pelt", "hare_pelt", "fox_pelt", "wax", "linen", "flax", "blackberry", "mushrooms", "st_johns_wort", "wheat", "millet", "barley", "oats",
            "apple", "pear", "plum", "cherry", "raspberry", "currant", "redcurrant",
            // missing from the original list
            "hemp", "sunflower", "poppy", "flour", "wax_candle",
        };
        public Granary(GameModel g) : base(g) { }
        public override string Prompt => $"[E] Комора (Банк ресурсів): здати або забрати (у вас: {Keys.Sum(k => Inv[k])} | у коморі: {G.Granary.Total})";
        public override void Interact() => G.Events.MenuOpened(Menu.Granary);

        public static int DepositAll(GameModel g)
        {
            int n = 0;
            foreach (var k in Keys)
            {
                int q = g.Player.Inventory[k];
                g.Player.Store(g.Granary, k, q);
                n += q;
            }
            g.Events.Notify(n > 0 ? $"Здано в Комору ресурсів: {n} од.!" : $"У Коморі зберігається всього {g.Granary.Total} од. ресурсів.");
            return n;
        }
    }

    public sealed class Bed : Interactable
    {
        public Bed(GameModel g) : base(g) { }
        public override string Prompt => "[E] Лягти спати до ранку (відновити HP і Стаміну)";
        public override void Interact()
        {
            G.SleepTillMorning();
            Say("Ви добре виспались на ліжку! HP та Стаміну повністю відновлено.");
        }
    }

    public sealed class Chest : Interactable
    {
        public Chest(GameModel g) : base(g) { }
        public override string Prompt => $"[E] Відкрити скриню у хаті (у скрині: {P.Chest.Total} од.)";
        public override void Interact() => G.Events.MenuOpened(Menu.Chest);
    }

    public sealed class Stove : Interactable
    {
        public Stove(GameModel g) : base(g) { }
        public override string Prompt => "[E] Піч у хаті (готувати страви з дров та інгредієнтів)";
        public override void Interact() => G.Events.MenuOpened(Menu.Cooking);
    }

    public sealed class BellTower : Interactable
    {
        public float Ringing { get; private set; }
        public BellTower(GameModel g) : base(g) { }
        public override string Prompt => "[E] Посмикати мотузку дзвіниці (святковий церковний передзвін)";
        public override void Tick(float dt, float gameDt) => Ringing = Math.Max(0, Ringing - dt);
        public override void Interact()
        {
            Ringing = 4.2f;
            G.Events.Sound("bells");
            Say("ДЗВІН-ДЗЕЛЕНЬ! Над слободою лунають святкові церковні дзвони!");
        }
    }

    public sealed class WeaponRack : Interactable
    {
        public WeaponRack(GameModel g) : base(g) { }
        public override string Prompt => "Арсенал Сотника: козацькі гармати, пістолі, мушкети, шаблюки, коса, вила та довбня";
        public override void Interact() { }
    }

    public sealed class FishingSpot : Interactable
    {
        public FishingSpot(GameModel g) : base(g) { }
        public override string Prompt => P.Holding("fishing_rod") ? "[E] або [F] Закинути вудку (міні-гра риболовлі)" : "Візьміть у руку Вудку (коліщатко миші), щоб ловити рибу";
        public override void Interact() => G.StartFishing();
    }

    /// <summary>The crane well: hang the bucket, lower it, raise it, take the water. The empty bucket comes back too.</summary>
    public sealed class Well : Interactable
    {
        public enum Step { Idle, Hung, Lowered, Raised }
        public Step State { get; private set; }
        public Well(GameModel g) : base(g) { }

        public override string Prompt => State switch
        {
            Step.Idle => $"[E] Криниця-журавель: повісити відро на кінець гака (у вас відер: {Inv["bucket"]})",
            Step.Hung => "[E] Опустити журавель із відром у криницю за водою",
            Step.Lowered => "[E] Набрати води та підняти журавель із криниці",
            _ => "[E] Забрати з гака журавля повне відро з водою",
        };

        public override void Interact()
        {
            switch (State)
            {
                case Step.Idle:
                    if (!P.Take("bucket")) { Say("Спочатку візьміть або купіть порожнє Відро, щоб повісити на гак журавля!"); return; }
                    State = Step.Hung;
                    Say("Ви повісили порожнє відро на кінець гака журавля.");
                    break;
                case Step.Hung:
                    State = Step.Lowered;
                    G.Events.Sound("splash");
                    Say("Журавель опустив відро у холодну криничну воду!");
                    break;
                case Step.Lowered:
                    State = Step.Raised;
                    Say("Ви набрали води та підняли журавель вгору!");
                    break;
                default:
                    State = Step.Idle;
                    P.Add("bucket");
                    Say("Ви зняли з гака повне Відро з водою (+1 Відро з водою)!");
                    G.Gain("water_bucket");
                    break;
            }
            Changed();
        }
    }
}
