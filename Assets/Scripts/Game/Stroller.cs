using System.Linq;
using Sloboda.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Sloboda.Game
{
    /// <summary>A nameless villager strolling around the village by day.</summary>
    public sealed class Stroller : MonoBehaviour
    {
        public Vector3[] stops;
        NavMeshAgent agent;
        ActorAnimator anim;
        Renderer[] looks;
        Collider body;
        float wait;
        bool home;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            anim = GetComponent<ActorAnimator>();
            looks = GetComponentsInChildren<Renderer>();
            body = GetComponent<Collider>();
            wait = Random.Range(0, 8f);
        }

        void Update()
        {
            float h = GameRoot.I.Model.Clock.Hour;
            bool night = h < 6 || h > 20.5f;
            if (night != home)
            {
                home = night;
                foreach (var r in looks) r.enabled = !home;
                body.enabled = !home;
                agent.isStopped = home;
            }
            if (home) return;
            float speed = agent.velocity.magnitude;
            anim.Play(speed > .2f ? "Walk" : "Idle_Neutral", speed > .2f ? speed / 1.5f : 1);
            if (agent.pathPending || agent.remainingDistance > 1) return;
            if ((wait -= Time.deltaTime) > 0) return;
            wait = Random.Range(4, 14f);
            agent.SetDestination(stops[Random.Range(0, stops.Length)]);
        }
    }
}
