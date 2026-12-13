using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>An egg or a dropping: gone once collected.</summary>
    public sealed class DropView : ThingView
    {
        protected override void Refresh() { if (!Thing.Active) Destroy(gameObject); }
    }
}
