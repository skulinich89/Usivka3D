using System.Collections.Generic;

namespace Sloboda.Core
{
    public enum Cat { Resource, Food, Gear, Weapon, Ammo }

    public sealed class ItemDef
    {
        public string Id, Name, Description;
        public Cat Category;
        public int Buy, Sell, Hp, Stamina, MaxHp, MaxStamina, Armor, Fishing, Hunting, Archery, Melee, Damage;
        public bool Ranged;
        public bool Edible => Category is Cat.Food or Cat.Resource && (Hp > 0 || Stamina > 0);
        /// <summary>Ammo is bought and sold in packs of five.</summary>
        public int Pack => Category == Cat.Ammo ? 5 : 1;
    }

    /// <summary>The item catalogue. Prices and stats are those of the original game; new items are at the end.</summary>
    public static class Items
    {
        static readonly Dictionary<string, ItemDef> all = new();
        public static IReadOnlyDictionary<string, ItemDef> All => all;
        public static ItemDef Get(string id) => id != null && all.TryGetValue(id, out var d) ? d : null;
        public static string Name(string id) => Get(id)?.Name ?? id;

        static void Add(string id, string name, Cat cat, int buy, int sell, string description, int hp = 0, int st = 0, int maxHp = 0, int maxSt = 0,
            int armor = 0, int fishing = 0, int hunting = 0, int archery = 0, int melee = 0, int damage = 0, bool ranged = false) => all.Add(id, new ItemDef
        {
            Id = id, Name = name, Category = cat, Buy = buy, Sell = sell, Description = description, Hp = hp, Stamina = st, MaxHp = maxHp, MaxStamina = maxSt,
            Armor = armor, Fishing = fishing, Hunting = hunting, Archery = archery, Melee = melee, Damage = damage, Ranged = ranged,
        });

