using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>A scene object standing for something in the model. Looking at its colliders shows the prompt.</summary>
    public abstract class ThingView : MonoBehaviour
    {
        public Interactable Thing { get; private set; }
        protected static GameModel G => GameRoot.I.Model;

        public void Bind(Interactable t)
        {
            Thing = t;
            t.X = transform.position.x;
            t.Z = transform.position.z;
            t.Changed += OnChanged;
            OnBound();
            Refresh();
        }

        void OnChanged() { if (this) Refresh(); }
        protected virtual void OnBound() { }
        protected virtual void Refresh() { }
        protected virtual void OnDestroy() { if (Thing != null) Thing.Changed -= OnChanged; }
    }
}
