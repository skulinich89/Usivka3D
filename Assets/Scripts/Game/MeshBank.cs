using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>Holds the generated meshes as sub-assets, stored in binary to keep the scene file small.</summary>
    [PreferBinarySerialization]
    public sealed class MeshBank : ScriptableObject { }
}
