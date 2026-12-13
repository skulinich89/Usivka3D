using System.Linq;
using Sloboda.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Sloboda.Game
{
    /// <summary>A named villager walking between the places of their day.</summary>
    [DefaultExecutionOrder(-50)]
    public sealed class VillagerView : ThingView
    {
        public string person, role;
        /// <summary>Indexed by Place: work, home (doorstep), fair, church. The rotation is the way they face there.</summary>
        public Vector3[] spots;
        public float[] yaws;

        NavMeshAgent agent;
        ActorAnimator anim;
        Renderer[] looks;
        Collider body;
        bool inside;
        Place at = (Place)(-1);
        float stuck;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            anim = GetComponent<ActorAnimator>();
            looks = GetComponentsInChildren<Renderer>();
            body = GetComponent<Collider>();
            Bind(new Villager(G, person, role));
        }

        public bool Hidden => inside;

        void SetInside(bool on)
        {
            if (inside == on) return;
            inside = on;
            foreach (var r in looks) r.enabled = !on;
            body.enabled = !on;
        }

        void Update()
        {
            var v = (Villager)Thing;
            int i = (int)v.Place;
            if (v.Place != at && agent.isOnNavMesh)
            {
                bool first = (int)at < 0;
                at = v.Place;
                SetInside(false);
                stuck = 0;
                if (first) agent.Warp(spots[i]);
                agent.SetDestination(spots[i]);
            }
            float far = Vector3.Distance(transform.position, spots[i]);
            bool there = far < 1.2f || !agent.pathPending && agent.remainingDistance < .6f;
            if (!there && (stuck += Time.deltaTime) > 120) { agent.Warp(spots[i]); stuck = 0; }
            if (there && at == Place.Home) SetInside(true);

            float speed = agent.velocity.magnitude;
            anim.Play(speed > .2f ? "Walk" : "Idle_Neutral", speed > .2f ? Mathf.Max(.7f, speed / 1.5f) : 1);
            if (!there || inside) return;

            var to = GameRoot.I.player.transform.position - transform.position;
            to.y = 0;
            var look = to.magnitude < 4.5f ? Quaternion.LookRotation(to) : Quaternion.Euler(0, yaws[i], 0);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, Time.deltaTime * 4);
            bool talking = G.Dialogue.With == v;
            if (talking && !wasTalking) anim.Shot("Wave");
            wasTalking = talking;
        }
        bool wasTalking;
    }
}
