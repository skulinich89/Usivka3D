using System;
using System.Linq;

namespace Sloboda.Core
{
    public sealed class CropField : Interactable
    {
        public readonly string Crop, Title;
        public bool Ripe { get; private set; } = true;
        bool GivesGrain => Crop is "wheat" or "alfalfa" or "barley" or "oats";

        public CropField(GameModel g, string crop) : base(g)
        {
            Crop = crop;
            Title = crop switch
            {
                "alfalfa" => "Поле люцерни", "wheat" => "Поле пшениці", "oats" => "Поле вівса", "barley" => "Поле ячменю",
                "hemp" => "Поле конопель", "sunflower" => "Поле соняшнику", "poppy" => "Поле маку", _ => "Поле проса",
            };
        }

        void SetRipe(bool r) { Ripe = r; Changed(); }
        public override void OnSeason(Season s) => SetRipe(s != Season.Winter);

        public override string Prompt => !Ripe
            ? Inv["humus"] > 0 ? $"[E] Підживити поле перегноєм (у вас: {Inv["humus"]} перегн.) — відновити врожай: {Title}" : $"{Title} (скошено — внесіть перегній із гнійника або чекайте сезону)"
            : P.HoldingMower ? $"[E] Зібрати врожай косою/серпом: {Title}" : $"Візьміть у руку Косу або Серп (коліщатко миші), щоб зібрати: {Title}";

        public override void Interact()
        {
            if (!Ripe)
            {
                if (!P.Take("humus")) { Say("Врожай з цього поля вже зібрано. Внесіть перегній із гнійника на краю села!"); return; }
                SetRipe(true);
                P.GainXp(Skills.Farming, 12);
                Say($"Ви підживили {Title} перегноєм — врожай знову заколосився!");
                return;
            }
            if (!P.HoldingMower) { Say("Для збору врожаю візьміть у руку Косу або Серп коліщатком миші!"); return; }
            SetRipe(false);
            G.Events.Sound("mow");
            P.GainXp(Skills.Farming, 10);
            Say(GivesGrain ? $"Зібрано ({Title}): +2 культури, +2 Солома, +2 Зерно!" : $"Зібрано врожай ({Title}): +2 од.!");
            G.Gain(Crop, 2);
            if (!GivesGrain) return;
            G.Gain("straw", 2);
            G.Gain("grain", 2);
        }
    }

    public sealed class GrassPatch : Interactable
    {
        public const float RegrowGameSeconds = 30 * 60;
        public bool Cut { get; private set; }
        float timer;
        Season season = Season.Summer;
        public bool Visible => !Cut && season != Season.Winter;

        public GrassPatch(GameModel g) : base(g) { }

        public override void Tick(float dt, float gameDt)
        {
            if (!Cut || season == Season.Winter || (timer -= gameDt) > 0) return;
            Cut = false;
            Changed();
        }

        public override void OnSeason(Season s) { season = s; Cut = false; Changed(); }

        public override string Prompt => season == Season.Winter ? "Прибережна трава (взимку під снігом)"
            : Cut ? $"Трава скошена (відросте приблизно через {Secs(timer / 60)} ігр. хв)"
            : P.HoldingMower ? "[E] Накосити прибережної трави косою/серпом (для скирдування в сіно)" : "Візьміть у руку Косу або Серп, щоб накосити прибережної трави";

        public override void Interact()
        {
            if (season == Season.Winter) { Say("Взимку трава під снігом."); return; }
            if (Cut) { Say("Ця ділянка трави ще відростає."); return; }
            if (!P.HoldingMower) { Say("Візьміть у руку Косу або Серп коліщатком миші!"); return; }
            Cut = true;
            timer = RegrowGameSeconds;
            Changed();
            G.Events.Sound("mow");
            P.GainXp(Skills.Farming, 8);
            Say("Накошено +3 Свіжої трави! Через деякий час трава знову відросте.");
            G.Gain("grass", 3);
        }
    }

    /// <summary>Takes goods in, works for a while, gives goods back.</summary>
    public abstract class Workstation : Interactable
    {
        public enum Phase { Empty, Working, Ready }
        public Phase State { get; protected set; }
        public float Timer { get; protected set; }
        protected Workstation(GameModel g) : base(g) { }
        protected abstract void Done();

        protected void Begin(float seconds) { State = Phase.Working; Timer = seconds; Changed(); }
        protected void SetState(Phase p) { State = p; Changed(); }

        public override void Tick(float dt, float gameDt)
        {
            if (State != Phase.Working || (Timer -= dt) > 0) return;
            SetState(Phase.Ready);
            Done();
        }
    }

