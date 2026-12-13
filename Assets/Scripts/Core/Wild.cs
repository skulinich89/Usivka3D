using System;

namespace Sloboda.Core
{
    /// <summary>A fruit tree, a berry bush or a timber tree.</summary>
    public sealed class Flora : Interactable
    {
        public const int MaxChops = 5;
        public const float FruitRegrow = 120;
        public readonly string Title, Fruit;
        public readonly bool IsTree;
        public bool HasFruit { get; private set; }
        public int Chops { get; private set; }
        float respawn, regrow;

        /// <param name="fruit">Item picked from it, or null for timber.</param>
        public Flora(GameModel g, string title, string fruit, bool isTree) : base(g)
        {
            Title = title; Fruit = fruit; IsTree = isTree;
            HasFruit = fruit != null;
        }

        public override string Prompt => HasFruit ? $"[E] Зібрати врожай: {Title}"
            : !IsTree ? $"{Title} (ягоди ще не дозріли)"
            : P.Holding("axe") ? $"[E] або [ЛКМ] Рубати сокирою ({Chops}/{MaxChops}): {Title}" : $"Візьміть у руку Сокиру (коліщатко миші), щоб рубати: {Title}";

        public override void OnSeason(Season s)
        {
            if (Fruit == null) return;
            HasFruit = s != Season.Winter;
            Changed();
        }

        public override void Tick(float dt, float gameDt)
        {
            if (!Active)
            {
                if ((respawn -= dt) > 0) return;
                Chops = 0;
                HasFruit = Fruit != null && G.Clock.Season != Season.Winter;
                SetActive(true);
                return;
            }
            if (Fruit == null || HasFruit || G.Clock.Season == Season.Winter || (regrow -= dt) > 0) return;
            HasFruit = true;
            Changed();
        }

        public override void Interact()
        {
            if (!Active) return;
            if (!HasFruit) { if (IsTree) Chop(); return; }
            HasFruit = false;
            regrow = FruitRegrow;
            Changed();
            G.Events.Sound("pick");
            Say($"Зібрано врожай: {Title}!");
            G.Gain(Fruit);
        }

        public bool Chop()
        {
            if (!Active || !IsTree) return false;
            if (!P.Holding("axe")) { Say("Щоб рубати дерева, візьміть у руку Сокиру коліщатком миші!"); return false; }
            Chops++;
            G.Events.Sound("chop");
            P.GainXp(Skills.Crafting, 4);
            if (Chops >= MaxChops)
            {
                respawn = G.Range(180, 300);
                Say($"Дерево зрубано після 5 ударів (+1 дрова)! Нове виросте через ~{(int)respawn} сек.");
                SetActive(false);
            }
            else
            {
                Say($"Удар сокирою по дереву ({Chops}/{MaxChops}) — +1 дрова!");
                Changed();
            }
            G.Gain("wood");
            return true;
        }
    }

    public sealed class Forage : Interactable
    {
        public const float RespawnSeconds = 150;
        public readonly string Item, Title;
        float timer;
        public Forage(GameModel g, string item) : base(g)
        {
            Item = item;
            Title = item switch { "blackberry" => "Кущ ожини", "mushrooms" => "Лісові гриби", "st_johns_wort" => "Звіробій", _ => "Посів льону" };
        }

        public override string Prompt => $"[E] Зібрати у лісі: {Title}";
        public override void OnSeason(Season s) => SetActive(s != Season.Winter);
        public override void Tick(float dt, float gameDt)
        {
            if (Active || G.Clock.Season == Season.Winter || (timer -= dt) > 0) return;
            SetActive(true);
        }

        public override void Interact()
        {
            if (!Active) return;
            timer = RespawnSeconds;
            SetActive(false);
            G.Events.Sound("pick");
            P.GainXp(Skills.Hunting, 6);
            Say($"Зібрано у лісі ({Title}): +2 од.! Відновиться за ~{(int)RespawnSeconds} сек.");
            G.Gain(Item, 2);
        }
    }

    public enum BeastKind { Wolf, Bandit, Hare, Fox, Ataman }

    /// <summary>An enemy or game animal. The view moves it; the rules live here.</summary>
    public sealed class Beast : Interactable
    {
        public readonly BeastKind Kind;
        public readonly string Name;
        public readonly int MaxHp, Damage;
        public readonly float Aggro, Range, Speed, Cooldown;
        /// <summary>Seconds between the visible start of an attack and the blow, long enough to step away.</summary>
        public const float WindUp = .45f;
        public int Hp { get; private set; }
        public bool Hostile => Damage > 0;
        public bool Winding => windUp > 0;
        /// <summary>Does not come back once killed (the bandit camp).</summary>
        public bool OneLife;
        /// <summary>Raised when hit, and when its own blow lands or misses.</summary>
        public Action Hurt = delegate { }, Struck = delegate { };
        float cooldown, windUp, respawn;

