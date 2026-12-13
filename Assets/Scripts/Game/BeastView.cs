using Sloboda.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Sloboda.Game
{
    /// <summary>Moves a wolf, bandit, hare or fox with path-finding, and plays its attacks.</summary>
    public sealed class BeastView : ThingView
    {
        public BeastKind kind;
        /// <summary>Only present once Bohun's last quest is taken.</summary>
        public bool camp;
        public Transform[] hop;

        NavMeshAgent agent;
        ActorAnimator anim;
        Vector3 home;
        float think, dead, step;
        bool noticed, fled;
        Renderer[] looks;
        Collider[] bodies;

        public static readonly System.Collections.Generic.List<BeastView> All = new();
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public Beast Beast => (Beast)Thing;
        public bool Alive => Beast.Active && !camped;
        bool camped;

        bool Human => kind is BeastKind.Bandit or BeastKind.Ataman;
        string Idle => Human ? "Idle_Sword" : "Idle";
        string Run => Human ? "Run" : "Gallop";

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            anim = GetComponent<ActorAnimator>();
            looks = GetComponentsInChildren<Renderer>();
            bodies = GetComponentsInChildren<Collider>();
            home = transform.position;
            var b = new Beast(G, kind) { OneLife = camp };
            b.Hurt += OnHurt;
            Bind(b);
            if (!camp) return;
            camped = true;
            Visible(false);
            G.Events.QuestsChanged += () => { if (this && camped && G.Quests.IsActive("sotnyk_camp")) { camped = false; Visible(true); } };
        }

        void Visible(bool on)
        {
            foreach (var r in looks) r.enabled = on;
            foreach (var c in bodies) c.enabled = on;
            agent.enabled = on;
        }

        void OnHurt()
        {
            anim?.Shot(Human ? "HitRecieve" : "Idle_HitReact_Left", 1.4f);
            GameRoot.I.atmosphere.Blood(transform.position + Vector3.up * (Human ? 1.3f : .7f));
            fled = true;
            if (Human) GameRoot.I.sound.Play("punch", transform.position, .6f);
        }

        protected override void Refresh()
        {
            if (Beast.Active)
            {
                if (dead <= 0 || camped) return;
                dead = 0;
                transform.position = home;
                transform.rotation = Quaternion.identity;
                anim?.ClearShot();
                Visible(true);
                return;
            }
            GameRoot.I.atmosphere.Blood(transform.position + Vector3.up * .6f);
            dead = .01f;
            if (agent.enabled) agent.enabled = false;
            foreach (var c in bodies) c.enabled = false;
            anim?.Shot("Death", 1, true);
        }

        void Update()
        {
            if (GameRoot.I.Paused || camped) { if (agent.enabled && agent.isOnNavMesh) agent.isStopped = true; return; }
            float dt = Time.deltaTime;
            if (!Beast.Active)
            {
                if (dead <= 0) return;
                dead += dt;
                if (!anim && dead < 1) transform.Rotate(0, 0, 120 * dt);
                if (dead > 6 && dead < 7) foreach (var r in looks) r.enabled = false;
                return;
            }
            if (!agent.isOnNavMesh) return;
            agent.isStopped = false;
            var me = transform.position;
            var target = GameRoot.I.player.transform.position;
            float dist = Vector2.Distance(new(me.x, me.z), new(target.x, target.z));
            // asleep when far away
            if (dist > 160) { agent.isStopped = true; return; }

            if (Beast.Hostile) Hunt(dt, dist, target);
            else Shy(dt, dist, target);
            Animate(dt);
            Thing.X = me.x;
            Thing.Z = me.z;
        }

        void Hunt(float dt, float dist, Vector3 target)
        {
            bool chase = noticed ? dist < Beast.Aggro * 1.6f : dist <= Beast.Aggro;
            if (chase && !noticed)
            {
                if (!Human) GameRoot.I.sound.Play("wolf_howl", transform.position);
            }
            noticed = chase;
            if (!chase) { agent.stoppingDistance = 0; Wander(dt, 4, 1.4f); return; }

            if (Human && (step -= dt) <= 0 && dist > Beast.Range) { step = .34f; GameRoot.I.sound.Step(AudioHub.GroundAt(transform.position, G.Clock.Season == Season.Winter), true, transform.position); }
            agent.speed = Beast.Speed;
            agent.stoppingDistance = Beast.Range * .75f;
            if (Beast.Winding) agent.SetDestination(transform.position);
            else agent.SetDestination(target);
            if (dist < Beast.Range + 1.5f)
            {
                var to = target - transform.position;
                to.y = 0;
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), dt * 8);
            }
            if (!Beast.UpdateAttack(dt, dist)) return;
            anim.Shot(Human ? "Sword_Slash" : "Attack", 1.15f);
            GameRoot.I.sound.Play(Human ? "swing" : "wolf_bite", transform.position);
        }

        void Shy(float dt, float dist, Vector3 target)
        {
            if (dist < Beast.Aggro || fled)
            {
                if (dist > Beast.Aggro * 2) fled = false;
                agent.speed = Beast.Speed;
                if ((think -= dt) <= 0 || agent.remainingDistance < 1)
                {
                    think = .6f;
                    var away = (transform.position - target).normalized;
                    var to = transform.position + Quaternion.Euler(0, Random.Range(-35, 35f), 0) * away * 9;
                    if (NavMesh.SamplePosition(to, out var hit, 8, NavMesh.AllAreas)) agent.SetDestination(hit.position);
                }
                return;
            }
            Wander(dt, 5.5f, kind == BeastKind.Hare ? 2.2f : 1.6f);
        }

        void Wander(float dt, float radius, float speed)
        {
            agent.speed = speed;
            if ((think -= dt) > 0) return;
            think = Random.Range(3, 8f);
            var c = Random.insideUnitCircle * radius;
            if (NavMesh.SamplePosition(home + new Vector3(c.x, 0, c.y), out var hit, 6, NavMesh.AllAreas)) agent.SetDestination(hit.position);
        }

        void Animate(float dt)
        {
            float v = agent.velocity.magnitude;
            if (anim)
            {
                if (v < .25f) anim.Play(Idle);
                else if (v < 2.6f) anim.Play("Walk", v / 1.4f);
                else anim.Play(Run, Mathf.Clamp(v / (Human ? 4f : 5f), .6f, 1.5f));
                return;
            }
            // hare: hop the body mesh
            float s = v > .2f ? Mathf.Abs(Mathf.Sin(Time.time * 9)) : 0;
            hop[0].localPosition = Vector3.up * s * .22f;
            hop[0].localRotation = Quaternion.Euler(v > .2f ? Mathf.Cos(Time.time * 18) * 12 : 0, 0, 0);
        }
    }
}
