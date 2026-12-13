using Sloboda.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Sloboda.Game
{
    /// <summary>A bird circling high above the village.</summary>
    public sealed class SkyBird : MonoBehaviour
    {
        public Transform wingL, wingR;
        public Vector3 centre;
        public float radius, speed, phase;
        void Update()
        {
            float a = Time.time * speed + phase;
            transform.position = centre + new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a * 1.7f) * 2, Mathf.Sin(a) * radius);
            transform.rotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a)) * Mathf.Sign(speed)) * Quaternion.Euler(0, 0, 14);
            float f = Mathf.Sin(Time.time * 7 + phase * 3) * 32 * Mathf.Clamp01(Mathf.Sin(Time.time * .6f + phase) + .6f);
            wingL.localRotation = Quaternion.Euler(0, 0, -f);
            wingR.localRotation = Quaternion.Euler(0, 0, f);
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = !GameRoot.I.Model.Clock.IsNight;
        }
    }
}