        static Items()
        {
            Add("wood", "Дрова", Cat.Resource, 4, 2, "Рубана деревина.");
            Add("grass", "Свіжа трава", Cat.Resource, 3, 2, "Скошена трава біля річки (коса/серп).", st: 6);
            Add("alfalfa", "Люцерна", Cat.Resource, 5, 3, "Кормова люцерна з поля.");
            Add("straw", "Солома", Cat.Resource, 3, 2, "Суха солома зі збіжжя для худоби та покрівлі.");
            Add("grain", "Зерно добірне", Cat.Resource, 6, 4, "Обмолочене зерно для млина й господарства.");
            Add("hemp", "Коноплі", Cat.Resource, 7, 4, "Волокно конопель для мотузок і тканини.");
            Add("blackberry", "Ожина лісова", Cat.Food, 7, 4, "Солодка лісова ожина (+14 HP, +16 Стаміни).", hp: 14, st: 16);
            Add("mushrooms", "Лісові гриби", Cat.Food, 9, 5, "Ароматні гриби з лісу (+16 HP, +18 Стаміни).", hp: 16, st: 18);
            Add("st_johns_wort", "Звіробій", Cat.Food, 8, 5, "Цілюща трава звіробій (+20 HP, +14 Стаміни).", hp: 20, st: 14);
            Add("flax", "Льон", Cat.Resource, 9, 5, "Стебла льону для прядіння й полотна.");
            Add("hare_pelt", "Шкурка зайця", Cat.Resource, 14, 9, "М'яка заяча шкурка з полювання.");
            Add("fox_pelt", "Хутро лисиці", Cat.Resource, 28, 18, "Цінне руде лисяче хутро.");
            Add("sunflower", "Сонях", Cat.Resource, 6, 4, "Соняшникові квіти та насіння.", st: 10);
            Add("poppy", "Мак", Cat.Resource, 8, 5, "Сільський мак для випічки.", hp: 8);
            Add("iron_scrap", "Брухт заліза", Cat.Resource, 6, 3, "Шматок металу для крафту інструментів.");
            Add("hay", "Сухе сіно", Cat.Resource, 5, 3, "Сіно для худоби.");
            Add("manure", "Коров'ячий гній", Cat.Resource, 4, 2, "Коров'ячий гній для гнійника або поля.");
            Add("chicken_droppings", "Курячий послід", Cat.Resource, 4, 2, "Курячий послід із курника для гнійника.");
            Add("spoiled_food", "Зіпсована їжа", Cat.Resource, 1, 1, "Зіпсовані харчі — можна викинути у гнійник на перегній.");
            Add("humus", "Перегній (добриво)", Cat.Resource, 10, 6, "Перепрілий родючий перегній із гнійника. Підживлює поля!");
            Add("water_bucket", "Відро з водою", Cat.Resource, 6, 3, "Відро чистої криничної води з журавля.", st: 15);
            Add("feathers", "Куряче пір'я", Cat.Resource, 6, 4, "Ощипане пір'я.");
            Add("wax", "Бджолиний віск", Cat.Resource, 8, 5, "Віск для свічок.");
            Add("linen", "Лляне полотно", Cat.Resource, 14, 9, "Домоткане полотно.");
            Add("wolf_pelt", "Шкура вовка", Cat.Resource, 24, 15, "Мисливський трофей.");
            Add("wheat", "Сніп пшениці", Cat.Resource, 5, 3, "Добірна пшениця з поля.");
            Add("millet", "Зерно проса", Cat.Resource, 5, 3, "Золоте просо.");
            Add("barley", "Сніп ячменю", Cat.Resource, 5, 3, "Ячмінь на крупу й солод.");
            Add("oats", "Сніп вівса", Cat.Resource, 5, 3, "Овес для коней та каші.");
            Add("fish", "Свіжа риба", Cat.Resource, 12, 8, "Річковий улов.", hp: 14, st: 12);
            Add("apple", "Яблука", Cat.Food, 4, 2, "+10 HP, +12 Стаміни.", hp: 10, st: 12);
            Add("pear", "Груші", Cat.Food, 5, 3, "+12 HP, +14 Стаміни.", hp: 12, st: 14);
            Add("plum", "Сливи", Cat.Food, 4, 2, "+10 HP, +12 Стаміни.", hp: 10, st: 12);
            Add("cherry", "Вишні", Cat.Food, 4, 2, "+10 HP, +12 Стаміни.", hp: 10, st: 12);
            Add("raspberry", "Малина", Cat.Food, 6, 3, "+14 HP, +16 Стаміни.", hp: 14, st: 16);
            Add("currant", "Чорна смородина", Cat.Food, 6, 3, "+14 HP, +16 Стаміни.", hp: 14, st: 16);
            Add("redcurrant", "Червона порічка", Cat.Food, 5, 3, "+12 HP, +14 Стаміни.", hp: 12, st: 14);
            Add("milk", "Молоко свіже", Cat.Food, 8, 5, "+18 HP, +24 Стаміни.", hp: 18, st: 24);
            Add("sour_milk", "Кисляк", Cat.Food, 10, 6, "Заквашене молоко (+22 HP, +28 Стаміни). Можна закласти у прес для сиру!", hp: 22, st: 28);
            Add("sour_cream", "Сметана домашня", Cat.Food, 15, 10, "Густа сметана (+28 HP, +36 Стаміни).", hp: 28, st: 36);
            Add("cow_cheese", "Сир з коров'ячого молока", Cat.Food, 24, 16, "Витриманий пресований сир (+42 HP, +48 Стаміни).", hp: 42, st: 48);
            Add("cheese", "Сир домашній", Cat.Food, 14, 9, "+30 HP, +35 Стаміни.", hp: 30, st: 35);
            Add("beef", "Яловичина печена", Cat.Food, 22, 14, "+48 HP, +52 Стаміни.", hp: 48, st: 52);
            Add("chicken_meat", "Курятина смажена", Cat.Food, 18, 11, "+38 HP, +42 Стаміни.", hp: 38, st: 42);
            Add("egg", "Яйця", Cat.Food, 6, 4, "+14 HP, +16 Стаміни.", hp: 14, st: 16);
            Add("omelet", "Омлет із сиром", Cat.Food, 16, 10, "+34 HP, +40 Стаміни.", hp: 34, st: 40);
            Add("bread", "Хліб житній", Cat.Food, 10, 6, "+24 HP, +32 Стаміни.", hp: 24, st: 32);
            Add("honey", "Мед липовий", Cat.Food, 18, 11, "+36 HP, +48 Стаміни.", hp: 36, st: 48);
            Add("fried_egg", "Яєчня на салі", Cat.Food, 14, 9, "Смажена у печі яєчня: +26 HP, +30 Стаміни.", hp: 26, st: 30);
            Add("baked_fish", "Печена риба", Cat.Food, 18, 12, "Запечена в печі риба: +32 HP, +36 Стаміни.", hp: 32, st: 36);
            Add("poppy_bun", "Маковий корж", Cat.Food, 16, 10, "Ароматний корж з маком: +28 HP, +38 Стаміни.", hp: 28, st: 38);
            Add("kulesh", "Козацький куліш", Cat.Food, 26, 16, "+55 HP, +65 Стаміни.", hp: 55, st: 65);
            Add("borscht", "Гетьманський борщ", Cat.Food, 34, 22, "+75 HP, +85 Стаміни.", hp: 75, st: 85);
            Add("scythe", "Коса кована", Cat.Gear, 24, 14, "Коса для косіння трави, пшениці, вівса, ячменю, конопель, соняху та маку.", maxSt: 15);
            Add("sickle", "Серп жнивний", Cat.Gear, 18, 10, "Серп для збору трави, пшениці, вівса, ячменю, конопель, соняху та маку.", maxSt: 10);
            Add("fishing_rod", "Вудка ковальська", Cat.Gear, 22, 12, "+3 Навик риболовлі (значно полегшує вилов риби!).", fishing: 3);
            Add("shovel", "Лопата кована", Cat.Gear, 16, 9, "+15 Макс. Стаміни, інструмент для копання.", maxSt: 15);
            Add("axe", "Сокира дроворуба", Cat.Gear, 20, 11, "+1 Володіння зброєю, +1 Полювання.", hunting: 1, melee: 1);
            Add("bucket", "Відро дубове коване", Cat.Gear, 12, 7, "+10 Макс. Стаміни. Візьміть у руки (коліщатко або клік), щоб доїти корів!", maxSt: 10);
            Add("leather_vest", "Шкіряний нагрудник", Cat.Gear, 35, 20, "+25 Макс. HP, +6 Броні, +1 Полювання.", maxHp: 25, armor: 6, hunting: 1);
            Add("chainmail", "Кована кольчуга", Cat.Gear, 75, 45, "+45 Макс. HP, +15 Броні, +2 Володіння зброєю.", maxHp: 45, armor: 15, melee: 2);
            Add("cossack_boots", "Сап'янові чоботи", Cat.Gear, 30, 18, "+35 Макс. Стаміни, +1 Полювання.", maxSt: 35, hunting: 1);
            Add("hunter_quiver", "Мисливський приціл", Cat.Gear, 32, 18, "+2 Полювання, +2 Стрільба.", hunting: 2, archery: 2);
            Add("bullets", "Свинцеві кулі (5 шт.)", Cat.Ammo, 8, 4, "Набої для кремінного пістоля.");
            Add("gunpowder", "Мішечок пороху (5 зарядів)", Cat.Ammo, 9, 5, "Чорний порох для пострілів.");
            Add("knife", "Ніж кований", Cat.Weapon, 14, 8, "Гострий ніж коваля (Урон: 16).", damage: 16);
            Add("sword", "Меч козацький", Cat.Weapon, 55, 32, "Важкий бойовий меч (Урон: 34, +2 Володіння зброєю).", melee: 2, damage: 34);
            Add("pistol", "Кремінний пістоль", Cat.Weapon, 70, 42, "Вогнепальний пістоль (Урон: 52, стріляє здалеку при наявності куль і пороху!).", archery: 3, damage: 52, ranged: true);
            Add("cossack_saber", "Шабля гартована Сотника", Cat.Weapon, 95, 55, "Нагорода Сотника: Урон 44, +3 Володіння зброєю.", melee: 3, damage: 44);
            Add("hetman_saber", "Дамаська шабля (Вищий ґатунок)", Cat.Weapon, 160, 95, "Найвища нагорода Сотника: Урон 62, +4 Володіння зброєю!", archery: 1, melee: 4, damage: 62);

            // --- New in the Unity version ---
            Add("wax_candle", "Воскова свічка", Cat.Resource, 5, 2, "Свічка з бджолиного воску для церкви.");
            Add("flour", "Борошно", Cat.Resource, 9, 5, "Свіже борошно з вітряка. Спечіть із нього хліб у печі.");
            Add("fur_hat", "Хутряна шапка", Cat.Gear, 60, 36, "+15 Макс. HP, +4 Броні. Тепла козацька шапка.", maxHp: 15, armor: 4);
            Add("fur_coat", "Козацький кожух", Cat.Gear, 130, 80, "+30 Макс. HP, +15 Макс. Стаміни, +10 Броні.", maxHp: 30, maxSt: 15, armor: 10);
        }
    }
}
