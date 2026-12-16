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
        static readonly Rect pen = UsivkaWorld.ToNew(Rect.MinMaxRect(-29f, 1.8f, -20f, 10.8f));

        void Awake() { anim = GetComponent<ActorAnimator>(); goal = transform.position; Bind(new Cow(G)); }

        void Update()
        {
            if (GameRoot.I.Paused) return;
            float dt = Time.deltaTime;
            Thing.X = transform.position.x;
            Thing.Z = transform.position.z;
            var flatTo = new Vector3(goal.x - transform.position.x, 0f, goal.z - transform.position.z);
            if (flatTo.magnitude > .4f)
            {
                anim.Play("Walk", .6f);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flatTo), 50 * dt);
                Vector3 nextPos = transform.position + transform.forward * (.5f * dt);
                nextPos.y = UsivkaWorld.GroundY(nextPos.x, nextPos.z);
                transform.position = nextPos;
                if ((think -= dt) < -14) goal = transform.position;
                return;
            }
            if ((think -= dt) > 0) return;
            think = Random.Range(6, 16f);
            if (Random.value < .35f)
            {
                float gx = Random.Range(pen.xMin, pen.xMax);
                float gz = Random.Range(pen.yMin, pen.yMax);
                goal = new Vector3(gx, UsivkaWorld.GroundY(gx, gz), gz);
                foreach (var c in FindObjectsByType<CowView>())
                    if (c != this && (Vector3.Distance(c.goal, goal) < 3.5f || Vector3.Distance(c.transform.position, goal) < 3.5f)) goal = transform.position;
            }
            anim.Play(Random.value < .6f ? "Eating" : "Idle");
        }
    }
}
