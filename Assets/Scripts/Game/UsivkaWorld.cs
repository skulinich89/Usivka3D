using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>
    /// Single source of truth for the D05A Usivka core horizontal shift and runtime ground sampling.
    /// </summary>
    public static class UsivkaWorld
    {
        /// <summary>Horizontal shift applied to Usivka core objects during D05A (DeltaX = +770, DeltaZ = -339).</summary>
        public static readonly Vector2 Shift = new Vector2(770f, -339f);

        private static Terrain cachedTerrain;

        public static Vector3 ToNew(Vector3 old) => new Vector3(old.x + Shift.x, old.y, old.z + Shift.y);

        public static Vector2 ToNew(Vector2 old) => new Vector2(old.x + Shift.x, old.y + Shift.y);

        public static Rect ToNew(Rect old) => new Rect(old.x + Shift.x, old.y + Shift.y, old.width, old.height);

        public static float GroundY(float x, float z)
        {
            Terrain terrain = ResolveTerrain();
            if (terrain != null)
            {
                return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            }

            return Land.LegacyHeight(x, z);
        }

        private static Terrain ResolveTerrain()
        {
            if (cachedTerrain != null && cachedTerrain.isActiveAndEnabled && cachedTerrain.terrainData != null)
            {
                return cachedTerrain;
            }

            Terrain active = Terrain.activeTerrain;
            if (active != null && active.terrainData != null)
            {
                cachedTerrain = active;
                return cachedTerrain;
            }

            if (GameRoot.I != null && GameRoot.I.terrain != null && GameRoot.I.terrain.terrainData != null)
            {
                cachedTerrain = GameRoot.I.terrain;
                return cachedTerrain;
            }

            cachedTerrain = null;
            return null;
        }
    }
}

