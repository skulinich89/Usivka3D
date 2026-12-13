using System;
using System.Collections.Generic;
using System.Linq;
using Sloboda.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Sloboda.Game
{
    /// <summary>All of the interface, built in code and styled by Assets/UI/Sloboda.uss.</summary>
    public sealed class Hud : MonoBehaviour
    {
        enum Screen { None, Pause, Inventory, Trade, Craft, Cook, Chest, Granary }

        public UIDocument doc;
        public string[] iconIds;
        public Texture2D[] icons;

        readonly Dictionary<string, Texture2D> icon = new();
        readonly List<(Label label, float until)> toasts = new();
        readonly Dictionary<ThingView, VisualElement> tags = new();
        VisualElement root, hpFill, stFill, questBox, hotbar, dialogue, fishing, zone, fishDot, progress, card, hurt, fade, menu, toastBox, tagLayer, ghost;
        Label status, hpText, stText, prompt, slotName, dTitle, dBody, dKeys, fTitle;
        ScrollView[] scrolls = Array.Empty<ScrollView>();
        Screen screen;
        MarketStall stall;
        bool skillsTab;
        int questScroll;
        float cardLeft, hurtLevel, fadeLevel;
        (string id, bool fromBag, Vector2 start)? drag;

        GameRoot R => GameRoot.I;
        GameModel G => R.Model;
        Player P => G.Player;

        public bool MenuOpen => screen != Screen.None;

        // ------------------------------------------------------------------ building blocks

        static VisualElement El(VisualElement parent, string cls)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            parent?.Add(e);
            return e;
        }

        static Label Txt(VisualElement parent, string cls, string text = "")
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = true };
            foreach (var c in cls.Split(' ')) l.AddToClassList(c);
            parent?.Add(l);
            return l;
        }

        static Button Btn(VisualElement parent, string cls, string text, Action click)
        {
            var b = new Button(click) { text = text, focusable = false };
            foreach (var c in cls.Split(' ')) b.AddToClassList(c);
            parent?.Add(b);
            return b;
        }

        VisualElement Icon(VisualElement parent, string id, string cls = "icon")
        {
            var e = El(parent, cls);
            if (id != null && icon.TryGetValue(id, out var t)) e.style.backgroundImage = t;
            return e;
        }

        void Start()
        {
            for (int i = 0; i < iconIds.Length; i++) icon[iconIds[i]] = icons[i];
            root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;

            hurt = El(root, "hurt");
            tagLayer = El(root, "fill");
            El(root, "crosshair");

            var plate = El(root, "plate");
            status = Txt(plate, "status");
            (hpFill, hpText) = Bar(plate, "hp");
            (stFill, stText) = Bar(plate, "st");

            questBox = El(root, "quests");
            Txt(root, "keys", "[Tab] Інвентар · [K] Крафт · [Коліщатко] Слот · [ЛКМ] Удар / Їжа · [E] Дія · [F] Рибалка · [Esc] Меню");

            toastBox = El(root, "toasts");
            prompt = Txt(El(root, "promptrow"), "prompt");
            var bottom = El(root, "bottom");
            slotName = Txt(bottom, "slotname");
            hotbar = El(bottom, "hotbar");

            dialogue = El(root, "dialogue hidden");
            dTitle = Txt(dialogue, "d-title");
            dBody = Txt(dialogue, "d-body");
            dKeys = Txt(dialogue, "d-keys");

            fishing = El(root, "fishing hidden");
            fTitle = Txt(fishing, "f-title");
            var water = El(fishing, "f-water");
            zone = El(water, "f-zone");
            fishDot = El(water, "f-fish");
            progress = El(El(fishing, "f-track"), "f-progress");
            Txt(fishing, "f-hint", "Затисніть [Пробіл] або [ЛКМ], щоб тягнути праворуч, відпустіть — ліворуч · [Esc] Скасувати");

            card = El(root, "card hidden");
            menu = El(root, "menu hidden");
            menu.pickingMode = PickingMode.Position;
            ghost = El(root, "ghost hidden");
            fade = El(root, "fade");

            var e = G.Events;
            e.Notify += Toast;
            e.InventoryChanged += () => { DrawHotbar(); if (MenuOpen && screen != Screen.Pause) Draw(); };
            e.QuestsChanged += DrawQuests;
            e.TradeOpened += s => { stall = s; Open(Screen.Trade); };
            e.MenuOpened += m => Open(m switch { Menu.Chest => Screen.Chest, Menu.Cooking => Screen.Cook, _ => Screen.Granary });
            e.FishCaught += ShowCatch;
            e.PlayerHurt += () => hurtLevel = 1;
            e.Slept += () => fadeLevel = 1.6f;
            e.PlayerDied += () => fadeLevel = 1.4f;
            G.Dialogue.Changed += DrawDialogue;
            menu.RegisterCallback<PointerUpEvent>(EndDrag);
            menu.RegisterCallback<PointerMoveEvent>(v => { if (drag != null) { ghost.style.left = v.position.x + 8; ghost.style.top = v.position.y + 8; } });
            DrawHotbar();
            DrawQuests();
        }

        static (VisualElement, Label) Bar(VisualElement parent, string cls)
        {
            var b = El(parent, "bar");
            return (El(b, "barfill " + cls), Txt(b, "bartext"));
        }

        // ------------------------------------------------------------------ keys

        /// <summary>Handle menu and dialogue keys. Returns true when the game should not also see them.</summary>
        public bool HandleKeys(Keyboard k, Mouse m)
        {
            if (k.f11Key.wasPressedThisFrame || k.enterKey.wasPressedThisFrame && k.altKey.isPressed) { Fullscreen(); return true; }
            if (k.escapeKey.wasPressedThisFrame)
            {
                if (G.Fishing != null) G.CancelFishing();
                else if (MenuOpen) Open(Screen.None);
                else if (G.Dialogue.With != null) G.Dialogue.Close();
                else Open(Screen.Pause);
                return true;
            }
            if (G.Fishing != null) return false;
            if (k.tabKey.wasPressedThisFrame && !k.altKey.isPressed && screen is Screen.None or Screen.Inventory) { Toggle(Screen.Inventory); return true; }
            if (k.kKey.wasPressedThisFrame && screen is Screen.None or Screen.Craft) { if (k.kKey.wasPressedThisFrame) { Toggle(Screen.Craft); return true; } }
            if (MenuOpen)
            {
                if (k.qKey.wasPressedThisFrame && screen != Screen.Pause) Open(Screen.None);
                return true;
            }
            float wheel = m.scroll.ReadValue().y;
            if (wheel != 0)
            {
                int d = wheel > 0 ? -1 : 1;
                if (k.altKey.isPressed || k.ctrlKey.isPressed) { questScroll += d; DrawQuests(); }
                else P.Scroll(d);
            }
            if (G.Dialogue.With == null) return false;
            if (k.digit1Key.wasPressedThisFrame) G.Dialogue.Accept();
            else if (k.digit2Key.wasPressedThisFrame) G.Dialogue.Next();
            else if (k.digit3Key.wasPressedThisFrame) G.Dialogue.Trade();
            else if (k.qKey.wasPressedThisFrame) G.Dialogue.Close();
            return false;
        }

        void Toggle(Screen s) => Open(screen == s ? Screen.None : s);

        void Open(Screen s)
        {
            screen = s;
            if (s != Screen.None) G.Dialogue.Close();
            EnableClass(menu, "hidden", s == Screen.None);
            scrolls = Array.Empty<ScrollView>();
            Draw();
        }

        /// <summary>For automated screenshots.</summary>
        public void OpenByName(string s) => Open(Enum.Parse<Screen>(s));

        static void EnableClass(VisualElement e, string c, bool on) => e.EnableInClassList(c, on);

        static void Fullscreen()
        {
            bool full = UnityEngine.Screen.fullScreen;
            var r = UnityEngine.Screen.currentResolution;
            if (full) UnityEngine.Screen.SetResolution(1280, 720, false);
            else UnityEngine.Screen.SetResolution(r.width, r.height, true);
        }

        // ------------------------------------------------------------------ always-on parts

        void Update()
        {
            float dt = Time.unscaledDeltaTime, h = G.Clock.Hour;
            status.text = $"{GameClock.NameOf(G.Clock.Season)}, {(int)h:00}:{(int)(h % 1 * 60):00} · <color=#ffd75f>{P.Talers} талярів</color>\n<size=80%>{WeatherName(G.Weather.Kind)} · Ярмарок {(G.Clock.IsFairOpen ? "відчинено" : "зачинено")} · Броня {P.Armor} · Урон {P.AttackDamage}</size>";
            Set(hpFill, hpText, P.Hp, P.MaxHp);
            Set(stFill, stText, P.Stamina, P.MaxStamina);
            prompt.text = MenuOpen || G.Fishing != null || G.Dialogue.With != null ? "" : R.player.Prompt;
            EnableClass(prompt, "hidden", prompt.text == "");

            hurtLevel = Mathf.MoveTowards(hurtLevel, P.Hp < P.MaxHp * .25f ? .35f : 0, dt * 1.6f);
            hurt.style.opacity = hurtLevel;
            fadeLevel = Mathf.MoveTowards(fadeLevel, 0, dt * .9f);
            fade.style.opacity = Mathf.Clamp01(fadeLevel);

            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                float left = toasts[i].until - Time.unscaledTime;
                toasts[i].label.style.opacity = Mathf.Clamp01(left * 2);
                if (left > 0) continue;
                toasts[i].label.RemoveFromHierarchy();
                toasts.RemoveAt(i);
            }
            if (cardLeft > 0 && (cardLeft -= dt) <= 0) EnableClass(card, "hidden", true);
            DrawFishing();
            DrawTags();
        }

        static string WeatherName(WeatherKind k) => k switch
        {
            WeatherKind.Rain => "Дощ", WeatherKind.Snow => "Снігопад", WeatherKind.Fog => "Туман", WeatherKind.Cloudy => "Хмарно", _ => "Ясно",
        };

        static void Set(VisualElement fill, Label text, float v, float max)
        {
            fill.style.width = Length.Percent(Mathf.Clamp01(v / max) * 100);
            text.text = $"{(int)v} / {max}";
        }

        void Toast(string s)
        {
            if (toastBox == null) return;
            var l = Txt(toastBox, "toast", s);
            toasts.Add((l, Time.unscaledTime + 4.2f));
            if (toasts.Count <= 4) return;
            toasts[0].label.RemoveFromHierarchy();
            toasts.RemoveAt(0);
        }

        void DrawHotbar()
        {
            hotbar.Clear();
            var ids = P.Inventory.Ids;
            const int show = 9;
            int first = Mathf.Clamp(P.Slot - show / 2, 0, Mathf.Max(0, ids.Count - show));
            for (int i = first; i < Mathf.Min(first + show, ids.Count); i++)
            {
                var s = El(hotbar, i == P.Slot ? "slot selected" : "slot");
                Icon(s, ids[i]);
                int n = P.Inventory[ids[i]];
                if (n > 1) Txt(s, "count", n.ToString());
                if (P.Weapon == ids[i]) El(s, "armed");
            }
            var item = Items.Get(P.Selected);
            if (item == null) { slotName.text = "Порожньо"; return; }
            slotName.text = item.Name + (item.Category == Cat.Weapon ? $"  (урон {P.AttackDamage})" : item.Edible ? $"  (+{item.Hp} HP, +{item.Stamina} стаміни)" : "");
        }

        void DrawQuests()
        {
            questBox.Clear();
            var qs = G.Quests.Active.ToList();
            questScroll = Mathf.Clamp(questScroll, 0, Mathf.Max(0, qs.Count - 4));
            Txt(questBox, "q-head", qs.Count > 4 ? $"Завдання ({questScroll + 1}–{questScroll + 4} із {qs.Count}, Alt+коліщатко)" : "Завдання");
            if (qs.Count == 0) Txt(questBox, "q-line dim", "Поговоріть із селянами [E]");
            foreach (var q in qs.Skip(questScroll).Take(4))
                Txt(questBox, "q-line", q.Completed ? $"<color=#a8e08a>{q.Title} — готово, здайте: {q.Giver}</color>" : $"{q.Title} <color=#ffd75f>{q.Count}/{q.Required}</color>\n<size=85%><color=#c9bda0>{q.Giver}, +{q.Reward} тал.</color></size>");
        }

        void DrawDialogue()
        {
            var d = G.Dialogue;
            EnableClass(dialogue, "hidden", d.With == null);
            EnableClass(hotbar.parent, "hidden", d.With != null);
            if (d.With == null) return;
            dTitle.text = d.Title;
            dBody.text = d.Body;
            dKeys.text = (d.HasOffer ? "[1] Взяти квест  ·  [2] Інший квест  ·  " : "") + (d.Stall != null ? "[3] Торгувати  ·  " : "") + "[Q] Закрити";
        }

        void DrawFishing()
        {
            var f = G.Fishing;
            EnableClass(fishing, "hidden", f == null);
            if (f == null) return;
            fTitle.text = $"На гачку: {f.Species.Name} · Рідкість {f.Species.Rarity}/5 · Навик {f.Skill}";
            zone.style.width = Length.Percent(f.ZoneWidth * 100);
            zone.style.left = Length.Percent((f.ZonePos - f.ZoneWidth / 2) * 100);
            fishDot.style.left = Length.Percent(f.FishPos * 100);
            progress.style.width = Length.Percent(f.Progress * 100);
        }

        void ShowCatch(CaughtFish c)
        {
            card.Clear();
            card.Add(new FishPicture(c.Species));
            Txt(card, "card-title", $"Улов: {c.Species.Name}!");
            Txt(card, "card-text", $"Вага {c.Kg:0.00} кг · Ціна {c.Price} талярів");
            EnableClass(card, "hidden", false);
            cardLeft = 4.5f;
        }

        // names over heads and health bars over beasts
        void DrawTags()
        {
            var cam = R.player.cam;
            foreach (var v in views ??= FindObjectsByType<ThingView>().Where(t => t is VillagerView or BeastView).ToArray())
            {
                var beast = v as BeastView;
                var at = v.transform.position + Vector3.up * (v is VillagerView ? 2.25f : beast.kind switch { BeastKind.Hare => .8f, BeastKind.Fox => 1.2f, BeastKind.Wolf => 1.5f, _ => 2.3f });
                var vp = cam.WorldToViewportPoint(at);
                float max = v is VillagerView ? 14 : 18;
                bool on = !MenuOpen && vp.z > .5f && vp.z < max && vp.x is > -.1f and < 1.1f && vp.y is > 0 and < 1.1f && (beast ? beast.Alive : !((VillagerView)v).Hidden);
                if (!tags.TryGetValue(v, out var tag))
                {
                    if (!on) continue;
                    tag = tags[v] = El(tagLayer, "tag");
                    Txt(tag, "tag-name", v.Thing is Villager p ? $"{p.Name}\n<size=80%>{p.Role}</size>" : ((Beast)v.Thing).Name);
                    if (beast) El(El(tag, "tag-bar"), "tag-fill");
                }
                EnableClass(tag, "hidden", !on);
                if (!on) continue;
                var pos = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, at, cam);
                tag.style.left = pos.x;
                tag.style.top = pos.y;
                tag.style.opacity = Mathf.Clamp01((max - vp.z) / 4);
                if (beast) tag.Q(className: "tag-fill").style.width = Length.Percent(100f * beast.Beast.Hp / beast.Beast.MaxHp);
            }
        }
        ThingView[] views;

        // ------------------------------------------------------------------ menus

        void Draw()
        {
            var keep = scrolls.Select(s => s.scrollOffset).ToArray();
            menu.Clear();
            switch (screen)
            {
                case Screen.None: return;
                case Screen.Pause: DrawPause(); break;
                case Screen.Inventory: DrawInventory(); break;
                case Screen.Trade: DrawTrade(); break;
                case Screen.Craft: DrawRecipes("Крафт", Recipes.Crafting, "Скрафтити"); break;
                case Screen.Cook: DrawRecipes("Піч у хаті", Recipes.Cooking, "Зготувати"); break;
                case Screen.Chest: DrawStorage("Скриня", P.Chest, false); break;
                case Screen.Granary: DrawStorage("Комора", G.Granary, true); break;
            }
            scrolls = menu.Query<ScrollView>().ToList().ToArray();
            for (int i = 0; i < Mathf.Min(keep.Length, scrolls.Length); i++)
            {
                var (s, o) = (scrolls[i], keep[i]);
                s.schedule.Execute(() => s.scrollOffset = o);
            }
        }

        VisualElement Panel(string title, string cls = "")
        {
            var p = El(menu, "panel");
            if (cls != "") p.AddToClassList(cls);
            var head = El(p, "p-head");
            Txt(head, "p-title", title);
            Btn(head, "close", "✕", () => Open(Screen.None));
            return p;
        }

        static ScrollView List(VisualElement parent)
        {
            var s = new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            s.mouseWheelScrollSize = 220;
            s.AddToClassList("list");
            parent.Add(s);
            return s;
        }

        VisualElement Column(VisualElement row, string title)
        {
            var c = El(row, "column");
            Txt(c, "c-title", title);
            return List(c);
        }

        Button Row(VisualElement list, string id, string name, string right, Action click, string cls = "")
        {
            var b = Btn(list, "row", "", click);
            if (cls != "") b.AddToClassList(cls);
            Icon(b, id);
            Txt(b, "r-name", name);
            Txt(b, "r-right", right);
            return b;
        }

        void DrawInventory()
        {
            var p = Panel("Інвентар козака");
            var tabs = El(p, "tabs");
            Btn(tabs, skillsTab ? "tab" : "tab on", "Речі", () => { skillsTab = false; Draw(); });
            Btn(tabs, skillsTab ? "tab on" : "tab", "Навички", () => { skillsTab = true; Draw(); });
            Txt(p, "stats", $"HP {(int)P.Hp}/{P.MaxHp} · Стаміна {(int)P.Stamina}/{P.MaxStamina} · Броня {P.Armor} · Урон {P.AttackDamage} · Таляри {P.Talers}");
            var list = List(p);
            if (skillsTab)
            {
                foreach (var (id, name) in Skills.All)
                {
                    var r = El(list, "skill");
                    Txt(r, "s-name", name);
                    Txt(r, "s-level", $"Рівень {P.Level(id)}");
                    var bar = El(r, "s-bar");
                    El(bar, "s-fill").style.width = Length.Percent(P.Xp(id) % Skills.XpPerLevel / Skills.XpPerLevel * 100);
                    Txt(r, "s-xp", $"{(int)(P.Xp(id) % Skills.XpPerLevel)}/25");
                }
                return;
            }
            var grid = El(list, "grid");
            foreach (var id in P.Inventory.Ids)
            {
                var i = Items.Get(id);
                string act = i.Edible ? $"З'їсти: +{i.Hp} HP, +{i.Stamina} ст." : i.Category == Cat.Weapon ? P.Weapon == id ? "В руках" : "Взяти в руки"
                    : i.Category == Cat.Gear ? P.Gear.Contains(id) ? "Одягнено" : "Одягнути" : "Ресурс";
                var b = Btn(grid, P.Weapon == id || P.Gear.Contains(id) ? "cell worn" : "cell", "", () => G.Events.Notify(P.UseOrEquip(id)));
                Icon(b, id, "icon big");
                var t = El(b, "cell-text");
                Txt(t, "cell-name", $"{i.Name} ×{P.Inventory[id]}");
                Txt(t, "cell-act", act);
                Txt(t, "cell-desc", i.Description);
            }
        }

        void DrawTrade()
        {
            var p = Panel($"{stall.Title}");
            Txt(p, "stats", $"Ваші таляри: {P.Talers} · Товарів у ятці: {stall.Stock.Values.Sum()} · Торгівля: рівень {P.Level(Skills.Trading)}");
            var row = El(p, "columns");
            var buy = Column(row, "Купити у ятці");
            foreach (var (id, n) in stall.Stock.Where(s => s.Value > 0))
            {
                var i = Items.Get(id);
                int price = G.BuyPrice(i);
                Row(buy, id, $"{i.Name}<size=80%> залишилось {n}</size>", $"{price} тал.", () => { stall.Buy(id); Draw(); }, price > P.Talers ? "poor" : "");
            }
            var sell = Column(row, "Продати з інвентарю");
            foreach (var id in stall.Sellable.ToList())
            {
                var i = Items.Get(id);
                Row(sell, id, $"{i.Name}<size=80%> ×{P.Inventory[id]}</size>", $"+{G.SellPrice(i)} тал.", () => { stall.Sell(id); Draw(); }, "sell");
            }
        }

        void DrawRecipes(string title, Recipe[] recipes, string verb)
        {
            var p = Panel(title);
            var list = List(p);
            foreach (var r in recipes)
            {
                bool can = P.Can(r);
                string cost = string.Join(", ", r.Cost.Select(c => $"<color={(P.Inventory[c.id] >= c.qty ? "#2f5c22" : "#a02c20")}>{Items.Name(c.id)} {P.Inventory[c.id]}/{c.qty}</color>"));
                Row(list, r.Result, $"{Items.Name(r.Result)}{(r.Qty > 1 ? $" ×{r.Qty}" : "")}\n<size=80%>{cost}</size>", can ? verb : "", () => { P.Make(r); Draw(); }, can ? "tall" : "tall poor");
            }
        }

        void DrawStorage(string title, Bag bag, bool granary)
        {
            var p = Panel(title);
            var tools = El(p, "tabs");
            Txt(tools, "stats", "Клік або перетягування — 1 шт., Shift+клік — усе.");
            if (granary) Btn(tools, "tab on", "Здати всі ресурси", () => { Granary.DepositAll(G); Draw(); });
            var row = El(p, "columns");
            var mine = Column(row, "У вас");
            foreach (var id in P.Inventory.Ids.Where(id => !granary || Granary.Keys.Contains(id)).ToList()) Dragable(Row(mine, id, Items.Name(id), $"×{P.Inventory[id]}", null), id, false);
            var theirs = Column(row, title);
            foreach (var id in bag.Ids.ToList()) Dragable(Row(theirs, id, Items.Name(id), $"×{bag[id]}", null, "sell"), id, true);
        }

        void Dragable(VisualElement row, string id, bool fromBag) => row.RegisterCallback<PointerDownEvent>(e =>
        {
            drag = (id, fromBag, e.position);
            ghost.Clear();
            Icon(ghost, id);
            ghost.style.left = e.position.x + 8;
            ghost.style.top = e.position.y + 8;
            EnableClass(ghost, "hidden", false);
        }, TrickleDown.TrickleDown);

        void EndDrag(PointerUpEvent e)
        {
            if (drag is not { } d) return;
            drag = null;
            EnableClass(ghost, "hidden", true);
            // a click, or a drop on the other half of the screen
            bool click = Vector2.Distance(e.position, d.start) < 12;
            bool right = e.position.x > root.resolvedStyle.width / 2;
            if (!click && right == d.fromBag) return;
            var bag = screen == Screen.Granary ? G.Granary : P.Chest;
            int n = e.shiftKey ? 9999 : 1;
            if (d.fromBag) P.Retrieve(bag, d.id, n);
            else P.Store(bag, d.id, n);
            Draw();
        }

        void DrawPause()
        {
            var p = Panel("Козацька Усівка", "pause");
            Btn(p, "wide", "Продовжити гру (Esc)", () => Open(Screen.None));
            Btn(p, "wide", "Повний екран (Alt+Enter)", Fullscreen);
            Btn(p, "wide", "Вийти з гри", Application.Quit);
            Txt(p, "c-title", "Звук");
            var s = R.sound;
            Volume(p, "Загальна гучність", s.master, v => s.master = v);
            Volume(p, "Гучність ефектів", s.sfx, v => s.sfx = v);
            Volume(p, "Гучність кроків", s.steps, v => s.steps = v);
            Volume(p, "Звуки природи", s.nature, v => s.nature = v);
            Volume(p, "Гучність музики", s.music, v => s.music = v);
            Btn(p, "wide", s.musicOn ? "Музика: увімкнено" : "Музика: вимкнено", () => { s.musicOn = !s.musicOn; Draw(); });
        }

        void Volume(VisualElement p, string name, float value, Action<float> set)
        {
            var row = El(p, "volume");
            Txt(row, "r-name", $"{name}: {Mathf.RoundToInt(value * 100)}%");
            void Step(float d) { set(Mathf.Clamp01(value + d)); Draw(); }
            Btn(row, "step", "−", () => Step(-.1f));
            Btn(row, "step", "+", () => Step(.1f));
        }
    }

    /// <summary>A drawn portrait of the fish you caught.</summary>
    sealed class FishPicture : VisualElement
    {
        readonly FishSpecies fish;
        public FishPicture(FishSpecies f) { fish = f; AddToClassList("fish-picture"); generateVisualContent += Paint; }

        static Color Rgb(uint c, float k = 1) => new(((c >> 16) & 255) / 255f * k, ((c >> 8) & 255) / 255f * k, (c & 255) / 255f * k);

        void Paint(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            float w = contentRect.width, h = contentRect.height;
            Vector2 V(float x, float y) => new(w * x, h * y);
            void Shape(Color c, params Vector2[] pts)
            {
                p.fillColor = c;
                p.BeginPath();
                p.MoveTo(pts[0]);
                for (int i = 1; i + 2 < pts.Length; i += 3) p.BezierCurveTo(pts[i], pts[i + 1], pts[i + 2]);
                p.ClosePath();
                p.Fill();
            }
            Color body = Rgb(fish.Body), dark = Rgb(fish.Body, .7f), fin = Rgb(fish.Fin);
            if (fish.Id == "crayfish")
            {
                for (int i = 0; i < 6; i++) { p.fillColor = i % 2 == 0 ? body : dark; p.BeginPath(); p.Arc(V(.62f - i * .07f, .5f), h * (.2f - i * .02f), 0, 360); p.Fill(); }
                for (int s = -1; s <= 1; s += 2)
                {
                    p.strokeColor = body; p.lineWidth = h * .07f;
                    p.BeginPath(); p.MoveTo(V(.68f, .5f)); p.BezierCurveTo(V(.74f, .5f + s * .35f), V(.8f, .5f + s * .38f), V(.86f, .5f + s * .22f)); p.Stroke();
                    p.fillColor = fin; p.BeginPath(); p.Arc(V(.88f, .5f + s * .2f), h * .1f, 0, 360); p.Fill();
                }
                return;
            }
            // long fish are thin, carp are deep
            float t = fish.Id is "pike" ? .20f : fish.Id is "loach" ? .13f : fish.Id is "carp" or "tench" ? .34f : .30f;
            Shape(fin, V(.18f, .5f), V(.10f, .30f), V(.06f, .22f), V(.03f, .18f), V(.08f, .4f), V(.08f, .6f), V(.03f, .82f), V(.06f, .78f), V(.10f, .7f), V(.18f, .5f));
            Shape(fin, V(.40f, .5f - t * .8f), V(.45f, .5f - t * 1.5f), V(.55f, .5f - t * 1.5f), V(.68f, .5f - t * .7f), V(.6f, .5f), V(.5f, .5f), V(.40f, .5f - t * .8f));
            Shape(fin, V(.42f, .5f + t * .7f), V(.40f, .5f + t * 1.4f), V(.47f, .5f + t * 1.5f), V(.54f, .5f + t * .7f), V(.5f, .5f), V(.45f, .5f), V(.42f, .5f + t * .7f));
            Shape(body, V(.14f, .5f), V(.30f, .5f - t * 1.25f), V(.65f, .5f - t * 1.45f), V(.93f, .5f), V(.65f, .5f + t * 1.45f), V(.30f, .5f + t * 1.25f), V(.14f, .5f));
            Shape(dark, V(.14f, .5f), V(.30f, .5f - t * 1.25f), V(.65f, .5f - t * 1.45f), V(.93f, .5f), V(.65f, .5f - t * .75f), V(.30f, .5f - t * .6f), V(.14f, .5f));
            p.strokeColor = dark; p.lineWidth = 2;
            p.BeginPath(); p.MoveTo(V(.78f, .5f - t * .7f)); p.BezierCurveTo(V(.73f, .45f), V(.73f, .55f), V(.78f, .5f + t * .7f)); p.Stroke();
            p.fillColor = Color.white; p.BeginPath(); p.Arc(V(.85f, .46f), h * .035f, 0, 360); p.Fill();
            p.fillColor = Color.black; p.BeginPath(); p.Arc(V(.853f, .46f), h * .018f, 0, 360); p.Fill();
        }
    }
}
