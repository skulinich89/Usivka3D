using System;
using System.Collections;
using System.IO;
using System.Linq;
using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>Runs "Sloboda.exe -shots folder [-only name]": visits fixed viewpoints, saves screenshots and the frame rate, then quits.</summary>
    public sealed class Autopilot : MonoBehaviour
    {
        public static bool On { get; private set; }
        string folder, only;
        string log = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            On = false;
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, "-shots");
            if (i < 0 || i + 1 >= a.Length) return;
            On = true;
            var p = new GameObject("Autopilot").AddComponent<Autopilot>();
            p.folder = a[i + 1];
            int o = Array.IndexOf(a, "-only");
            p.only = o > 0 ? a[o + 1] : null;
        }

        GameRoot R => GameRoot.I;
        GameModel G => R.Model;
        bool Want(string n) => only == null || only.Split(',').Any(n.Contains);

        IEnumerator Start()
        {
            Directory.CreateDirectory(folder);
            Application.logMessageReceived += (m, s, t) => { if (t is LogType.Exception or LogType.Error) log += $"{t}: {m}\n{s}\n"; };
            QualitySettings.vSyncCount = 0;
            yield return new WaitForSeconds(2);
            R.sound.master = 0;

            yield return View("spawn", 10, Land.Spawn, 0);
            yield return View("market", 11, new(0, 0, -1), 5);
            yield return View("stall", 11, new(-3.2f, 0, 2.2f), -20, 5);
            yield return View("yaryna", 11, new(-4.4f, 0, 3.4f), 0, 8);
            yield return View("church", 9, new(14, 0, 1), 125, -8);
            yield return View("myyard", 10, new(-17, 0, -17.2f), 185);
            yield return View("inside", 12, new(-17.2f, 0, -25.6f), 205, 8);
            yield return View("farm", 10, new(-15.5f, 0, 0), 295, 5);
            yield return View("fields", 16, new(-33, 0, 11), 250, 6);
            yield return View("coop", 10, new(-8, 0, 23.5f), 180, 8);
            yield return View("pier", 18, new(0, 0, 31), 5, 4);
            yield return View("grass", 10, new(5, 0, 29.5f), 60, 5);
            yield return View("bohun", 10, new(55.5f, 0, -18.5f), 180);
            yield return View("manor", 14, new(36, 0, -22), 180);
            yield return View("forest", 12, new(118, 0, 6), 150);
            yield return View("cabin", 11, new(134, 0, -14), 170);
            yield return View("deepforest", 12, new(160, 0, -92), 200);
            yield return View("mill_site", 12, new(-66, 0, 14), 300, 2);
            yield return View("above", 13, new(-6, 0, -20), 10, 20, 30);
            yield return View("dusk", 20.2f, new(0, 0, -12), 350);
            yield return View("night", 23, new(-10, 0, -14), 225);
            Goto(Season.Autumn);
            yield return View("autumn", 11, new(-28, 0, -10), 235);
            yield return View("autumn_forest", 14, new(124, 0, -2), 160);
            Goto(Season.Winter);
            yield return View("winter", 11, new(0, 0, -16), 0);
            yield return View("winter_river", 12, new(6, 0, 31), 330, 4);
            Goto(Season.Spring);
            yield return View("spring", 11, new(-48, 0, -10), 60);
            G.Weather.Set(WeatherKind.Rain);
            yield return View("rain", 12, new(0, 0, -4), 0);
            G.Weather.Set(WeatherKind.Fog);
            yield return View("fog", 8, new(-10, 0, 2), 270);
            Goto(Season.Summer);
            G.Weather.Set(WeatherKind.Clear);

            // interface
            R.player.Teleport(new(0, 0, -6), 0);
            G.Clock.SetHour(11);
            R.atmosphere.Snap();
            foreach (var s in new[] { "Inventory", "Craft", "Cook", "Chest", "Granary", "Pause" })
            {
                if (!Want("ui_" + s)) continue;
                if (s == "Inventory") foreach (var id in Items.All.Keys) G.Player.Inventory.Add(id, 2);
                R.hud.OpenByName(s);
                yield return Save("ui_" + s);
                R.hud.OpenByName("None");
            }
            if (Want("ui_Trade")) { ((MarketStall)R.foodStall.Thing).Interact(); yield return Save("ui_Trade"); R.hud.OpenByName("None"); }
            if (Want("ui_dialogue"))
            {
                R.player.Teleport(new(52.8f, 0, -20.5f), 143);
                yield return new WaitForSeconds(1.2f);
                FindObjectsByType<VillagerView>().First(v => v.person == Npc.Bohun).Thing.Interact();
                yield return Save("ui_dialogue");
                G.Dialogue.Accept();
                G.Dialogue.Close();
            }
            if (Want("ui_fishing"))
            {
                R.player.Teleport(new(0, 1, 41), 0, 8);
                G.Player.Inventory.Add("fishing_rod", 1);
                G.Player.Select("fishing_rod");
                G.StartFishing();
                yield return Save("ui_fishing");
                G.CancelFishing();
            }
            foreach (var id in new[] { "axe", "pistol", "cossack_saber", "scythe", "bread", "water_bucket", "fishing_rod" })
            {
                if (!Want("hand_" + id)) continue;
                G.Player.Inventory.Add(id, 1);
                G.Player.Select(id);
                R.player.Teleport(new(0, 0, -10), 0);
                yield return Save("hand_" + id);
            }
            if (Want("wolf")) yield return Close(BeastKind.Wolf, 4, "wolf");
            if (Want("bandit")) yield return Close(BeastKind.Bandit, 4, "bandit");
            if (Want("fox")) yield return Close(BeastKind.Fox, 4.5f, "fox");
            if (Want("hare")) yield return Close(BeastKind.Hare, 2.5f, "hare");
            if (Want("built"))
            {
                G.Player.GainXp(Skills.Building, 500);
                foreach (var id in new[] { "wood", "straw", "iron_scrap", "hemp", "flax", "grain" }) if (Items.Get(id) != null) G.Player.Inventory.Add(id, 40);
                foreach (var kind in new[] { StationKind.Hives, StationKind.Mill, StationKind.Loom })
                {
                    var s = FindObjectsByType<StationView>().First(x => x.kind == kind);
                    s.Thing.Interact();
                    var c = s.transform.position;
                    var from = s.transform.forward * (kind == StationKind.Mill ? 14 : 5);
                    R.player.Teleport(c + from, Quaternion.LookRotation(-from).eulerAngles.y, kind == StationKind.Mill ? -8 : 6);
                    yield return Save("built_" + kind);
                }
            }
            if (Want("camp"))
            {
                foreach (var q in G.Quests.All.Where(q => q.Giver == Npc.Bohun && !q.Finale)) q.Accepted = q.Completed = q.TurnedIn = true;
                G.Quests.Accept(Npc.Bohun, G.Clock.Season);
                G.Clock.SetHour(18);
                R.player.Teleport(Land.Camp + new Vector3(-16, 0, 16), 135);
                R.atmosphere.Snap();
                yield return Save("camp");
            }
            if (Want("knock"))
            {
                G.Clock.SetHour(22);
                foreach (var v in FindObjectsByType<VillagerView>()) v.GetComponent<UnityEngine.AI.NavMeshAgent>().speed = 40;
                yield return new WaitForSeconds(8);
                var d = FindObjectsByType<StationView>().First(x => x.kind == StationKind.KnockDoor && x.owner.person == Npc.Vivdia);
                var c = d.GetComponentInChildren<Collider>().bounds.center;
                var from = d.owner.spots[1] - c;
                from.y = 0;
                R.player.Teleport(c + from.normalized * 4, Quaternion.LookRotation(-from).eulerAngles.y, 0);
                R.atmosphere.Snap();
                yield return Save("knock");
                d.Thing.Interact();
                yield return Save("knock_talk");
                G.Dialogue.Close();
                G.Clock.SetHour(11);
                R.atmosphere.Snap();
            }
            if (Want("ui_caught")) { G.Events.FishCaught(new CaughtFish { Species = Fish.All["loach"], Kg = .3f, Price = 4 }); yield return Save("ui_caught"); }
            if (Want("people"))
                foreach (var v in FindObjectsByType<VillagerView>())
                {
                    var t = v.transform;
                    R.player.Teleport(t.position + t.forward * 2.1f, t.eulerAngles.y + 180, 3);
                    yield return Save("people_" + v.name);
                }
            File.WriteAllText(Path.Combine(folder, "report.txt"), log);
            Application.Quit();
        }

        IEnumerator Close(BeastKind kind, float d, string n)
        {
            var b = BeastView.All.First(x => x.kind == kind && !x.camp);
            var p = b.transform.position + b.transform.forward * d;
            R.player.Teleport(p, Quaternion.LookRotation(-b.transform.forward).eulerAngles.y, 8);
            yield return Save(n);
        }

        void Goto(Season s)
        {
            for (int i = 0; i < 4 && G.Clock.Season != s; i++) G.Clock.AdvanceSeason();
        }

        IEnumerator View(string name, float hour, Vector3 at, float yaw, float pitch = 0, float up = 0)
        {
            if (!Want(name)) yield break;
            G.Clock.SetHour(hour);
            var p = R.Ground(at.x, at.z) + Vector3.up * .1f;
            R.player.Teleport(p, yaw, pitch);
            if (up > 0) { R.player.enabled = false; R.player.transform.position = p + Vector3.up * up; }
            R.atmosphere.Snap();
            // let people walk to where they belong at this hour
            yield return new WaitForSeconds(1.2f);
            int f0 = Time.frameCount;
            float t0 = Time.realtimeSinceStartup;
            yield return new WaitForSeconds(1);
            log += $"{name}: {(Time.frameCount - f0) / (Time.realtimeSinceStartup - t0):0} fps\n";
            yield return Save(name);
            R.player.enabled = true;
        }

        IEnumerator Save(string name)
        {
            yield return new WaitForSecondsRealtime(.6f);
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return new WaitForSecondsRealtime(.25f);
        }
    }
}