        public Beast(GameModel g, BeastKind kind) : base(g)
        {
            Kind = kind;
            (Name, MaxHp, Damage, Aggro, Range, Speed, Cooldown) = kind switch
            {
                BeastKind.Wolf => ("Вовк", 60, 12, 9.5f, 2.4f, 4.4f, 1.6f),
                BeastKind.Bandit => ("Розбійник", 85, 16, 9.5f, 2.5f, 3.8f, 1.8f),
                BeastKind.Ataman => ("Отаман розбійників", 180, 22, 12f, 2.7f, 4.2f, 1.6f),
                BeastKind.Hare => ("Заєць", 25, 0, 7f, 0f, 7f, 0f),
                _ => ("Лисиця", 40, 0, 10.5f, 0f, 5.2f, 0f),
            };
            Hp = MaxHp;
        }

        public override string Prompt => Kind switch
        {
            BeastKind.Wolf => $"[E] Атакувати вовка ({Hp} HP)",
            BeastKind.Hare => $"[E] або [ЛКМ] Полювати на зайця ({Hp} HP)",
            BeastKind.Fox => $"[E] або [ЛКМ] Полювати на лисицю ({Hp} HP)",
            BeastKind.Bandit => $"[E] Битися з розбійником ({Hp} HP)",
            _ => $"[E] Битися з отаманом ({Hp} HP)",
        };

        /// <summary>Does nothing: the player controller owns the swing and calls GameModel.Strike.</summary>
        public override void Interact() { }

        /// <summary>Drive the attack; returns true on the frame a wind-up starts.</summary>
        public bool UpdateAttack(float dt, float distance)
        {
            if (!Active || !Hostile) return false;
            cooldown -= dt;
            if (windUp > 0)
            {
                if ((windUp -= dt) > 0) return false;
                Struck();
                if (distance <= Range + .3f) G.HurtPlayer(Name, Damage);
                return false;
            }
            if (distance > Range || cooldown > 0) return false;
            cooldown = Cooldown;
            windUp = WindUp;
            return true;
        }

        public override void Tick(float dt, float gameDt)
        {
            if (Active || OneLife || (respawn -= dt) > 0) return;
            Hp = MaxHp;
            SetActive(true);
            if (Kind == BeastKind.Bandit) Say("У лісі знову з'явився розбійник!");
        }

        /// <summary>Each hunting level gives 8% for a second pelt, up to half the time.</summary>
        int Pelts() => G.Rng.NextDouble() < Math.Min(.5, .08 * (P.HuntingSkill - 1)) ? 2 : 1;

        public void TakeHit(int damage)
        {
            if (!Active) return;
            Hp -= damage;
            if (Kind == BeastKind.Fox) G.Events.Sound("yelp");
            if (Hp > 0)
            {
                if (Kind == BeastKind.Wolf) Say($"Ви вдарили вовка на {damage} урону! Залишилось {Hp} HP.");
                else if (Hostile) Say($"Удар: {Name} (-{damage} HP)! Залишилось {Hp} HP.");
                Hurt();
                Changed();
                return;
            }
            windUp = 0;
            respawn = G.Range(180, 300);
            int n;
            switch (Kind)
            {
                case BeastKind.Wolf:
                    n = Pelts();
                    P.GainXp(Skills.Hunting, 14);
                    Say($"Ви здолали вовка (+{n} шкура вовка)!");
                    G.Gain("wolf_pelt", n);
                    G.Events.Progress("wolf_hunted");
                    break;
                case BeastKind.Hare:
                    n = Pelts();
                    P.GainXp(Skills.Hunting, 12);
                    Say($"Ви вполювали зайця (+{n} Шкурка зайця, +12 Полювання)!");
                    G.Gain("hare_pelt", n);
                    break;
                case BeastKind.Fox:
                    n = Pelts();
                    P.GainXp(Skills.Hunting, 16);
                    Say($"Ви вполювали лисицю (+{n} Хутро лисиці, +16 Полювання)!");
                    G.Gain("fox_pelt", n);
                    break;
                case BeastKind.Ataman:
                    P.Talers += 100;
                    Say("Отамана здолано! (+100 талярів із розбійницької скарбниці)");
                    G.Events.Progress("ataman_defeated");
                    break;
                default:
                    P.Talers += 20;
                    P.Add("iron_scrap");
                    Say("Ви перемогли розбійника (+20 талярів трофеїв, +1 брухт заліза)!");
                    G.Events.Progress("bandit_defeated");
                    break;
            }
            SetActive(false);
        }
    }
}