    public sealed class HayDryer : Workstation
    {
        public const float Seconds = 90;
        public HayDryer(GameModel g) : base(g) => State = Phase.Ready;
        protected override void Done() => Say("Трава у сушарці висохла і дозріла у жовте сіно!");

        public override string Prompt => State switch
        {
            Phase.Ready => "[E] Взяти оберемок сухого сіна зі скирди/сушарки",
            Phase.Working => $"Зелена трава сохне у сушарці... дозріє через {Secs(Timer)} сек",
            _ => $"[E] Завантажити свіжу траву у сушарку (90 сек до сіна | у вас трави: {Inv["grass"]})",
        };

        public override void Interact()
        {
            if (State == Phase.Ready)
            {
                SetState(Phase.Empty);
                G.Gain("hay");
                Say("Зібрано оберемок сухого сіна (+1 сіно)!");
            }
            else if (State == Phase.Working) Say($"Трава ще сохне: залишилось {Secs(Timer)} сек.");
            else if (P.Take("grass", 2))
            {
                Begin(Seconds);
                Say("Свіжу зелену траву завантажено! Через 90 сек вона стане жовтим сіном.");
            }
            else Say("Потрібно 2 оберемки свіжої трави з берега річки!");
        }
    }

    public sealed class HayBarn : Interactable
    {
        public const int Capacity = 5;
        public int Stored { get; private set; } = 1;
        public HayBarn(GameModel g) : base(g) { }
        public override string Prompt => $"[E] Покласти сіно у Стодолу ({Stored}/{Capacity}, у вас: {Inv["hay"]})";

        public override void Interact()
        {
            if (!P.Take("hay")) { Say("У вас немає сіна! Візьміть його з сушарок-оборогів [E]."); return; }
            Stored = Math.Min(Capacity, Stored + 1);
            Changed();
            P.GainXp(Skills.Herding, 4);
            Say($"Сіно складено у Стодолу! ({Stored}/{Capacity})");
            G.Events.Progress("hay_stored");
        }
    }

    public sealed class MilkBarrel : Workstation
    {
        public const float Seconds = 120;
        public MilkBarrel(GameModel g) : base(g) { }
        protected override void Done() => Say("Молоко в бочці заквасилося! Готові кисляк і сметана!");

        public override string Prompt => State switch
        {
            Phase.Empty => $"[E] Злити свіже молоко в бочку (у вас: {Inv["milk"]} глек.)",
            Phase.Working => $"Молоко в бочці заквашується... залишилось {Secs(Timer)} сек",
            _ => "[E] Забрати з бочки кисляк і сметану",
        };

        public override void Interact()
        {
            if (State == Phase.Working) { Say($"Заквашування триває: ще {Secs(Timer)} сек."); return; }
            if (State == Phase.Ready)
            {
                SetState(Phase.Empty);
                G.Gain("sour_milk");
                G.Gain("sour_cream");
                Say("Зібрано з бочки: +1 Кисляк та +1 Сметана!");
                return;
            }
            if (!P.Take("milk")) { Say("У вас немає свіжого молока! Подоїть корів із відром у руці."); return; }
            Begin(Seconds);
            Say("Молоко злито в бочку! Через 120 сек вийде кисляк і сметана.");
        }
    }

    public sealed class CheesePress : Workstation
    {
        public const float Seconds = 120;
        public CheesePress(GameModel g) : base(g) { }
        protected override void Done() => Say("Прес завершив роботу! Сир з коров'ячого молока готовий!");

        public override string Prompt => State switch
        {
            Phase.Empty => $"[E] Завантажити кисляк у дерев'яний прес (у вас: {Inv["sour_milk"]})",
            Phase.Working => $"Сир відтискається під пресом... залишилось {Secs(Timer)} сек",
            _ => "[E] Забрати готовий сир з коров'ячого молока",
        };

        public override void Interact()
        {
            if (State == Phase.Working) { Say($"Сир ще під пресом: залишилось {Secs(Timer)} сек."); return; }
            if (State == Phase.Ready)
            {
                SetState(Phase.Empty);
                G.Gain("cow_cheese");
                Say("Ви дістали з преса: +1 Сир з коров'ячого молока!");
                return;
            }
            if (!P.Take("sour_milk")) { Say("У вас немає кисляку! Спочатку злийте молоко в бочку поруч."); return; }
            Begin(Seconds);
            Say("Кисляк закладено в прес! Через 120 сек буде готовий сир.");
        }
    }

    public sealed class CompostPit : Interactable
    {
        public const float Seconds = 45;
        static readonly string[] organic = { "chicken_droppings", "manure", "spoiled_food" };
        public int Rotting { get; private set; }
        public int Ready { get; private set; } = 1;
        float timer;
        public CompostPit(GameModel g) : base(g) { }

