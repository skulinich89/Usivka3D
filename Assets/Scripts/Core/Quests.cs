using System;
using System.Collections.Generic;
using System.Linq;

namespace Sloboda.Core
{
    public sealed class Quest
    {
        public string Id, Title, Giver, Description, Target, RewardItem;
        public int Required, Count, Reward;
        public bool Accepted, Completed, TurnedIn;
        /// <summary>Buying the item counts too (dried pears cannot be picked in winter).</summary>
        public bool BuyCounts;
        /// <summary>Offered only once every other quest of the giver is turned in.</summary>
        public bool Finale;
        public bool IsNew;
    }

    public static class Npc
    {
        public const string Vivdia = "Баба Вівдя", Hrytsko = "Пастух Грицько", Omelko = "Лісник Омелько", Bohun = "Сотник Богун",
            Onufriy = "Панотець Онуфрій", Yarema = "Пан Ярема", Yaryna = "Фермерка Ярина", Taras = "Коваль Тарас";
    }

    public sealed class QuestLog
    {
        readonly GameEvents events;
        readonly List<Quest> all = new();
        readonly Dictionary<string, int> preview = new();

        public IReadOnlyList<Quest> All => all;
        public IEnumerable<Quest> Active => all.Where(q => q.Accepted && !q.TurnedIn);

        Quest Add(string id, string giver, string title, string description, string target, int required, int reward, string item = null)
        {
            var q = new Quest { Id = id, Giver = giver, Title = title, Description = description, Target = target, Required = required, Reward = reward, RewardItem = item };
            all.Add(q);
            return q;
        }

        public QuestLog(GameEvents events)
        {
            this.events = events;
            events.Progress += OnProgress;
            Add("vivdia_clean_coop", Npc.Vivdia, "1. Прибрати курник", "Прибери 3 купки посліду та пір'я біля курника [E].", "coop_cleaned", 3, 16, "kulesh");
            Add("vivdia_feed_millet", Npc.Vivdia, "2. Погодувати курей просом", "Насип проса в годівницю біля курника [E].", "chickens_fed", 1, 18);
            Add("vivdia_collect_eggs", Npc.Vivdia, "3. Зібрати свіжі яйця", "Збери 4 яйця у гніздах біля курника [E].", "egg", 4, 22);
            Add("vivdia_pluck_feathers", Npc.Vivdia, "4. Зарізати курку та обпатрати пір'я", "Заріж одну курку в загоні та обпатрай пір'я [E].", "feathers", 1, 30, "borscht");
            Add("shepherd_milk_cows", Npc.Hrytsko, "Подоїти корів на фермі", "Візьми у руку Відро (коліщатко миші) та подої 3 корів у загоні [E].", "cow_milked", 3, 28);
            Add("shepherd_hay_barn", Npc.Hrytsko, "Наповнити стодолу сіном", "Збери сіно з сушарок-оборогів [E] та поклади 4 оберемки у Стодолу [E].", "hay_stored", 4, 32);
            Add("shepherd_manure", Npc.Hrytsko, "Прибирання біля корів", "Збери 3 купки коров'ячого гною на фермі [E].", "manure", 3, 24);
            Add("forester_wood", Npc.Omelko, "Дрова з лісу (дуб, сосна, ялина, акація)", "Нарубай 4 оберемки дров у далекому лісі [E].", "wood", 4, 26);
            Add("forester_wolves", Npc.Omelko, "Захист від вовків", "Знищ 2 вовків у далекому лісі [E].", "wolf_hunted", 2, 40);
            Add("sotnyk_bandits", Npc.Bohun, "Зачистка від розбійників (Нагорода: Козацька шабля)", "Знешкодь 2 розбійників у лісі [E]. Нагорода: Козацька шабля гартована!", "bandit_defeated", 2, 45, "cossack_saber");
            Add("sotnyk_wolves_elite", Npc.Bohun, "Полювання на вовчу зграю (Нагорода: Дамаська шабля)", "Знищ 3 лісових вовків [E]. Нагорода: Дамаська шабля Сотника (Вищий ґатунок)!", "wolf_hunted", 3, 65, "hetman_saber");
            Add("sotnyk_fish", Npc.Bohun, "Юшка для козацької сотні", "Злови 3 рибини з причалу на річці [F або E].", "fish_caught", 3, 30);
            Add("priest_water", Npc.Onufriy, "Вода для освячення", "Принеси 3 відра води з криниці для храму.", "water_bucket", 3, 18);
            Add("priest_candles", Npc.Onufriy, "Воскові свічки", "Виліпи 4 свічки для служби.", "wax_candle", 4, 24);
            Add("lord_apples", Npc.Yarema, "Податок до панського столу", "Принеси 3 кошики яблук із саду.", "apple", 3, 40);

            // --- New in the Unity version ---
            void New(Quest q) => q.IsNew = true;
            New(Add("taras_wood", Npc.Taras, "Дрова для горна", "Горно холоне! Нарубай 6 оберемків дров [E].", "wood", 6, 26, "iron_scrap"));
            New(Add("taras_pelts", Npc.Taras, "Шкури на ковальські міхи", "Міхи прохудились. Здобудь 2 вовчі шкури в лісі.", "wolf_pelt", 2, 48, "leather_vest"));
            New(Add("yaryna_bread", Npc.Yaryna, "Хліб на ярмарок", "Збуди вітряк, змели зерно на борошно та спечи 3 хлібини у своїй печі.", "bread", 3, 42));
            New(Add("yaryna_honey", Npc.Yaryna, "Мед для медівників", "Постав вулики біля саду й принеси 2 глечики меду.", "honey", 2, 44, "poppy_bun"));
            New(Add("forester_foxes", Npc.Omelko, "Лисячі сліди", "Лисиці тягають курей із села. Здобудь 2 лисячі хутра.", "fox_pelt", 2, 52));
            New(Add("priest_linen", Npc.Onufriy, "Рушники до храму", "Витчи на кроснах 2 сувої лляного полотна.", "linen", 2, 40));
            New(Add("lord_hat", Npc.Yarema, "Панська шапка", "Пан без шапки — не пан! Поший мені хутряну шапку з 2 заячих шкурок і лисячого хутра.", "fur_hat", 1, 95));
            var camp = Add("sotnyk_camp", Npc.Bohun, "Розбійницький табір", "Далеко в лісі, за третім пагорбом, стоїть табір. Здолай отамана, козаче!", "ataman_defeated", 1, 150, "chainmail");
            camp.Finale = true;
            New(camp);
        }

