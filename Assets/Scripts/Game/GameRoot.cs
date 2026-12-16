using Sloboda.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Sloboda.Game
{
    /// <summary>Owns the game model and connects it to the scene.</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class GameRoot : MonoBehaviour
    {
        public static GameRoot I { get; private set; }

        public PlayerController player;
        public Hud hud;
        public AudioHub sound;
        public Atmosphere atmosphere;
        public Terrain terrain;
        public StationView foodStall, smithStall;
        public ThingView chicken, chick, egg, dirt, manure;

        public GameModel Model { get; private set; }
        static readonly Vector3[] hens =
        {
            UsivkaWorld.ToNew(new Vector3(-10.5f, 0f, 14f)),
            UsivkaWorld.ToNew(new Vector3(-5.5f, 0f, 14.3f)),
            UsivkaWorld.ToNew(new Vector3(-10.2f, 0f, 18f)),
            UsivkaWorld.ToNew(new Vector3(-5.8f, 0f, 18.3f)),
        };
        static readonly Vector2 coopDirtPos = UsivkaWorld.ToNew(new Vector2(-10f, 13f));
        static readonly Vector2 eggPos = UsivkaWorld.ToNew(new Vector2(-11.2f, 11.5f));

        /// <summary>Menus stop the world, as in the original.</summary>
        public bool Paused => hud.MenuOpen;

        void Awake()
        {
            I = this;
            Model = new GameModel();
            Model.Events.Spawned += Spawn;
            Model.Events.Talked += v => Model.Dialogue.Open(v, v.Name == Npc.Yaryna ? (MarketStall)foodStall.Thing : v.Name == Npc.Taras ? (MarketStall)smithStall.Thing : null);
            QualitySettings.vSyncCount = 1;
            Application.runInBackground = true;
        }

        void Start()
        {
            foreach (var h in hens) Spawn(new Chicken(Model) { X = h.x, Z = h.z });
            Spawn(new CoopDirt(Model) { X = coopDirtPos.x, Z = coopDirtPos.y });
            Spawn(new Egg(Model) { X = eggPos.x, Z = eggPos.y });
            foreach (var c in FindObjectsByType<CowView>())
                Spawn(new Manure(Model) { X = c.transform.position.x + .8f, Z = c.transform.position.z - .9f });
            Model.Events.InventoryChanged();
            Model.Events.QuestsChanged();
        }

        void Spawn(Interactable t)
        {
            var prefab = t switch { Chicken => chicken, Chick => chick, Egg => egg, CoopDirt => dirt, _ => manure };
            var v = Instantiate(prefab, Ground(t.X, t.Z), Quaternion.Euler(0, Random.value * 360, 0), transform);
            v.Bind(t);
        }

        public Vector3 Ground(float x, float z)
        {
            return new Vector3(x, UsivkaWorld.GroundY(x, z), z);
        }

        void Update()
        {
            if (Paused) return;
            float dt = Time.deltaTime;
            if (Model.Fishing != null)
            {
                var k = Keyboard.current;
                var m = Mouse.current;
                Model.TickFishing(dt, AutoPull ?? (k?.spaceKey.isPressed == true || m?.leftButton.isPressed == true));
                return;
            }
            Model.Tick(dt);
            Model.TickCombat(dt);
        }

        /// <summary>Set by automated playthroughs to fish without a mouse.</summary>
        public bool? AutoPull;
    }
}
