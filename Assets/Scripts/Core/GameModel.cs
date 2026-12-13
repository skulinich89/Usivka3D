using System;
using System.Collections.Generic;
using System.Linq;

namespace Sloboda.Core
{
    /// <summary>Something in the world the player can look at and use with E.</summary>
    public abstract class Interactable
    {
        protected readonly GameModel G;
        protected Interactable(GameModel g) { G = g; g.Register(this); }

        /// <summary>False when felled, picked, dead or hidden.</summary>
        public bool Active { get; private set; } = true;
        public float X, Z;
        public Action Changed = delegate { };

        public abstract string Prompt { get; }
        public abstract void Interact();
        public virtual void Tick(float dt, float gameDt) { }
        public virtual void OnSeason(Season s) { }

        protected void SetActive(bool on) { Active = on; Changed(); }
        protected void Remove() { SetActive(false); G.Unregister(this); }

        protected Player P => G.Player;
        protected Bag Inv => G.Player.Inventory;
        protected void Say(string s) => G.Events.Notify(s);
        protected static int Secs(float t) => Math.Max(1, (int)t);
    }

    /// <summary>The whole game state, free of any engine types.</summary>
    public sealed class GameModel
    {
        public readonly Random Rng;
        public readonly GameEvents Events = new();
        public readonly GameClock Clock = new();
        public readonly Player Player;
        public readonly QuestLog Quests;
        public readonly Weather Weather;
        public readonly Dialogue Dialogue;
        public readonly Bag Granary = new();
        public FishingSession Fishing { get; private set; }

        readonly List<Interactable> things = new();
        public IReadOnlyList<Interactable> Things => things;
        public IEnumerable<T> All<T>() where T : Interactable => things.OfType<T>();

        public GameModel(int? seed = null)
        {
            Rng = seed is { } s ? new Random(s) : new Random();
            Player = new Player(Events);
            Quests = new QuestLog(Events);
            Weather = new Weather(this);
            Dialogue = new Dialogue(this);
            Clock.SeasonChanged += OnSeason;
            Events.QuestTurnedIn += OnTurnedIn;
        }

        internal void Register(Interactable i) => things.Add(i);
        internal void Unregister(Interactable i) => things.Remove(i);

        public float Range(float a, float b) => a + (float)Rng.NextDouble() * (b - a);

        public void Tick(float dt)
        {
            Clock.Update(dt);
            float gameDt = dt * GameClock.GameRate;
            Weather.Tick(gameDt);
            // backwards, because things may remove themselves; anything spawned meanwhile starts next tick
            for (int i = things.Count - 1; i >= 0; i--)
                if (i < things.Count) things[i].Tick(dt, gameDt);
        }

        /// <summary>Let time pass quickly (sleeping), in small steps so every timer behaves.</summary>
        public void Pass(float seconds)
        {
            for (; seconds > 0; seconds -= 1) Tick(Math.Min(1, seconds));
        }

        public void SleepTillMorning()
        {
            float hours = (6.5f - Clock.Hour + 24) % 24;
            Pass(hours / 24 * GameClock.DaySeconds);
            Player.Hp = Player.MaxHp;
            Player.Stamina = Player.MaxStamina;
            Events.Slept();
            Events.InventoryChanged();
        }

        void OnSeason(Season s)
        {
            foreach (var t in things.ToArray()) t.OnSeason(s);
            Weather.Roll();
            Events.SeasonChanged(s);
            Events.QuestsChanged();
            Events.Notify($"Настала пора року: {GameClock.NameOf(s)}!");
        }

        void OnTurnedIn(Quest q)
        {
            Player.Talers += q.Reward;
            Player.GainXp(Skills.Trading, 10);
            var msg = $"Здано квест «{q.Title}» (+{q.Reward} тал.)!";
            if (q.RewardItem != null)
            {
                Player.Add(q.RewardItem);
                msg += $" Отримано: «{Items.Name(q.RewardItem)}»!";
            }
            Events.Notify(msg);
        }

        /// <summary>Give the player a gathered resource and advance quests that want it.</summary>
        public void Gain(string item, int n = 1)
        {
            Player.Add(item, n);
            for (int i = 0; i < n; i++) Events.Progress(item);
        }

        // ---- trade ----
        public int BuyPrice(ItemDef i) => Math.Max(1, (int)Math.Ceiling(i.Buy * Math.Max(.8f, 1 - .02f * (Player.Level(Skills.Trading) - 1)) - .001f));

        /// <summary>Price for one pack. Never reaches the buying price, so trading in circles cannot earn money.</summary>
        public int SellPrice(ItemDef i)
        {
            int price = (int)(i.Sell * Math.Min(1.2f, 1 + .02f * (Player.Level(Skills.Trading) - 1)) + .001f);
            return Math.Max(1, Math.Min(price, BuyPrice(i) - 1));
        }