        static Quest Berry(Season s)
        {
            var (name, item, qty, reward) = s switch
            {
                Season.Spring => ("яблука весняні", "apple", 3, 22),
                Season.Summer => ("малину садову", "raspberry", 3, 25),
                Season.Autumn => ("чорну смородину", "currant", 3, 28),
                _ => ("груші сушені", "pear", 2, 35),
            };
            bool winter = s == Season.Winter;
            return new Quest
            {
                Id = "shepherd_berries_" + s.ToString().ToLowerInvariant(), Title = $"Сезонний гостинець ({GameClock.NameOf(s)})", Giver = Npc.Hrytsko,
                Description = $"Збери {qty} кошиків плодів ({name}) у саду для пастуха." + (winter ? " Взимку їх можна купити у Ярини." : ""),
                Target = item, Required = qty, Reward = reward, BuyCounts = winter,
            };
        }

        List<Quest> Pool(string npc, Season season)
        {
            if (npc == Npc.Hrytsko)
            {
                var b = Berry(season);
                if (all.All(q => q.Id != b.Id)) all.Add(b);
            }
            var open = all.Where(q => q.Giver == npc && !q.TurnedIn).ToList();
            return open.Any(q => !q.Finale) ? open.Where(q => !q.Finale).ToList() : open;
        }

        /// <summary>The quest an NPC currently offers, its 1-based index and the pool size.</summary>
        public (Quest quest, int index, int total) Offer(string npc, Season season, int step = 0)
        {
            var pool = Pool(npc, season);
            if (pool.Count == 0) return (null, 0, 0);
            preview.TryGetValue(npc, out int i);
            preview[npc] = i = (i + step) % pool.Count;
            return (pool[i], i + 1, pool.Count);
        }

        public Quest Accept(string npc, Season season)
        {
            var q = Offer(npc, season).quest;
            if (q is { Accepted: false }) { q.Accepted = true; events.QuestsChanged(); }
            return q;
        }

        public Quest TurnIn(string npc)
        {
            var q = all.FirstOrDefault(x => x.Giver == npc && x.Accepted && x.Completed && !x.TurnedIn);
            if (q == null) return null;
            q.TurnedIn = true;
            events.QuestTurnedIn(q);
            events.QuestsChanged();
            return q;
        }

        public bool IsActive(string id) => all.Any(q => q.Id == id && q.Accepted && !q.TurnedIn);
        public void OnBought(string item) => Progress(item, true);
        void OnProgress(string key) => Progress(key, false);

        void Progress(string key, bool bought)
        {
            foreach (var q in Active.Where(q => !q.Completed && q.Target == key && (!bought || q.BuyCounts)).ToList())
            {
                if (++q.Count < q.Required) continue;
                q.Completed = true;
                events.Notify($"Завдання «{q.Title}» виконано! Поверніться до {q.Giver} [E], щоб здати.");
            }
            events.QuestsChanged();
        }
    }
}
