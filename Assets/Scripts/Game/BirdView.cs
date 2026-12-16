using Sloboda.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Sloboda.Game
{
    /// <summary>A hen or chick pecking around the run. The model is code-made, so it is animated by hand.</summary>
    public sealed class BirdView : ThingView
    {
        public Transform head, legL, legR;
        static readonly Rect run = UsivkaWorld.ToNew(Rect.MinMaxRect(-13.1f, 10.8f, -2.9f, 20.6f));
        static readonly float coopMinX = -10.5f + UsivkaWorld.Shift.x;
        static readonly float coopMaxX = -5.5f + UsivkaWorld.Shift.x;
        static readonly float coopFrontZ = 11.5f + UsivkaWorld.Shift.y;
        static readonly float coopClearZ = 12f + UsivkaWorld.Shift.y;
        Vector3 goal;
        float wait, phase;
        Quaternion headRest;

        void Start() { goal = transform.position; headRest = head.localRotation; phase = Random.value * 9; wait = Random.value * 3; }

        protected override void Refresh()
        {
            if (Thing.Active) return;
            GameRoot.I.atmosphere.Feathers(transform.position);
            Destroy(gameObject);
        }

        void Update()
        {
            if (GameRoot.I.Paused || Thing == null) return;
            float dt = Time.deltaTime;
            Thing.X = transform.position.x;
            Thing.Z = transform.position.z;
            var to = goal - transform.position;
            to.y = 0;
            phase += dt;
            if (to.magnitude > .15f)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), dt * 6);
                Vector3 nextPos = transform.position + to.normalized * (dt * .9f);
                nextPos.y = UsivkaWorld.GroundY(nextPos.x, nextPos.z);
                transform.position = nextPos;
                float s = Mathf.Sin(phase * 16) * 35;
                legL.localRotation = Quaternion.Euler(s, 0, 0);
                legR.localRotation = Quaternion.Euler(-s, 0, 0);
                head.localRotation = headRest * Quaternion.Euler(Mathf.Sin(phase * 16) * 8, 0, 0);
                return;
            }
            legL.localRotation = legR.localRotation = Quaternion.identity;
            float peck = Mathf.Max(0, Mathf.Sin(phase * 5)) * (Mathf.Sin(phase * .9f) > 0 ? 55 : 0);
            head.localRotation = headRest * Quaternion.Euler(peck, 0, 0);
            if ((wait -= dt) > 0) return;
            wait = Random.Range(1.5f, 5);
            float gx = Mathf.Clamp(transform.position.x + Random.Range(-2.5f, 2.5f), run.xMin, run.xMax);
            float gz = Mathf.Clamp(transform.position.z + Random.Range(-2.5f, 2.5f), run.yMin, run.yMax);
            // the hen-house itself
            if (gx > coopMinX && gx < coopMaxX && gz < coopFrontZ) gz = coopClearZ;
            goal = new Vector3(gx, UsivkaWorld.GroundY(gx, gz), gz);
        }
    }
}
