using UnityEngine;

namespace Galleon
{
    internal static class CrewRespawnArea
    {
        // Hull-local metres, mirrored across the centreline. The sloop aisles
        // leave room beside the grating, mast and other fittings on the open deck.
        static readonly Rect SloopAisle = Rect.MinMaxRect(.85f, 3.1f, 1.40f, 14.6f);
        static readonly Rect BrigAisle = Rect.MinMaxRect(.70f, 10.65f, 1.05f, 11.80f);

        internal static bool TryPickLocalFoot(NavalShip ship, out Vector3 foot)
        {
            foot = default;
            if (!ship || !ship.Rig) return false;
            bool sloop = ship.Definition.Type == ShipType.Sloop;
            var deck = ship.Rig.transform.Find(sloop ? "Collision_WeatherDeck" : "Collision_Decks");
            if (!deck || !deck.TryGetComponent<MeshCollider>(out var floor) ||
                !floor.enabled || !floor.gameObject.activeInHierarchy) return false;
            var hull = ship.transform;
            var data = ship.Definition.Data;
            float height = sloop ? data.maxHullHeight + .45f : data.lowerDeck + .14f;
            float depth = sloop ? height - data.mainDeck + .14f : .28f;
            var aisle = sloop ? SloopAisle : BrigAisle;
            Physics.SyncTransforms();
            for (int i = 0; i < 12; i++)
            {
                float x = UnityEngine.Random.Range(aisle.xMin, aisle.xMax);
                if (UnityEngine.Random.value < .5f) x = -x;
                float z = UnityEngine.Random.Range(aisle.yMin, aisle.yMax);
                if (TryStand(hull, floor, new Vector3(x, height, z), depth, sloop, out foot)) return true;
            }

            // Even if random draws keep landing on a temporary obstruction,
            // search across both aisles and validate every fallback the same way.
            int rows = sloop ? Mathf.CeilToInt(aisle.height / .35f) + 1 : 5;
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < 5; column++)
            {
                float z = Mathf.Lerp(aisle.yMin, aisle.yMax, (float)row / (rows - 1));
                float x = Mathf.Lerp(aisle.xMin, aisle.xMax, column / 4f);
                if (TryStand(hull, floor, new Vector3(x, height, z), depth, sloop, out foot) ||
                    TryStand(hull, floor, new Vector3(-x, height, z), depth, sloop, out foot)) return true;
            }
            return false;
        }

        static bool TryStand(Transform hull, MeshCollider floor, Vector3 local, float depth, bool avoidCrew, out Vector3 foot)
        {
            foot = default;
            var up = hull.up;
            var origin = hull.TransformPoint(local);
            if (!floor.Raycast(new Ray(origin, -up), out var hit, depth) ||
                Vector3.Dot(hit.normal, up) < .95f) return false;

            var standing = hit.point + up * (2f * CrewPlayer.SkinWidth);
            var bottom = standing + up * CrewPlayer.BodyRadius;
            var top = standing + up * (CrewPlayer.BodyHeight - CrewPlayer.BodyRadius);
            if (Physics.CheckCapsule(bottom, top, CrewPlayer.BodyRadius,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            // Living sailors use the Ignore Raycast layer, including boarders.
            // The previous sailor's hurtbox is visible to the next search after SyncTransforms.
            if (avoidCrew && Physics.CheckCapsule(bottom, top, CrewPlayer.BodyRadius,
                    Physics.IgnoreRaycastLayer, QueryTriggerInteraction.Collide)) return false;
            foot = hull.InverseTransformPoint(standing);
            return true;
        }
    }
}
