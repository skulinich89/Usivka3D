using System.Collections;
using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Game
{
    public enum StationKind
    {
        Crop, Grass, Dryer, Barn, Barrel, Press, Compost, Feeder, Coop, Granary, FoodStall, SmithStall, Bed, Chest, Stove, Bell, Rack, Fishing, Well,
        Timber, FruitTree, FruitBush, Forage, KnockDoor, Hives, Mill, Loom,
    }

    /// <summary>Any fixed thing in the village or forest. "parts" are the pieces each kind shows, hides or moves.</summary>
    public sealed class StationView : ThingView
    {
        public StationKind kind;
        public string title, item;
        public VillagerView owner;
        public Transform[] parts;

        float shake;
        Vector3 partScale;

        void Awake()
        {
            var g = G;
            if (kind != StationKind.KnockDoor) Bind(Create(g));
        }

        // villagers bind in Awake, so their doors wait for Start
        void Start() { if (kind == StationKind.KnockDoor) Bind(new HouseDoor(G, (Villager)owner.Thing)); }

        Interactable Create(GameModel g) => kind switch
        {
            StationKind.Crop => new CropField(g, item),
            StationKind.Grass => new GrassPatch(g),
            StationKind.Dryer => new HayDryer(g),
            StationKind.Barn => new HayBarn(g),
            StationKind.Barrel => new MilkBarrel(g),
            StationKind.Press => new CheesePress(g),
            StationKind.Compost => new CompostPit(g),
            StationKind.Feeder => new CoopFeeder(g),
            StationKind.Coop => new Coop(g),
            StationKind.Granary => new Granary(g),
            StationKind.FoodStall => new MarketStall(g, "Ятка Фермерки Ярини", MarketStall.FoodPool),
            StationKind.SmithStall => new MarketStall(g, "Ятка Коваля Тараса", MarketStall.SmithPool),
            StationKind.Bed => new Bed(g),
            StationKind.Chest => new Chest(g),
            StationKind.Stove => new Stove(g),
            StationKind.Bell => new BellTower(g),
            StationKind.Rack => new WeaponRack(g),
            StationKind.Fishing => new FishingSpot(g),
            StationKind.Well => new Well(g),
            StationKind.Timber => new Flora(g, title, null, true),
            StationKind.FruitTree => new Flora(g, title, item, true),
            StationKind.FruitBush => new Flora(g, title, item, false),
            StationKind.Forage => new Forage(g, item),
            StationKind.Hives => new Beehives(g),
            StationKind.Mill => new Mill(g),
            StationKind.Loom => new Loom(g),
            _ => throw new System.ArgumentOutOfRangeException(kind.ToString()),
        };

        void Show(int i, bool on) { if (parts != null && i < parts.Length && parts[i]) parts[i].gameObject.SetActive(on); }

        protected override void OnBound()
        {
            if (parts is { Length: > 0 } && parts[0]) partScale = parts[0].localScale;
            enabled = kind is StationKind.Well or StationKind.Bell or StationKind.Mill or StationKind.Loom or StationKind.Timber or StationKind.FruitTree;
        }

        protected override void Refresh()
        {
            switch (Thing)
            {
                case CropField c: Show(0, c.Ripe); Show(1, !c.Ripe); break;
                case GrassPatch p:
                    Show(0, p.Visible);
                    float h = G.Clock.Season switch { Season.Spring => .55f, Season.Autumn => .8f, _ => 1 };
                    parts[0].localScale = new Vector3(partScale.x, partScale.y * h, partScale.z);
                    break;
                case HayDryer d: Show(0, d.State == Workstation.Phase.Ready); Show(1, d.State == Workstation.Phase.Working); break;
                case HayBarn b: for (int i = 0; i < HayBarn.Capacity; i++) Show(i, i < b.Stored); break;
                case CompostPit c: Show(0, c.Rotting > 0); Show(1, c.Rotting == 0); break;
                case CoopFeeder f: Show(0, f.Filled); break;
                case Forage f: Show(0, f.Active); break;
                case Flora f:
                    Show(0, f.Active);
                    Show(1, f.Active && f.HasFruit);
                    Show(2, !f.Active);
                    if (f.Active && f.Chops > 0) shake = .5f;
                    break;
                case Build b: Show(0, !b.Built); Show(1, b.Built); break;
                case Workstation w: Show(0, w.State == Workstation.Phase.Working); Show(1, w.State == Workstation.Phase.Ready); break;
                case Well w: Show(2, w.State != Well.Step.Idle); Show(3, w.State is Well.Step.Lowered or Well.Step.Raised); break;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            switch (Thing)
            {
                case Well w:
                    float beam = w.State == Well.Step.Lowered ? -24 : 18;
                    parts[0].localRotation = Quaternion.Slerp(parts[0].localRotation, Quaternion.Euler(0, 0, beam), dt * 2.5f);
                    parts[1].rotation = transform.rotation;
                    break;
                case BellTower b:
                    float s = b.Ringing > 0 ? Mathf.Sin(b.Ringing * 8) * 24 * Mathf.Min(1, b.Ringing) : 0;
                    parts[0].localRotation = Quaternion.Euler(0, 0, s);
                    parts[1].localRotation = Quaternion.Euler(0, 0, -s * 1.25f);
                    parts[2].localPosition = new Vector3(parts[2].localPosition.x, -Mathf.Abs(s) * .01f, parts[2].localPosition.z);
                    break;
                case Mill m when m.Built:
                    parts[2].Rotate(0, 0, (m.State == Workstation.Phase.Working ? 55 : 8) * dt, Space.Self);
                    break;
                case Loom l when l.Built && l.State == Workstation.Phase.Working:
                    parts[2].localPosition = new Vector3(Mathf.Sin(Time.time * 4) * .35f, parts[2].localPosition.y, parts[2].localPosition.z);
                    break;
                case Flora when shake > 0:
                    shake = Mathf.Max(0, shake - dt);
                    parts[0].localRotation = Quaternion.Euler(Mathf.Sin(Time.time * 40) * shake * 3, 0, Mathf.Cos(Time.time * 37) * shake * 3);
                    break;
            }
        }
    }
}