        public override void Tick(float dt, float gameDt)
        {
            if (Rotting == 0 || (timer -= dt) > 0) return;
            Say($"У гнійнику визрів перегній (+{Rotting} Перегній)! Можна забрати на добриво.");
            Ready += Rotting;
            Rotting = 0;
            Changed();
        }

        int Carried => organic.Sum(k => Inv[k]);
        public override string Prompt => Ready > 0 ? $"[E] Забрати готовий Перегній-добриво ({Ready} од.) або скинути відходи (у вас: {Carried})"
            : Rotting > 0 ? $"Гнійник перепріває ({Rotting} од.)... перегній буде готовий через {Secs(timer)} сек"
            : $"[E] Скинути у гнійник курячий послід, коров'ячий гній чи зіпсовану їжу (у вас: {Carried})";

        public override void Interact()
        {
            if (Ready > 0)
            {
                int n = Ready;
                Ready = 0;
                Changed();
                G.Gain("humus", n);
                P.GainXp(Skills.Farming, 8 * n);
                Say($"Ви набрали з гнійника +{n} Перегній (родюче добриво для полів)!");
                return;
            }
            int dumped = Carried;
            if (dumped > 0)
            {
                foreach (var k in organic) P.Take(k, Inv[k]);
                Rotting += dumped;
                timer = Seconds;
                Changed();
                Say($"Скинуто у гнійник {dumped} од. органіки! Через 45 сек утвориться перегній.");
            }
            else if (Rotting > 0) Say($"Органіка перепріває у перегній: залишилось {Secs(timer)} сек.");
            else Say("У вас немає курячого посліду, коров'ячого гною чи зіпсованої їжі.");
        }
    }

    public sealed class Cow : Interactable
    {
        public const float MilkCooldown = 300;
        public const int MaxManure = 10;
        public float Cooldown { get; private set; }
        float manureTimer;
        public Cow(GameModel g) : base(g) => manureTimer = g.Range(18, 32);

        public override void Tick(float dt, float gameDt)
        {
            Cooldown = Math.Max(0, Cooldown - dt);
            if ((manureTimer -= dt) > 0) return;
            manureTimer = G.Range(35, 55);
            if (G.All<Manure>().Count() >= MaxManure) return;
            G.Events.Spawned(new Manure(G) { X = X + G.Range(-1.1f, 1.1f), Z = Z - 1.1f + G.Range(-.5f, .5f) });
        }

        public override string Prompt => Cooldown > 0 ? $"Корова відпочиває після доїння (можна подоїти через {(int)Cooldown} сек)"
            : P.Holding("bucket") ? "[E] Подоїти корову у відро" : "Візьміть у руку Відро (коліщатко миші), щоб подоїти корову";

        public override void Interact()
        {
            if (Cooldown > 0) { Say($"Цю корову вже подоїли! Зачекайте ще {(int)Cooldown} сек."); return; }
            if (!P.Holding("bucket")) { Say("Щоб подоїти корову, оберіть Відро дубове коване коліщатком миші!"); return; }
            Cooldown = MilkCooldown;
            // a skilled herder gets another jug every third level
            int jugs = 1 + (P.Level(Skills.Herding) - 1) / 3;
            G.Events.Sound("moo");
            G.Gain("milk", jugs);
            P.GainXp(Skills.Herding, 6);
            Say($"Ви подоїли корову (+{jugs} Свіже молоко)! Можна злити в бочку поруч.");
            G.Events.Progress("cow_milked");
        }
    }

    public sealed class Manure : Interactable
    {
        public Manure(GameModel g) : base(g) { }
        public override string Prompt => P.Holding("shovel") ? "[E] Зібрати коров'ячий гній лопатою" : "Візьміть у руку Лопату (коліщатко миші), щоб зібрати коров'ячий гній";
        public override void Interact()
        {
            if (!P.Holding("shovel")) { Say("Для збору коров'ячого гною оберіть Лопату коліщатком миші!"); return; }
            Remove();
            Say("Зібрано коров'ячий гній лопатою (+1 гній)!");
            G.Gain("manure");
        }
    }

    public sealed class CoopDirt : Interactable
    {
        public CoopDirt(GameModel g) : base(g) { }
        public override string Prompt => P.Holding("shovel") ? "[E] Прибрати послід у курнику лопатою" : "Візьміть у руку Лопату (коліщатко миші), щоб прибрати послід";
        public override void Interact()
        {
            if (!P.Holding("shovel")) { Say("Для прибирання посліду оберіть Лопату коліщатком миші!"); return; }
            Remove();
            Say("Курячий послід зібрано лопатою (+1 Курячий послід)!");
            G.Gain("chicken_droppings");
            G.Events.Progress("coop_cleaned");
        }
    }