        // ---- fishing ----
        public bool StartFishing()
        {
            if (Fishing != null) return false;
            if (!Player.Holding("fishing_rod"))
            {
                Events.Notify("Для ловіння риби візьміть у руку Вудку коліщатком миші!");
                return false;
            }
            Fishing = new FishingSession(Fish.Pick(Clock.Season, Rng), Player.FishingSkill, Rng);
            Events.FishingStarted();
            return true;
        }

        public void CancelFishing() => Fishing = null;

        public void TickFishing(float dt, bool pull)
        {
            if (Fishing == null) return;
            var result = Fishing.Update(dt, pull);
            if (result == FishingSession.Result.Active) return;
            var species = Fishing.Species;
            Fishing = null;
            if (result == FishingSession.Result.Escaped)
            {
                Events.Notify("Риба зірвалася з гачка! Спробуйте ще раз або купіть вудку у Коваля.");
                return;
            }
            var caught = Fish.Catch(species, Rng);
            Player.Add("fish");
            Player.GainXp(Skills.Fishing, 12);
            Events.Sound("splash");
            Events.FishCaught(caught);
            Events.Notify($"Чудово! Спіймано: {species.Name} ({caught.Kg:0.00} кг)!");
            Events.Progress("fish_caught");
        }

        // ---- combat ----
        public enum AttackResult { Cooling, NoAmmo, Swing, Shot }
        public const float MeleeRange = 5.2f, PistolRange = 28, AimDot = .78f;
        public float AttackCooldown { get; private set; }
        public float AttackRange => Player.WeaponIsRanged ? PistolRange : MeleeRange;

        public void TickCombat(float dt) => AttackCooldown = Math.Max(0, AttackCooldown - dt);

        /// <summary>Spend the attack and its ammunition. The caller lands the blow with Strike when the animation connects.</summary>
        public AttackResult BeginAttack()
        {
            if (AttackCooldown > 0) return AttackResult.Cooling;
            if (!Player.WeaponIsRanged)
            {
                AttackCooldown = .55f;
                return AttackResult.Swing;
            }
            if (Player.Inventory["bullets"] <= 0 || Player.Inventory["gunpowder"] <= 0)
            {
                AttackCooldown = .4f;
                Events.Notify("Для пострілу з пістоля потрібні кулі та порох (купіть у Коваля)!");
                return AttackResult.NoAmmo;
            }
            Player.Take("bullets");
            Player.Take("gunpowder");
            AttackCooldown = 1.1f;
            return AttackResult.Shot;
        }

        public void Strike(Beast target)
        {
            if (target == null || !target.Active) return;
            bool ranged = Player.WeaponIsRanged;
            int dmg = Player.AttackDamage;
            Player.GainXp(ranged ? Skills.Archery : Skills.Melee, ranged ? 4 : 3);
            target.TakeHit(dmg);
        }

        public void HurtPlayer(string attacker, int raw)
        {
            int taken = Player.TakeDamage(raw);
            Events.Sound("grunt");
            Events.Notify($"{attacker} атакує вас! Отримано -{taken} HP (броня: {Player.Armor}).");
            Events.PlayerHurt();
            if (Player.Hp > 0) return;
            Player.Hp = Player.MaxHp;
            Events.PlayerDied();
            Events.Notify("Ви зазнали тяжких поранень і отямилися в селі!");
        }
    }

    public enum WeatherKind { Clear, Cloudy, Rain, Fog, Snow }

    public sealed class Weather
    {
        readonly GameModel g;
        float left = 4 * 3600;
        public WeatherKind Kind { get; private set; } = WeatherKind.Clear;
        public Action Changed = delegate { };

        public Weather(GameModel g) => this.g = g;

        public void Tick(float gameDt)
        {
            if ((left -= gameDt) <= 0) Roll();
        }

        public void Roll()
        {
            left = g.Range(2, 6) * 3600;
            int r = g.Rng.Next(100);
            Set(g.Clock.Season switch
            {
                Season.Winter => r < 35 ? WeatherKind.Snow : r < 50 ? WeatherKind.Fog : r < 70 ? WeatherKind.Cloudy : WeatherKind.Clear,
                Season.Summer => r < 12 ? WeatherKind.Rain : r < 18 ? WeatherKind.Fog : r < 35 ? WeatherKind.Cloudy : WeatherKind.Clear,
                _ => r < 25 ? WeatherKind.Rain : r < 40 ? WeatherKind.Fog : r < 60 ? WeatherKind.Cloudy : WeatherKind.Clear,
            });
        }

        public void Set(WeatherKind k) { Kind = k; Changed(); }
    }
}
