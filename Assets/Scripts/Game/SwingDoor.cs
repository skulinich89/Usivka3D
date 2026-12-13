using System.Collections;
using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>The player's own front door, which really opens.</summary>
    public sealed class SwingDoor : MonoBehaviour
    {
        public Transform leaf;
        bool open;
        public string Prompt => open ? "[E] Зачинити двері своєї хати" : "[E] Відчинити двері своєї хати";
        public void Toggle()
        {
            open = !open;
            GameRoot.I.sound.Play("door", transform.position);
            StopAllCoroutines();
            StartCoroutine(Turn());
        }

        IEnumerator Turn()
        {
            var to = Quaternion.Euler(0, open ? -105 : 0, 0);
            while (Quaternion.Angle(leaf.localRotation, to) > .5f)
            {
                leaf.localRotation = Quaternion.Slerp(leaf.localRotation, to, Time.deltaTime * 7);
                yield return null;
            }
            leaf.localRotation = to;
        }
    }
}
