using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sloboda.Core;
using Sloboda.Game;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sloboda.Tests
{
    /// <summary>Plays the real scene. An error or exception in the log fails a test by itself.</summary>
    public sealed class WorldTests
    {
        GameRoot R => GameRoot.I;
        GameModel G => R.Model;
        Player P => G.Player;
        readonly List<string> said = new();

        [UnitySetUp]
        public IEnumerator Load()
        {
            Time.timeScale = 1;
            yield return SceneManager.LoadSceneAsync("Sloboda");
            yield return null;
            yield return null;
            said.Clear();
            G.Events.Notify += said.Add;
        }

        [TearDown] public void Reset() => Time.timeScale = 1;

        static T Any<T>(System.Func<T, bool> f) where T : Object => Object.FindObjectsByType<T>().First(f);
        static StationView Station(StationKind k) => Any<StationView>(s => s.kind == k);
        static VillagerView Person(string n) => Any<VillagerView>(v => v.person == n);

        void Hold(string id) { if (P.Inventory[id] == 0) P.Inventory.Add(id, 1); P.Select(id); }

        /// <summary>Stand on the navmesh within reach of something, trying a ring of spots until the crosshair finds it.</summary>
        IEnumerator LookAt(ThingView v, System.Action<bool> done)
        {
            var cols = v.GetComponentsInChildren<Collider>();
            foreach (float r in new[] { 2f, 3, 4, 5.5f })
                for (int i = 0; i < 12; i++)
                {
                    if (!v) { done(true); yield break; }
                    var c = cols.Where(x => x).Select(x => x.bounds.center).DefaultIfEmpty(v.transform.position).First();
                    var d = Quaternion.Euler(0, 180 + i * 30, 0) * Vector3.back * r;
                    var at = c + d;
                    if (!NavMesh.SamplePosition(new Vector3(at.x, R.Ground(at.x, at.z).y, at.z), out var hit, .8f, NavMesh.AllAreas)) continue;
                    var eye = hit.position + Vector3.up * 1.7f;
                    foreach (float dy in new[] { 0f, -.4f, .5f })
                    {
                        var e = Quaternion.LookRotation(c + Vector3.up * dy - eye).eulerAngles;
                        R.player.Teleport(hit.position, e.y, Mathf.DeltaAngle(0, e.x));
                        Physics.SyncTransforms();
                        yield return null;
                        if (R.player.Target == v) { done(true); yield break; }
                    }
                }
            done(false);
        }

        IEnumerator Use(ThingView v)
        {
            bool ok = false;
            yield return LookAt(v, b => ok = b);
            Assert.IsTrue(ok, $"cannot aim at {v}");
            R.player.Use();
        }

        [UnityTest]
        public IEnumerator EverythingIsBoundAndHasAPrompt()
        {
            yield return null;
            foreach (var t in Object.FindObjectsByType<ThingView>())
            {
                Assert.IsNotNull(t.Thing, t.name);
                Assert.IsNotNull(t.Thing.Prompt, t.name);
            }
            foreach (StationKind k in System.Enum.GetValues(typeof(StationKind))) Assert.IsTrue(Object.FindObjectsByType<StationView>().Any(s => s.kind == k), $"no {k} in the village");
            Assert.AreEqual(8, Object.FindObjectsByType<VillagerView>().Length);
        }

        [UnityTest, Timeout(400000)]
        public IEnumerator EveryPlaceCanBeReachedOnFootAndTargeted()
        {
            NavMesh.SamplePosition(Land.Spawn, out var start, 2, NavMesh.AllAreas);
            var bad = new List<string>();
            foreach (var s in Object.FindObjectsByType<StationView>().Where(s => s.kind is not (StationKind.Timber or StationKind.Bed or StationKind.Chest or StationKind.Stove or StationKind.Fishing)))
            {
                var c = s.GetComponentInChildren<Collider>().bounds.center;
                var path = new NavMeshPath();
                bool ok = false;
                for (int i = 0; i < 16 && !ok; i++)
                {
                    var p = c + Quaternion.Euler(0, i * 22.5f, 0) * Vector3.forward * (i < 8 ? 2.5f : 4.5f);
                    ok = NavMesh.SamplePosition(new Vector3(p.x, R.Ground(p.x, p.z).y, p.z), out var hit, 1.5f, NavMesh.AllAreas) && NavMesh.CalculatePath(start.position, hit.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
                }
                if (!ok) bad.Add($"{s.kind} at {s.transform.position} is cut off");
                bool seen = false;
                yield return LookAt(s, b => seen = b);
                if (!seen) bad.Add($"{s.kind} at {s.transform.position} cannot be targeted");
            }
            foreach (var v in Object.FindObjectsByType<VillagerView>())
                for (int i = 0; i < 4; i++)
                {
                    var path = new NavMeshPath();
                    if (!NavMesh.SamplePosition(v.spots[i], out var hit, 1.2f, NavMesh.AllAreas) || !NavMesh.CalculatePath(start.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                        bad.Add($"{v.person} cannot reach spot {i} {v.spots[i]}");
                }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [UnityTest]
        public IEnumerator TheHouseCanBeEnteredAndFurnitureUsed()
        {
            R.player.Teleport(new Vector3(-18, 0, -22), 180);
            yield return null;
            R.player.Teleport(new Vector3(-18, 0, -23), 180, 5);
            Physics.SyncTransforms();
            yield return null;
            Assert.IsNotNull(R.player.TargetDoor, "door not targeted");
            R.player.Use();
            yield return new WaitForSeconds(1.5f);
            var cc = R.player.GetComponent<CharacterController>();
            for (int i = 0; i < 80; i++) { cc.Move(new Vector3(0, -.05f, -.05f)); yield return null; }
            Assert.Less(R.player.transform.position.z, -26, "could not walk through the open door, blocked by " + string.Join(", ", Physics.OverlapCapsule(R.player.transform.position + new Vector3(0, .4f, -.1f), R.player.transform.position + new Vector3(0, 1.4f, -.1f), .4f).Select(c => c.name + c.bounds)) + R.player.transform.position);
            foreach (var (kind, yaw, pitch) in new[] { (StationKind.Bed, 235f, 25f), (StationKind.Stove, 125f, 10f) })
            {
                R.player.Teleport(new Vector3(-18, .2f, -28.2f), yaw, pitch);
                Physics.SyncTransforms();
                yield return null;
                Assert.IsNotNull(R.player.Target, $"{kind} not targeted");
                Assert.AreEqual(kind, ((StationView)R.player.Target).kind);
            }
            G.Clock.SetHour(22);
            G.Player.TakeDamage(50);
            R.player.Teleport(new Vector3(-18, .2f, -28.2f), 235, 25);
            Physics.SyncTransforms();
            yield return null;
            R.player.Use();
            Assert.AreEqual(6.5f, G.Clock.Hour, .2f);
            Assert.AreEqual(P.MaxHp, P.Hp, .1f);
        }

        [UnityTest]
        public IEnumerator ShepherdHayQuestFromTalkingToReward()
        {
            var h = Person(Npc.Hrytsko);
            for (int i = 0; i < 6 && !G.Quests.IsActive("shepherd_hay_barn"); i++)
            {
                h.Thing.Interact();
                for (int j = 0; j < 4 && !G.Dialogue.Body.Contains("Стодолу"); j++) G.Dialogue.Next();
                G.Dialogue.Accept();
                G.Dialogue.Close();
            }
            Assert.IsTrue(G.Quests.IsActive("shepherd_hay_barn"));
            var barn = Station(StationKind.Barn);
            var dryers = Object.FindObjectsByType<StationView>().Where(s => s.kind == StationKind.Dryer).ToArray();
            foreach (var d in dryers.Take(4)) yield return Use(d);
            Assert.GreaterOrEqual(P.Inventory["hay"], 4);
            for (int i = 0; i < 4; i++) yield return Use(barn);
            int before = P.Talers;
            h.Thing.Interact();
            Assert.Greater(P.Talers, before, "quest not paid");
        }

        [UnityTest]
        public IEnumerator CropsGrassTreesAndAnimalsGiveTheirGoods()
        {
            Hold("scythe");
            yield return Use(Any<StationView>(s => s.kind == StationKind.Crop && s.item == "wheat"));
            Assert.AreEqual(2, P.Inventory["wheat"]);
            yield return Use(Station(StationKind.Grass));
            Assert.Greater(P.Inventory["grass"], 0);
            Hold("bucket");
            yield return Use(Any<CowView>(_ => true));
            Assert.Greater(P.Inventory["milk"], 0);
            Hold("axe");
            int wood = P.Inventory["wood"];
            var tree = Station(StationKind.Timber);
            for (int i = 0; i < 5; i++) yield return Use(tree);
            Assert.AreEqual(wood + 5, P.Inventory["wood"]);
            Assert.IsFalse(tree.Thing.Active);
            int apples = P.Inventory["apple"];
            yield return Use(Any<StationView>(s => s.kind == StationKind.FruitTree && s.item == "apple"));
            Assert.Greater(P.Inventory["apple"], apples);
        }

        [UnityTest]
        public IEnumerator BuildingSitesBecomeBuildings()
        {
            P.Inventory.Add("wood", 20);
            P.Inventory.Add("straw", 5);
            var hives = Station(StationKind.Hives);
            Assert.IsFalse(hives.parts[1].gameObject.activeSelf);
            yield return Use(hives);
            Assert.IsTrue(hives.parts[1].gameObject.activeSelf);
            P.GainXp(Skills.Building, 100);
            P.Inventory.Add("iron_scrap", 5);
            P.Inventory.Add("hemp", 5);
            P.Inventory.Add("grain", 3);
            var mill = Station(StationKind.Mill);
            yield return Use(mill);
            yield return Use(mill);
            Time.timeScale = 20;
            yield return new WaitForSeconds(65);
            Time.timeScale = 1;
            yield return Use(mill);
            Assert.AreEqual(2, P.Inventory["flour"]);
        }

        [UnityTest]
        public IEnumerator AWolfHuntsThePlayerAndDies()
        {
            var w = Any<BeastView>(b => b.kind == BeastKind.Wolf);
            P.Inventory.Add("sword", 1);
            P.Select("sword");
            P.UseOrEquip("sword");
            Assert.AreEqual("sword", P.Weapon);
            NavMesh.SamplePosition(w.transform.position + new Vector3(6, 0, 0), out var hit, 4, NavMesh.AllAreas);
            R.player.Teleport(hit.position, 270);
            float hp = P.Hp;
            for (float t = 0; t < 8 && P.Hp >= hp; t += Time.deltaTime) yield return null;
            Assert.Less(P.Hp, hp, "the wolf never bit");
            for (int i = 0; i < 12 && w.Alive; i++)
            {
                P.Hp = P.MaxHp;
                R.player.Attack(w);
                yield return new WaitForSeconds(.9f);
            }
            Assert.IsFalse(w.Alive, "the wolf would not die");
            Assert.Greater(P.Inventory["wolf_pelt"], 0);
            Time.timeScale = 60;
            yield return new WaitForSeconds(310);
            Assert.IsTrue(w.Alive, "the wolf did not come back");
        }

        [UnityTest]
        public IEnumerator DyingSendsYouHome()
        {
            R.player.Teleport(new Vector3(120, 5, -60), 0);
            yield return null;
            G.HurtPlayer("Вовк", 9999);
            yield return null;
            Assert.Less(Vector3.Distance(R.player.transform.position, Land.Spawn), 2);
            Assert.AreEqual(P.MaxHp, P.Hp, .1f);
        }

        [UnityTest]
        public IEnumerator VillagersGoHomeAtNightAndAnswerTheDoor()
        {
            G.Clock.SetHour(22);
            Time.timeScale = 20;
            var all = Object.FindObjectsByType<VillagerView>();
            for (float t = 0; t < 150 && !all.All(v => v.Hidden); t += Time.deltaTime) { G.Clock.SetHour(22); yield return null; }
            Time.timeScale = 1;
            Assert.IsEmpty(all.Where(v => !v.Hidden).Select(v => v.person));
            yield return Use(Any<StationView>(s => s.kind == StationKind.KnockDoor && s.owner.person == Npc.Vivdia));
            Assert.AreEqual(Npc.Vivdia, G.Dialogue.With.Name);
            G.Dialogue.Close();
            G.Clock.SetHour(10);
            yield return new WaitForSeconds(.5f);
            Assert.IsFalse(Person(Npc.Vivdia).Hidden);
        }

        [UnityTest]
        public IEnumerator TheBanditCampAppearsWithTheFinalQuest()
        {
            var camp = Object.FindObjectsByType<BeastView>().Where(b => b.camp).ToArray();
            Assert.AreEqual(4, camp.Length);
            Assert.IsFalse(camp.Any(b => b.Alive));
            var q = G.Quests.All.First(x => x.Id == "sotnyk_camp");
            foreach (var o in G.Quests.All.Where(o => o.Giver == Npc.Bohun && o != q)) o.Accepted = o.Completed = o.TurnedIn = true;
            Assert.AreSame(q, G.Quests.Accept(Npc.Bohun, G.Clock.Season));
            yield return null;
            Assert.IsTrue(camp.All(b => b.Alive));
            var boss = camp.First(b => b.kind == BeastKind.Ataman);
            boss.Beast.TakeHit(999);
            Assert.IsTrue(q.Completed);
        }

        [UnityTest]
        public IEnumerator SeasonsWeatherAndMenusAllRun()
        {
            for (int s = 0; s < 4; s++)
            {
                G.Clock.AdvanceSeason();
                foreach (WeatherKind w in System.Enum.GetValues(typeof(WeatherKind)))
                {
                    G.Weather.Set(w);
                    R.atmosphere.Snap();
                    yield return null;
                }
            }
            for (int h = 0; h < 24; h++) { G.Clock.SetHour(h); yield return null; }
            G.Clock.SetHour(12);
            ((MarketStall)R.foodStall.Thing).Interact();
            foreach (var m in new[] { "Inventory", "Craft", "Cook", "Chest", "Granary", "Pause", "Trade", "None" })
            {
                R.hud.OpenByName(m);
                yield return null;
                Assert.AreEqual(m != "None", R.hud.MenuOpen);
            }
        }

        [UnityTest]
        public IEnumerator FishingFromThePierCanBeWon()
        {
            Hold("fishing_rod");
            R.player.Teleport(new Vector3(0, .6f, 43), 0, 30);
            Physics.SyncTransforms();
            yield return null;
            Assert.AreEqual(StationKind.Fishing, (R.player.Target as StationView)?.kind, "the river is not targeted from the pier");
            R.player.Use();
            Assert.IsNotNull(G.Fishing);
            CaughtFish got = null;
            G.Events.FishCaught += c => got = c;
            Time.timeScale = 4;
            for (int tries = 0; tries < 4 && got == null; tries++)
            {
                if (G.Fishing == null) G.StartFishing();
                for (float t = 0; t < 60 && G.Fishing != null; t += Time.deltaTime)
                {
                    R.AutoPull = G.Fishing.ZonePos < G.Fishing.FishPos;
                    yield return null;
                }
            }
            R.AutoPull = null;
            Assert.IsNotNull(got, "never landed a fish");
        }

        [UnityTest]
        public IEnumerator KeyboardAndMouseDriveTheGame()
        {
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var kb = InputSystem.AddDevice<Keyboard>();
            var ms = InputSystem.AddDevice<Mouse>();
            void Keys(params Key[] k) => InputSystem.QueueStateEvent(kb, new KeyboardState(k));
            IEnumerator Tap(Key k) { Keys(k); yield return null; yield return null; Keys(); yield return null; yield return null; }
            try
            {
                kb.MakeCurrent();
                ms.MakeCurrent();
                R.player.Teleport(new Vector3(40, 0, 10), 90);
                yield return new WaitForSeconds(.3f);
                var from = R.player.transform.position;
                Keys(Key.W);
                yield return new WaitForSeconds(1);
                float walked = Vector3.Distance(from, R.player.transform.position);
                Assert.That(walked, Is.InRange(2f, 9f), "W does not walk");
                StringAssert.StartsWith("step_dirt", R.sound.LastStep.name);
                from = R.player.transform.position;
                Keys(Key.W, Key.LeftShift);
                yield return new WaitForSeconds(1);
                Assert.Greater(Vector3.Distance(from, R.player.transform.position), walked * 1.2f, "Shift does not run");
                Assert.Less(P.Stamina, P.MaxStamina);
                Keys();
                yield return new WaitForSeconds(.2f);
                float y = R.player.transform.position.y, top = y;
                Keys(Key.Space);
                for (float t = 0; t < .5f; t += Time.deltaTime) { yield return null; top = Mathf.Max(top, R.player.transform.position.y); }
                Assert.Greater(top, y + .5f, "Space does not jump");
                Keys();
                yield return new WaitForSeconds(.8f);

                float yaw = R.player.transform.eulerAngles.y;
                InputSystem.QueueStateEvent(ms, new MouseState { delta = new Vector2(300, 0) });
                yield return null;
                yield return null;
                Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(yaw, R.player.transform.eulerAngles.y)), 5, "the mouse does not look");

                yield return Tap(Key.Tab);
                Assert.IsTrue(R.hud.MenuOpen, "Tab does not open the inventory");
                yield return Tap(Key.Tab);
                Assert.IsFalse(R.hud.MenuOpen, "Tab does not close it");
                yield return Tap(Key.K);
                Assert.IsTrue(R.hud.MenuOpen, "K does not open crafting");
                yield return Tap(Key.Escape);
                Assert.IsFalse(R.hud.MenuOpen, "Esc does not close it");

                var was = P.Selected;
                InputSystem.QueueStateEvent(ms, new MouseState { scroll = new Vector2(0, -120) });
                yield return null;
                InputSystem.QueueStateEvent(ms, new MouseState());
                yield return null;
                Assert.AreNotEqual(was, P.Selected, "the wheel does not change the slot");

                R.player.Teleport(new Vector3(-18, 0, -23), 180, 5);
                Physics.SyncTransforms();
                yield return null;
                Assert.IsNotNull(R.player.TargetDoor);
                var prompt = R.player.Prompt;
                yield return Tap(Key.E);
                Assert.AreNotEqual(prompt, R.player.Prompt, "E does not open the door");
            }
            finally
            {
                InputSystem.RemoveDevice(kb);
                InputSystem.RemoveDevice(ms);
            }
        }

        [UnityTest]
        public IEnumerator FootstepsFollowTheGround()
        {
            yield return null;
            foreach (var (where, x, y, z, winter, want) in new[]
            {
                ("the village road", 40f, 0f, 10f, false, "dirt"), ("a meadow", 14f, 0f, 22f, false, "grass"), ("the pier", 0f, 1f, 38f, false, "wood"),
                ("the house", -18f, .3f, -28f, false, "wood"), ("the river bank", 30f, 0f, 37.5f, false, "sand"), ("the road in winter", 40f, 0f, 10f, true, "snow"),
            })
            {
                var p = new Vector3(x, Mathf.Max(R.Ground(x, z).y, y), z);
                Assert.AreEqual(want, AudioHub.GroundAt(p, winter), where);
            }
            foreach (var s in new[] { "grass", "dirt", "leaves", "snow", "wood", "sand" })
            {
                Assert.AreEqual(8, R.sound.Takes("step_" + s), s);
                AudioClip was = null;
                for (int i = 0; i < 40; i++)
                {
                    R.sound.Step(s, false);
                    Assert.AreNotSame(was, R.sound.LastStep, "the same step twice running");
                    was = R.sound.LastStep;
                }
            }
            // every sound the game asks for exists
            foreach (var k in new[] { "chop", "hit", "knock", "pick", "mow", "swing", "shot", "splash", "click", "door", "quest", "bells", "music", "cluck", "moo", "punch", "yelp", "grunt", "wolf_bite", "wolf_howl",
                "rooster", "nightingale", "amb_birds", "amb_crickets", "amb_wind", "amb_river", "amb_rain" })
                Assert.Greater(R.sound.Takes(k), 0, k);
        }

        [UnityTest]
        public IEnumerator LongRunWithoutErrors()
        {
            Time.timeScale = 30;
            for (float t = 0; t < 900; t += Time.deltaTime) yield return null;
            Assert.Greater(P.Hp, 0);
        }
    }
}
