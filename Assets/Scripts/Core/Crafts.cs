using System;
using System.Linq;

namespace Sloboda.Core
{
    /// <summary>New production buildings. Each starts as a building site that needs materials and a Building level.</summary>
    public abstract class Build : Workstation
    {
        public bool Built { get; private set; }
        protected abstract string Title { get; }
        public abstract int Level { get; }
        public abstract (string id, int qty)[] Cost { get; }
        protected Build(GameModel g) : base(g) { }

        string CostText => string.Join(", ", Cost.Select(c => $"{Items.Name(c.id)} {Math.Min(Inv[c.id], c.qty)}/{c.qty}"));
        bool Skilled => P.Level(Skills.Building) >= Level;

        protected abstract string WorkPrompt { get; }
        protected abstract void Work();
        protected virtual void OnBuilt() { }

        public sealed override string Prompt => Built ? WorkPrompt
            : Skilled ? $"[E] Збудувати: {Title} ({CostText})" : $"Місце під забудову: {Title} (потрібне Будівництво {Level})";

        public sealed override void Interact()
        {
            if (Built) { Work(); return; }
            if (!Skilled) { Say($"Потрібен навик «Будівництво» рівня {Level}. Спершу збудуйте простіше."); return; }
            if (Cost.Any(c => Inv[c.id] < c.qty)) { Say($"Бракує матеріалів: {CostText}"); return; }
            foreach (var (id, qty) in Cost) P.Take(id, qty);
            Built = true;
            P.GainXp(Skills.Building, 25);
            G.Events.Sound("chop");
            OnBuilt();
            Changed();
            Say($"Збудовано: {Title}!");
        }
    }

    public sealed class Beehives : Build
    {
        public const float Seconds = 180;
        public Beehives(GameModel g) : base(g) { }
        protected override string Title => "Пасіка";
        public override int Level => 1;
        public override (string, int)[] Cost => new[] { ("wood", 6), ("straw", 2) };
        protected override void OnBuilt() => Begin(Seconds);
        protected override void Done() => Say("На пасіці дозрів мед!");
        bool Winter => G.Clock.Season == Season.Winter;
        public override void Tick(float dt, float gameDt) { if (!Winter) base.Tick(dt, gameDt); }
        protected override string WorkPrompt => State == Phase.Ready ? "[E] Зібрати мед і віск із вуликів"
            : Winter ? "Пасіка (бджоли зимують)" : $"Бджоли носять мед... ще {Secs(Timer)} сек";

        protected override void Work()
        {
            if (State != Phase.Ready) { Say(Winter ? "Взимку бджоли сплять." : $"Мед ще не дозрів: {Secs(Timer)} сек."); return; }
            Begin(Seconds);
            P.GainXp(Skills.Farming, 8);
            Say("Зібрано: +1 Мед липовий, +2 Бджолиний віск!");
            G.Gain("honey");
            G.Gain("wax", 2);
        }
    }

    public sealed class Mill : Build
    {
        public const float Seconds = 60;
        public Mill(GameModel g) : base(g) { }
        protected override string Title => "Вітряк";
        public override int Level => 2;
        public override (string, int)[] Cost => new[] { ("wood", 12), ("iron_scrap", 2) };
        protected override void Done() => Say("Вітряк змолов зерно: борошно готове!");
        protected override string WorkPrompt => State switch
        {
            Phase.Ready => "[E] Забрати борошно (2)",
            Phase.Working => $"Вітряк меле зерно... ще {Secs(Timer)} сек",
            _ => $"[E] Засипати 3 зерна у вітряк (у вас: {Inv["grain"]})",
        };

        protected override void Work()
        {
            if (State == Phase.Working) { Say($"Вітряк ще меле: {Secs(Timer)} сек."); return; }
            if (State == Phase.Ready) { SetState(Phase.Empty); Say("Отримано +2 Борошно!"); G.Gain("flour", 2); return; }
            if (!P.Take("grain", 3)) { Say("Потрібно 3 зерна (з полів пшениці, вівса, ячменю або люцерни)."); return; }
            P.GainXp(Skills.Crafting, 4);
            Begin(Seconds);
            Say("Зерно засипано, крила вітряка закрутилися!");
        }
    }

    public sealed class Loom : Build
    {
        public const float Seconds = 60;
        public Loom(GameModel g) : base(g) { }
        protected override string Title => "Кросна (ткацький верстат)";
        public override int Level => 2;
        public override (string, int)[] Cost => new[] { ("wood", 8), ("hemp", 2) };
        protected override void Done() => Say("Полотно на кроснах готове!");
        protected override string WorkPrompt => State switch
        {
            Phase.Ready => "[E] Забрати лляне полотно (2)",
            Phase.Working => $"Тчеться полотно... ще {Secs(Timer)} сек",
            _ => $"[E] Заправити 3 льону або конопель (льон: {Inv["flax"]}, коноплі: {Inv["hemp"]})",
        };

        protected override void Work()
        {
            if (State == Phase.Working) { Say($"Полотно ще тчеться: {Secs(Timer)} сек."); return; }
            if (State == Phase.Ready) { SetState(Phase.Empty); Say("Отримано +2 Лляне полотно!"); G.Gain("linen", 2); return; }
            if (!P.Take("flax", 3) && !P.Take("hemp", 3)) { Say("Потрібно 3 льону (росте в лісі) або 3 коноплі (з поля)."); return; }
            P.GainXp(Skills.Crafting, 4);
            Begin(Seconds);
            Say("Нитку заправлено, кросна застукали!");
        }
    }
}
