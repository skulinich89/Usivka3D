using System;
using System.Collections.Generic;
using System.Linq;

namespace Sloboda.Core
{
    public static class Skills
    {
        public const string Fishing = "fishing", Hunting = "hunting", Running = "running", Building = "building", Crafting = "crafting",
            Farming = "farming", Herding = "herding", Archery = "archery", Melee = "melee", Trading = "trading";

        public static readonly (string id, string name)[] All =
        {
            (Fishing, "Риболовля"), (Hunting, "Мисливство"), (Running, "Біг"), (Building, "Будівництво"), (Crafting, "Ремесло"),
            (Farming, "Фермерство"), (Herding, "Скотарство"), (Archery, "Стрільба"), (Melee, "Холодна зброя"), (Trading, "Торгівля"),
        };
        public const float XpPerLevel = 25;
        public static int Base(string id) => id == Fishing ? 2 : 1;
        public static string Name(string id) => All.FirstOrDefault(s => s.id == id).name ?? id;
    }

    /// <summary>An ordered bag of items; order matters because the wheel scrolls through it.</summary>
    public sealed class Bag
    {
        readonly List<string> order = new();
        readonly Dictionary<string, int> count = new();

        public IReadOnlyList<string> Ids => order;
        public int this[string id] => count.TryGetValue(id, out var n) ? n : 0;
        public int Total => count.Values.Sum();

        public void Add(string id, int n)
        {
            if (n <= 0) return;
            if (!count.ContainsKey(id)) order.Add(id);
            count[id] = this[id] + n;
        }

        public bool Take(string id, int n = 1)
        {
            if (n <= 0 || this[id] < n) return false;
            if ((count[id] -= n) == 0) { count.Remove(id); order.Remove(id); }
            return true;
        }
    }

    /// <summary>The player's stats, inventory and skills.</summary>
    public sealed class Player
    {
        public const float SprintCost = 15, StaminaRegen = 7.5f, WalkSpeed = 7, RunSpeed = 12, RunXpPerSecond = 6;
        readonly GameEvents events;

        public int Talers = 50;
        public float Hp = 100, Stamina = 100;
        public readonly Bag Inventory = new(), Chest = new();
        public readonly List<string> Gear = new();
        readonly Dictionary<string, float> xp = new();
        int slot;

        /// <summary>Weapon in hand, or null for bare fists.</summary>
        public string Weapon { get; private set; } = "knife";

        public Player(GameEvents events)
        {
            this.events = events;
            foreach (var (id, n) in new[] { ("knife", 1), ("fishing_rod", 1), ("axe", 1), ("shovel", 1), ("bucket", 1), ("scythe", 1), ("sickle", 1), ("wood", 5), ("iron_scrap", 3), ("apple", 3), ("bread", 1) })
                Inventory.Add(id, n);
        }

        int GearSum(Func<ItemDef, int> f) => Gear.Sum(g => f(Items.Get(g)));
        int WeaponStat(Func<ItemDef, int> f) => Items.Get(Weapon) is { } w ? f(w) : 0;

        public int MaxHp => 100 + GearSum(i => i.MaxHp);
        public int MaxStamina => 100 + GearSum(i => i.MaxStamina);
        public int Armor => 2 + GearSum(i => i.Armor);
        public int FishingSkill => Level(Skills.Fishing) + GearSum(i => i.Fishing);
        public int HuntingSkill => Level(Skills.Hunting) + GearSum(i => i.Hunting);
        public int ArcherySkill => Level(Skills.Archery) + GearSum(i => i.Archery) + WeaponStat(i => i.Archery);
        public int MeleeSkill => Level(Skills.Melee) + GearSum(i => i.Melee) + WeaponStat(i => i.Melee);
        public bool WeaponIsRanged => Items.Get(Weapon)?.Ranged == true;
        public int AttackDamage => (Items.Get(Weapon)?.Damage ?? 12) + (WeaponIsRanged ? ArcherySkill * 4 : MeleeSkill * 3);

        public float Xp(string skill) => xp.TryGetValue(skill, out var v) ? v : 0;
        public int Level(string skill) => Skills.Base(skill) + (int)(Xp(skill) / Skills.XpPerLevel);

        public void GainXp(string skill, float amount)
        {
            int old = Level(skill);
            xp[skill] = Xp(skill) + amount;
            if (Level(skill) > old) events.Notify($"Новий рівень навику «{Skills.Name(skill)}»: {Level(skill)}!");
        }

        // ---- slots ----
        public int Slot => Inventory.Ids.Count == 0 ? 0 : slot % Inventory.Ids.Count;
        public string Selected => Inventory.Ids.Count == 0 ? null : Inventory.Ids[Slot];

