using UnityEngine;

namespace Galleon
{
    internal sealed class CannonBallVisual : MonoBehaviour
    {
        const float Speed = 185f;
        NavalShip source;
        Vector3 destination;

        // Impact is resolved by the weapon. These small shot meshes follow the same ray or sector.
        internal static void Emit(NavalShip ship, Vector3 origin, Vector3 end, float diameter)
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "Small shot";
            ball.GetComponent<Collider>().enabled = false;
            ball.GetComponent<MeshRenderer>().sharedMaterial = NavalWorld.ShotMaterial;
            ball.transform.position = origin;
            ball.transform.localScale = Vector3.one * diameter;
            var flight = ball.AddComponent<CannonBallVisual>();
            flight.source = ship;
            flight.destination = end;
        }

        void Update()
        {
            if (!source || !source.gameObject.activeInHierarchy || transform.position == destination)
            {
                Destroy(gameObject);
                return;
            }
            transform.position = Vector3.MoveTowards(transform.position, destination, Speed * Time.deltaTime);
        }
    }
}