    public sealed class CoopFeeder : Interactable
    {
        public bool Filled { get; private set; }
        public CoopFeeder(GameModel g) : base(g) { }
        public override string Prompt => Filled ? "У годівниці вже насипано золотого проса" : "[E] Насипати проса в годівницю для курей";
        public override void Interact()
        {
            if (Filled) { Say("Кури вже нагодовані просом!"); return; }
            Filled = true;
            Changed();
            P.GainXp(Skills.Herding, 4);
            Say("Ви насипали проса! Кури клюють зерно.");
            G.Events.Progress("chickens_fed");
        }

        /// <summary>The hens eat it up by the next day, so the quest can never be lost by feeding them early.</summary>
        float eaten;
        public override void Tick(float dt, float gameDt)
        {
            if (!Filled || (eaten += gameDt) < 86400) return;
            eaten = 0;
            Filled = false;
            Changed();
        }
    }

    /// <summary>Keeps the flock alive: if the birds and eggs run out, the village brings a new hen.</summary>
    public sealed class Coop : Interactable
    {
        public const int MaxBirds = 15, MaxEggs = 15, MaxDirt = 20;
        public const float RestockSeconds = 180;
        float timer = RestockSeconds;
        public Coop(GameModel g) : base(g) { }
        public override string Prompt => "Курник Баби Вівді";
        public override void Interact() { }

        public static int Birds(GameModel g) => g.All<Chicken>().Count() + g.All<Chick>().Count();

        public override void Tick(float dt, float gameDt)
        {
            if (Birds(G) >= 2 || G.All<Egg>().Any()) { timer = RestockSeconds; return; }
            if ((timer -= dt) > 0) return;
            timer = RestockSeconds;
            G.Events.Spawned(new Chicken(G) { X = X, Z = Z + 6 });
            Say("Баба Вівдя принесла до курника нову курку!");
        }
    }

    public sealed class Egg : Interactable
    {
        public const float HatchGameSeconds = 10 * 60;
        float age;
        public Egg(GameModel g) : base(g) { }
        public override string Prompt => $"[E] Зібрати куряче яйце (до вилуплення курчати: ~{Secs((HatchGameSeconds - age) / 60)} ігр. хв)";

        public override void Tick(float dt, float gameDt)
        {
            if ((age += gameDt) < HatchGameSeconds) return;
            Remove();
            if (Coop.Birds(G) >= Coop.MaxBirds) return;
            G.Events.Spawned(new Chick(G) { X = X, Z = Z });
            Say("Із незібраного яйця біля курника вилупилося курча!");
        }

        public override void Interact()
        {
            Remove();
            Say("Зібрано свіже яйце (+1 яйце)!");
            G.Gain("egg");
        }
    }

    public sealed class Chick : Interactable
    {
        float grow;
        public Chick(GameModel g) : base(g) => grow = g.Range(600, 900);
        public override string Prompt => $"Маленьке курча (стане дорослою куркою через ~{Secs(grow / 60)} ігр. хв)";
        public override void Interact() => Say($"Це ще маленьке курча! Виросте в курку через ~{Secs(grow / 60)} ігр. хв.");

        public override void Tick(float dt, float gameDt)
        {
            if ((grow -= gameDt) > 0) return;
            Remove();
            G.Events.Spawned(new Chicken(G) { X = X, Z = Z });
            Say("Курча виросло і стало дорослою куркою!");
        }
    }

    public sealed class Chicken : Interactable
    {
        float egg, dirt;
        public Chicken(GameModel g) : base(g) { ResetEgg(); ResetDirt(); }
        void ResetEgg() => egg = G.Range(50 * 60, 87.5f * 60);
        void ResetDirt() => dirt = G.Range(55 * 60, 95 * 60);
        public override string Prompt => "[E] Зарізати курку та обпатрати пір'я";

        public override void Tick(float dt, float gameDt)
        {
            if ((egg -= gameDt) <= 0)
            {
                ResetEgg();
                if (G.All<Egg>().Count() <= Coop.MaxEggs) G.Events.Spawned(new Egg(G) { X = X + G.Range(-.55f, .55f), Z = Z + G.Range(-.55f, .55f) });
            }
            if ((dirt -= gameDt) <= 0)
            {
                ResetDirt();
                if (G.All<CoopDirt>().Count() <= Coop.MaxDirt) G.Events.Spawned(new CoopDirt(G) { X = X + G.Range(-.65f, .65f), Z = Z + G.Range(-.65f, .65f) });
            }
        }

        public override void Interact()
        {
            Remove();
            G.Events.Sound("cluck");
            P.Add("chicken_meat");
            Say("Курку зарізано та обпатрано (+2 пір'я, +1 курятина)!");
            G.Gain("feathers", 2);
        }
    }
}