        public void Scroll(int delta)
        {
            int n = Inventory.Ids.Count;
            if (n == 0) return;
            slot = ((Slot + delta) % n + n) % n;
            if (Items.Get(Selected).Category == Cat.Weapon) Weapon = Selected;
            events.InventoryChanged();
        }

        public bool Holding(string id) => Selected == id;
        public bool HoldingMower => Holding("scythe") || Holding("sickle");

        /// <summary>Select an item if the player has it.</summary>
        public bool Select(string id)
        {
            for (int i = 0; i < Inventory.Ids.Count; i++)
                if (Inventory.Ids[i] == id) { slot = i; Scroll(0); return true; }
            return false;
        }

        // ---- items ----
        public void Add(string id, int n = 1)
        {
            Inventory.Add(id, n);
            var item = Items.Get(id);
            if (item.Category == Cat.Weapon && item.Damage > WeaponStat(w => w.Damage)) Weapon = id;
            else if (item.Category == Cat.Gear && !Gear.Contains(id)) Wear(id);
            events.InventoryChanged();
        }

        /// <summary>Remove items, dropping them from the hands and body when the last one goes.</summary>
        public bool Take(string id, int n = 1)
        {
            var sel = Selected;
            if (!Inventory.Take(id, n)) return false;
            if (Inventory[id] == 0)
            {
                Gear.Remove(id);
                if (Weapon == id) Weapon = null;
                ClampVitals();
            }
            // keep the same item in hand when an earlier slot disappears
            int at = -1;
            for (int i = 0; i < Inventory.Ids.Count; i++) if (Inventory.Ids[i] == sel) at = i;
            if (at >= 0) slot = at;
            events.InventoryChanged();
            return true;
        }

        void Wear(string id)
        {
            var i = Items.Get(id);
            Gear.Add(id);
            Hp = Math.Min(MaxHp, Hp + i.MaxHp);
            Stamina = Math.Min(MaxStamina, Stamina + i.MaxStamina);
        }

        void ClampVitals() { Hp = Math.Min(MaxHp, Hp); Stamina = Math.Min(MaxStamina, Stamina); }

        public string UseOrEquip(string id)
        {
            var item = Items.Get(id);
            if (item == null || Inventory[id] <= 0) return "Предмет відсутній.";
            if (item.Edible)
            {
                Hp = Math.Min(MaxHp, Hp + item.Hp);
                Stamina = Math.Min(MaxStamina, Stamina + item.Stamina);
                Take(id);
                return $"Спожито «{item.Name}»: +{item.Hp} HP, +{item.Stamina} Стаміни!";
            }
            if (item.Category == Cat.Weapon)
            {
                Weapon = id;
                events.InventoryChanged();
                return $"Взято в руки: «{item.Name}» (Урон: {AttackDamage})!";
            }
            if (item.Category == Cat.Gear)
            {
                bool off = Gear.Remove(id);
                if (off) ClampVitals(); else Wear(id);
                events.InventoryChanged();
                return off ? $"Знято: «{item.Name}»." : $"Одягнено: «{item.Name}»!";
            }
            return $"«{item.Name}» — ресурс (можна продати в ятці або здати в Комору).";
        }

        // ---- recipes ----
        public bool Can(Recipe r) => Level(Skills.Building) >= r.BuildLevel && r.Cost.All(c => Inventory[c.id] >= c.qty);

        public bool Make(Recipe r)
        {
            if (!Can(r))
            {
                events.Notify(r.Cooked ? "Не вистачає дров або інгредієнтів у печі!" : "Недостатньо ресурсів для крафту!");
                return false;
            }
            foreach (var (id, qty) in r.Cost) Take(id, qty);
            Add(r.Result, r.Qty);
            GainXp(Skills.Crafting, r.Cooked ? 8 : 10);
            events.Notify($"{(r.Cooked ? "Приготовано у печі" : "Скрафчено")}: {Items.Name(r.Result)} (x{r.Qty})!");
            for (int i = 0; i < r.Qty; i++) events.Progress(r.Result);
            return true;
        }

        // ---- storage ----
        /// <summary>Move items between two bags (inventory and chest or granary).</summary>
        public void Store(Bag bag, string id, int n)
        {
            n = Math.Min(n, Inventory[id]);
            if (n > 0 && Take(id, n)) { bag.Add(id, n); events.InventoryChanged(); }
        }

        public void Retrieve(Bag bag, string id, int n)
        {
            n = Math.Min(n, bag[id]);
            if (n <= 0 || !bag.Take(id, n)) return;
            Inventory.Add(id, n);
            events.InventoryChanged();
        }

        public int TakeDamage(int raw)
        {
            int taken = Math.Max(2, raw - Armor / 2);
            Hp = Math.Max(0, Hp - taken);
            return taken;
        }
    }
}
