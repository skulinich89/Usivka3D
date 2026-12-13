using System.Collections.Generic;
using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>The first-person arm. Each child of "grip" is an item model named by its item id.</summary>
    public sealed class ViewModel : MonoBehaviour
    {
        public Transform grip;
        public GameObject arm;
        public ParticleSystem muzzle;
        readonly Dictionary<string, GameObject> items = new();
        string shown;
        float swing = 1, recoil, bob, raise;
        bool overhead;
        Vector3 rest;

        void Awake()
        {
            foreach (Transform t in grip) { items[t.name] = t.gameObject; t.gameObject.SetActive(false); }
            rest = transform.localPosition;
        }

        public void Show(string id)
        {
            if (id == shown) return;
            if (shown != null && items.TryGetValue(shown, out var old)) old.SetActive(false);
            shown = id;
            if (id != null && items.TryGetValue(id, out var now)) now.SetActive(true);
            raise = .25f;
        }

        public bool Busy => swing < 1 || recoil > .05f;
        public void Swing(bool chop = false) { swing = 0; overhead = chop; }
        public void Recoil() { recoil = 1; if (muzzle) muzzle.Play(); }

        public void Animate(float dt, float speed, Vector2 look)
        {
            swing = Mathf.Min(1, swing + dt / .42f);
            recoil = Mathf.MoveTowards(recoil, 0, dt * 2.2f);
            raise = Mathf.MoveTowards(raise, 0, dt);
            bob += dt * Mathf.Lerp(1.6f, speed > 8 ? 13 : 9, Mathf.Clamp01(speed / 4));
            float amp = Mathf.Lerp(.004f, speed > 8 ? .03f : .018f, Mathf.Clamp01(speed / 4));
            // wind back, then strike through
            float s = swing < .25f ? -swing / .25f * .35f : swing < .55f ? Mathf.Lerp(-.35f, 1, (swing - .25f) / .3f) : 1 - (swing - .55f) / .45f;
            if (swing >= 1) s = 0;
            var rot = overhead ? Quaternion.Euler(s * 75, -s * 15, 0) : Quaternion.Euler(s * 38, -s * 60, s * 45);
            transform.localRotation = rot * Quaternion.Euler(-recoil * 28 + raise * 120, -look.x * .4f, -look.x * .3f);
            transform.localPosition = rest + new Vector3(Mathf.Cos(bob * .5f) * amp - s * .12f, Mathf.Abs(Mathf.Sin(bob * .5f)) * -amp - raise, s * .16f - recoil * .1f);
        }
    }
}
