using Sloboda.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Sloboda.Game
{
    public sealed class CowView : ThingView
    {
        ActorAnimator anim;
        Vector3 goal;
        float think;
        /// <summary>The paddock, in world x/z.</summary>
        static readonly Rect pen = Rect.MinMaxRect(-29, 1.8f, -20, 10.8f);

        void Awake() { anim = GetComponent<ActorAnimator>(); goal = transform.position; Bind(new Cow(G)); }

        void Update()
        {
            if (GameRoot.I.Paused) return;
            float dt = Time.deltaTime;
            Thing.X = transform.position.x;
            Thing.Z = transform.position.z;
            var to = goal - transform.position;
            to.y = 0;
            if (to.magnitude > .4f)
            {
                anim.Play("Walk", .6f);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 50 * dt);
                transform.position += transform.forward * (.5f * dt);
                if ((think -= dt) < -14) goal = transform.position;
                return;
            }
            if ((think -= dt) > 0) return;
            think = Random.Range(6, 16f);
            if (Random.value < .35f)
            {
                goal = new Vector3(Random.Range(pen.xMin, pen.xMax), 0, Random.Range(pen.yMin, pen.yMax));
                foreach (var c in FindObjectsByType<CowView>())
                    if (c != this && (Vector3.Distance(c.goal, goal) < 3.5f || Vector3.Distance(c.transform.position, goal) < 3.5f)) goal = transform.position;
            }
            anim.Play(Random.value < .6f ? "Eating" : "Idle");
        }
    }
}
