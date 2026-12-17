using System.Collections;
using System.Linq;
using Sloboda.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Sloboda.Game
{
    /// <summary>First-person movement, looking at things, using them and fighting. Keys are the original game's.</summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerController : MonoBehaviour
    {
        const float Reach = 8.5f, NearReach = 5.5f, UseCooldown = .45f;
        static readonly Rect HensSoundZone = UsivkaWorld.ToNew(Rect.MinMaxRect(-14.5f, 8.0f, -1.5f, 22.0f));
        static readonly Rect CowsSoundZone = UsivkaWorld.ToNew(Rect.MinMaxRect(-31.5f, -5.5f, -18f, 12.5f));
        static readonly Vector2 CluckSoundXZ = UsivkaWorld.ToNew(new Vector2(-8f, 15.7f));
        static readonly Vector2 MooSoundXZ = UsivkaWorld.ToNew(new Vector2(-24.5f, 4f));
        public Camera cam;
        public ViewModel hands;
        public float lookSpeed = .09f;

        CharacterController body;
        float pitch, yaw, fall, speed = Player.WalkSpeed, useTimer, shake, stride, henSound, cowSound;
        bool landed = true;
        Vector2 lookDelta;
        bool inHens, inCows;
        GameRoot R => GameRoot.I;
        GameModel G => R.Model;
        Player P => G.Player;

        /// <summary>What the crosshair is on.</summary>
        public ThingView Target { get; private set; }
        public SwingDoor TargetDoor { get; private set; }

        void Awake() => body = GetComponent<CharacterController>();

        void Start()
        {
            yaw = transform.eulerAngles.y;
            G.Events.PlayerDied += () => Teleport(Land.Spawn, 0);
            G.Events.PlayerHurt += () => shake = 1;
        }

        public void Teleport(Vector3 p, float yawTo, float pitchTo = 0)
        {
            body.enabled = false;
            p.y = Mathf.Max(p.y, R.Ground(p.x, p.z).y + .1f);
            transform.position = p;
            body.enabled = true;
            yaw = yawTo;
            pitch = pitchTo;
            fall = 0;
            Aim();
        }

        void Aim()
        {
            transform.rotation = Quaternion.Euler(0, yaw, 0);
            shake = Mathf.MoveTowards(shake, 0, Time.deltaTime * 3);
            cam.transform.localRotation = Quaternion.Euler(pitch, 0, Mathf.Sin(Time.time * 45) * shake * 2.5f);
        }

        void Update()
        {
            var k = Keyboard.current;
            var m = Mouse.current;
            if (Autopilot.On || k == null || m == null) { FindTarget(); hands.Show(P.Selected); hands.Animate(Time.deltaTime, 0, default); return; }
            Cursor.lockState = R.hud.MenuOpen ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = R.hud.MenuOpen;
            if (!R.hud.HandleKeys(k, m) && !R.Paused) Play(k, m);
            hands.Show(!hands.Busy || fighting == null ? P.Selected : fighting);
            hands.Animate(R.Paused ? 0 : Time.deltaTime, body.velocity.magnitude, lookDelta);
        }

        string fighting;

        void Play(Keyboard k, Mouse m)
        {
            float dt = Time.deltaTime;
            lookDelta = m.delta.ReadValue();
            yaw += lookDelta.x * lookSpeed;
            pitch = Mathf.Clamp(pitch - lookDelta.y * lookSpeed, -88, 88);
            Aim();
            if (G.Fishing != null) { FindTarget(); return; }
            Move(k, Mathf.Min(dt, .05f));
            PenSounds();
            FindTarget();

            useTimer -= dt;
            if (k.eKey.isPressed && useTimer <= 0 && Use()) useTimer = UseCooldown;
            if (m.leftButton.wasPressedThisFrame) LeftClick();
            if (k.fKey.wasPressedThisFrame) Fish();
            if (k.yKey.wasPressedThisFrame) G.Clock.AdvanceSeason();
            if (k.tKey.wasPressedThisFrame) G.Clock.AdvanceHours(1);
        }

        void Move(Keyboard k, float dt)
        {
            var dir = new Vector3((k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0), 0, (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0)).normalized;
            bool moving = dir != Vector3.zero, run = moving && k.shiftKey.isPressed && P.Stamina > 0;
            speed = Mathf.Lerp(speed, run ? Player.RunSpeed : Player.WalkSpeed, Mathf.Min(1, dt * 14));
            if (run)
            {
                P.Stamina = Mathf.Max(0, P.Stamina - dt * Player.SprintCost);
                P.GainXp(Skills.Running, dt * Player.RunXpPerSecond);
            }
            else P.Stamina = Mathf.Min(P.MaxStamina, P.Stamina + dt * Player.StaminaRegen);

            if (body.isGrounded)
            {
                fall = -2;
                if (k.spaceKey.isPressed) fall = 6.5f;
            }
            else fall -= 18 * dt;
            body.Move((transform.rotation * dir * speed + Vector3.up * fall) * dt);

            // steps follow the ground really covered, so walking against a wall is silent
            if (!body.isGrounded) { landed = false; return; }
            float v = new Vector2(body.velocity.x, body.velocity.z).magnitude;
            if (!landed && fall <= -4) { landed = true; stride = 0; Step(true); }
            landed = true;
            if (!moving || v < .5f) { stride = 1.2f; return; }
            if ((stride += v * dt) < (run ? 4.3f : 3.3f)) return;
            stride = 0;
            Step(run);
        }

        void Step(bool run) => R.sound.Step(AudioHub.GroundAt(transform.position, G.Clock.Season == Season.Winter), run);

        void PenSounds()
        {
            var p = transform.position;
            bool hens = p.x > HensSoundZone.xMin && p.x < HensSoundZone.xMax && p.z > HensSoundZone.yMin && p.z < HensSoundZone.yMax;
            bool cows = p.x > CowsSoundZone.xMin && p.x < CowsSoundZone.xMax && p.z > CowsSoundZone.yMin && p.z < CowsSoundZone.yMax;
            float dt = Time.deltaTime;
            henSound -= dt;
            cowSound -= dt;
            if (!hens) inHens = false;
            else if (!inHens && henSound <= 0f)
            {
                henSound = 10f;
                inHens = true;
                R.sound.Play("cluck", new Vector3(CluckSoundXZ.x, UsivkaWorld.GroundY(CluckSoundXZ.x, CluckSoundXZ.y) + .5f, CluckSoundXZ.y), 1f);
            }
            if (!cows) inCows = false;
            else if (!inCows && cowSound <= 0f)
            {
                cowSound = 10f;
                inCows = true;
                R.sound.Play("moo", new Vector3(MooSoundXZ.x, UsivkaWorld.GroundY(MooSoundXZ.x, MooSoundXZ.y) + 1f, MooSoundXZ.y), .55f);
            }
        }

        static bool Usable(ThingView t) => t && t.Thing != null && t switch
        {
            BeastView b => b.Alive,
            VillagerView v => !v.Hidden,
            _ => true,
        };

        void FindTarget()
        {
            Target = null;
            TargetDoor = null;
            var eye = cam.transform;
            if (Physics.Raycast(eye.position, eye.forward, out var hit, Reach, ~(1 << 2), QueryTriggerInteraction.Collide))
            {
                var t = hit.collider.GetComponentInParent<ThingView>();
                if (Usable(t)) { Target = t; return; }
                TargetDoor = hit.collider.GetComponentInParent<SwingDoor>();
                if (TargetDoor) { if (hit.distance > 3.5f) TargetDoor = null; return; }
            }
            // be forgiving about people, beasts and stalls close by
            foreach (var c in Physics.OverlapSphere(transform.position + Vector3.up * .5f, .6f, ~(1 << 2), QueryTriggerInteraction.Collide))
                if (c.isTrigger && c.GetComponentInParent<StationView>() is { kind: StationKind.Crop or StationKind.Grass or StationKind.Forage or StationKind.FruitBush } s) Target = s;
            float best = NearReach;
            foreach (var c in Physics.OverlapSphere(eye.position, NearReach, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                var t = c.GetComponentInParent<ThingView>();
                if (!Usable(t) || t is not (VillagerView or BeastView or StationView { kind: StationKind.FoodStall or StationKind.SmithStall or StationKind.Granary or StationKind.Barn })) continue;
                var to = t.transform.position + Vector3.up - eye.position;
                if (to.magnitude < best && Vector3.Dot(eye.forward, to.normalized) >= .72f) { best = to.magnitude; Target = t; }
            }
        }

        public string Prompt => TargetDoor ? TargetDoor.Prompt : Target ? Target.Thing.Prompt : "";

        public bool Use()
        {
            if (TargetDoor) { TargetDoor.Toggle(); return true; }
            if (!Target) return false;
            if (Target is BeastView b) { Attack(b); return true; }
            if (Target.Thing is Flora { HasFruit: false, IsTree: true } f) { Chop(f); return true; }
            Target.Thing.Interact();
            return true;
        }

        void Chop(Flora f)
        {
            if (f.Chop()) hands.Swing(true);
        }

        void LeftClick()
        {
            if (P.Holding("axe") && Target && Target.Thing is Flora { IsTree: true } f)
            {
                if (!hands.Busy) Chop(f);
                return;
            }
            if (Items.Get(P.Selected)?.Category == Cat.Food) G.Events.Notify(P.UseOrEquip(P.Selected));
            else Attack(null);
        }

        void Fish()
        {
            if (!P.Holding("fishing_rod")) { G.StartFishing(); return; }
            bool river = Physics.RaycastAll(cam.transform.position, cam.transform.forward, 12, ~0, QueryTriggerInteraction.Collide)
                .Any(h => h.collider.GetComponentInParent<StationView>() is { kind: StationKind.Fishing });

            Terrain t = Terrain.activeTerrain;
            bool onTerrain = t != null && t.terrainData != null &&
                             transform.position.x >= t.transform.position.x &&
                             transform.position.x <= t.transform.position.x + t.terrainData.size.x &&
                             transform.position.z >= t.transform.position.z &&
                             transform.position.z <= t.transform.position.z + t.terrainData.size.z;

            if (onTerrain || river) G.StartFishing();
            else G.Events.Notify("Підійдіть до причалу на річці, щоб закинути вудку!");
        }

        public void Attack(BeastView explicitTarget)
        {
            var r = G.BeginAttack();
            if (r == GameModel.AttackResult.Cooling) return;
            if (r == GameModel.AttackResult.NoAmmo) { R.sound.Play("click"); return; }
            fighting = P.Weapon;
            hands.Show(fighting);
            if (r == GameModel.AttackResult.Shot)
            {
                hands.Recoil();
                R.sound.Play("shot");
                var b = explicitTarget ? explicitTarget : FindEnemy();
                if (b) G.Strike(b.Beast);
                else G.Events.Notify("Постріл з пістоля у повітря (ціль поза прицілом)!");
                return;
            }
            hands.Swing();
            R.sound.Play("swing");
            StartCoroutine(Connect(explicitTarget));
        }

        // the blow connects when the blade passes the middle of the swing
        IEnumerator Connect(BeastView explicitTarget)
        {
            yield return new WaitForSeconds(.17f);
            var b = explicitTarget ? explicitTarget : FindEnemy();
            if (!b || !b.Alive) yield break;
            R.sound.Play("hit", b.transform.position);
            shake = Mathf.Max(shake, .15f);
            G.Strike(b.Beast);
        }

        BeastView FindEnemy()
        {
            BeastView best = null;
            float score = GameModel.AimDot;
            var eye = cam.transform;
            foreach (var b in BeastView.All)
            {
                if (!b.Alive) continue;
                var centre = b.transform.position + Vector3.up * (b.kind is BeastKind.Bandit or BeastKind.Ataman ? 1.1f : .6f);
                var to = centre - eye.position;
                if (to.magnitude > G.AttackRange) continue;
                float dot = Vector3.Dot(eye.forward, to.normalized);
                if (dot < score || Physics.Linecast(eye.position, centre, out var hit, ~(1 << 2), QueryTriggerInteraction.Ignore) && !hit.collider.GetComponentInParent<BeastView>()) continue;
                score = dot;
                best = b;
            }
            return best;
        }
    }
}