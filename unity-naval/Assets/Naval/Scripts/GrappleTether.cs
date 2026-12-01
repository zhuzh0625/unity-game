using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Galleon
{
    [DefaultExecutionOrder(510)]
    internal sealed class GrappleTether : MonoBehaviour
    {
        internal NavalShip Source { get; private set; }
        internal int GunIndex { get; private set; }
        internal CrewDamageTarget Operator { get; private set; }
        internal TrailRenderer FlightTrail { get; private set; }
        internal Transform Muzzle => Source.Rig.GunMuzzles[GunIndex];
        internal Vector3 Origin { get; private set; }
        internal bool Alongside { get; private set; }
        internal Vector3 HitPosition => target ? target.transform.TransformPoint(localHit) : transform.position;
        internal NavalShip Other(NavalShip ship) => ship == Source ? target : Source;
        NavalShip target;
        SailorScore operatorScore;
        CannonShotFeedback feedback;
        Vector3 velocity, localHit, localNormal, tip;
        float flightTime, targetCourse, side;
        bool released;
        LineRenderer rope;
        internal const float FlightSpeed = 40f;
        const float FlightStep = .05f;
        const float MaxFlightSeconds = 8f;
        const float MaxUnderwaterDepth = 6f;
        const float EyeOffset = .50f;
        static Mesh hookMesh;

        internal static GrappleTether Launch(NavalShip source, int index, Vector3 direction, CrewDamageTarget gunner, CannonShotFeedback feedback)
        {
            var obj = new GameObject("Grappling hook", typeof(MeshFilter), typeof(MeshRenderer));
            var link = obj.AddComponent<GrappleTether>();
            link.Source = source;
            link.GunIndex = index;
            link.Operator = gunner;
            link.feedback = feedback;
            link.operatorScore = gunner ? gunner.Score : null;
            link.Origin = link.tip = link.Muzzle.position;
            link.velocity = direction * FlightSpeed;
            obj.transform.SetParent(source.transform, false);
            obj.transform.SetPositionAndRotation(link.Origin, Quaternion.LookRotation(-direction));
            if (!hookMesh) hookMesh = BuildHookMesh();
            obj.GetComponent<MeshFilter>().sharedMesh = hookMesh;
            obj.GetComponent<MeshRenderer>().sharedMaterial = NavalWorld.HookMaterial;
            var trailObject = new GameObject("Grapple flight trail");
            trailObject.transform.SetParent(obj.transform, false);
            link.FlightTrail = trailObject.AddComponent<TrailRenderer>();
            link.FlightTrail.sharedMaterial = NavalWorld.HookMaterial;
            link.FlightTrail.emitting = true;
            link.FlightTrail.time = .18f;
            link.FlightTrail.startWidth = .17f;
            link.FlightTrail.endWidth = .012f;
            link.FlightTrail.minVertexDistance = .08f;
            link.FlightTrail.generateLightingData = true;
            link.FlightTrail.shadowCastingMode = ShadowCastingMode.Off;
            link.FlightTrail.receiveShadows = false;
            var ropeObject = new GameObject("Grapple rope");
            ropeObject.transform.SetParent(obj.transform, false);
            link.rope = ropeObject.AddComponent<LineRenderer>();
            link.rope.sharedMaterial = NavalWorld.RopeMaterial;
            link.rope.useWorldSpace = true;
            link.rope.widthMultiplier = .065f;
            link.rope.numCapVertices = 2;
            link.rope.positionCount = 9;
            link.DrawRope();
            return link;
        }

        internal void Attach(NavalShip other, Vector3 worldHit, Vector3 normal)
        {
            if (released || target) return;
            target = other;
            localHit = target.transform.InverseTransformPoint(worldHit);
            localNormal = target.transform.InverseTransformDirection(
                normal.sqrMagnitude > .001f ? normal.normalized : -velocity.normalized);
            side = Mathf.Sign(Source.Rig.transform.InverseTransformPoint(Muzzle.position).x);
            targetCourse = Source.Course;
            if (Mathf.Abs(Mathf.DeltaAngle(target.Course, targetCourse)) > 90f) targetCourse += 180f;
            FlightTrail.emitting = false;
            FlightTrail.Clear();
            FlightTrail.enabled = false;
            PoseAttached();
            DrawRope();
            if (feedback != null) feedback.Result = CannonShotResult.EnemyShip;
            operatorScore?.AddPoints(100);
        }

        internal void StepDock(float dt)
        {
            if (!Alongside) Alongside = Source.DrawAlongside(target, targetCourse, side, dt);
        }

        void Update()
        {
            if (released || target || Time.deltaTime <= 0f) return;
            if (!Source || !Source.gameObject.activeInHierarchy || Source.Flooding.IsSunk)
            {
                Release();
                return;
            }
            // Advance the hook in world space after the ship has updated its moving muzzle.
            float remaining = Time.deltaTime;
            while (remaining > .00001f)
            {
                float dt = Mathf.Min(remaining, FlightStep);
                if (TraceSegment(Source, Origin, ref tip, ref velocity, dt, out var hit, out var struck, out bool ended))
                {
                    if (!Source.TryAttachGrapple(struck, GunIndex, hit.point, hit.normal)) Miss();
                    return;
                }
                flightTime += dt;
                if (ended || flightTime >= MaxFlightSeconds)
                {
                    Miss();
                    return;
                }
                remaining -= dt;
            }
            transform.position = tip;
            if (velocity.sqrMagnitude > .00001f)
                transform.rotation = Quaternion.LookRotation(-velocity);
        }

        internal static bool TryGetLaunchDirection(Vector3 origin, Vector3 aimPoint, out Vector3 direction)
        {
            direction = default;
            Vector3 offset = aimPoint - origin;
            float distanceSquared = offset.sqrMagnitude;
            float gravity = NavalShip.ShotDrop;
            float speedTerm = FlightSpeed * FlightSpeed - gravity * offset.y;
            float discriminant = speedTerm * speedTerm - gravity * gravity * distanceSquared;
            if (distanceSquared < .00001f || speedTerm <= 0f || discriminant < 0f) return false;

            // The smaller positive root gives the low arc and works for vertical shots as well.
            float timeSquared = 2f * distanceSquared / (speedTerm + Mathf.Sqrt(discriminant));
            direction = (offset + Vector3.up * (.5f * gravity * timeSquared)).normalized;
            return true;
        }

        internal static bool TryFindContact(NavalShip source, Vector3 origin, Vector3 direction,
            out RaycastHit hit, out NavalShip struck)
        {
            hit = default;
            struck = null;
            if (direction.sqrMagnitude < .00001f) return false;
            Vector3 next = origin;
            Vector3 speed = direction.normalized * FlightSpeed;
            for (float elapsed = 0f; elapsed < MaxFlightSeconds; elapsed += FlightStep)
            {
                if (TraceSegment(source, origin, ref next, ref speed, FlightStep, out hit, out struck, out bool ended))
                    return true;
                if (ended) return false;
            }
            return false;
        }

        static bool TraceSegment(NavalShip source, Vector3 origin, ref Vector3 position, ref Vector3 speed, float dt,
            out RaycastHit hit, out NavalShip struck, out bool ended)
        {
            hit = default;
            struck = null;
            Vector3 displacement = NavalShip.ShotDisplacement(speed, dt);
            Vector3 radial = position - origin;
            const float range = NavalShip.GrappleRange;
            ended = (radial + displacement).sqrMagnitude >= range * range;
            if (ended)
            {
                // Clip the swept chord to the sphere centred on the original muzzle, including height.
                float a = displacement.sqrMagnitude;
                if (a <= .00000001f) return false;
                float b = Vector3.Dot(radial, displacement);
                float c = range * range - radial.sqrMagnitude;
                float fraction = Mathf.Clamp01((Mathf.Sqrt(Mathf.Max(0f, b * b + a * c)) - b) / a);
                displacement *= fraction;
                dt *= fraction;
            }

            float distance = displacement.magnitude;
            speed += Vector3.down * (NavalShip.ShotDrop * dt);
            if (distance > .00001f && source.CastHook(position, displacement / distance, distance, out hit, out struck))
            {
                position = hit.point;
                return true;
            }
            position += displacement;
            ended |= position.y < -MaxUnderwaterDepth;
            return false;
        }

        internal void Miss()
        {
            if (released || target) return;
            if (feedback != null) feedback.Result = CannonShotResult.Miss;
            operatorScore?.AddPoints(-20);
            Release();
        }

        void LateUpdate()
        {
            if (released) return;
            if (target)
            {
                PoseAttached();
                if (Time.deltaTime > 0f)
                {
                    bool sourceLost = Source.Company && Source.Company.LivingCrewCount == 0;
                    bool targetLost = target.Company && target.Company.LivingCrewCount == 0;
                    if (sourceLost || targetLost)
                    {
                        var other = target;
                        Release();
                        if (sourceLost) Source.Flooding.SinkFromBoarding();
                        if (targetLost) other.Flooding.SinkFromBoarding();
                        return;
                    }
                }
            }
            DrawRope();
        }

        void PoseAttached()
        {
            Vector3 normal = target.transform.TransformDirection(localNormal);
            transform.SetPositionAndRotation(HitPosition + normal * .025f, Quaternion.LookRotation(normal, target.transform.up));
        }

        void DrawRope()
        {
            Vector3 start = Muzzle.position;
            Vector3 end = transform.TransformPoint(0f, 0f, EyeOffset);
            float sag = Mathf.Min(.48f, Vector3.Distance(start, end) * .025f);
            for (int i = 0; i < rope.positionCount; i++)
            {
                float t = i / (rope.positionCount - 1f);
                rope.SetPosition(i, Vector3.Lerp(start, end, t) + Vector3.down * (4f * sag * t * (1f - t)));
            }
        }

        internal void Release()
        {
            if (released) return;
            released = true;
            if (Source) Source.ClearGrapple(this);
            if (target) target.ClearGrapple(this);
            if (target && Source)
            {
                Source.Company?.EndBoarding();
                target.Company?.EndBoarding();
            }
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        // The four curved flukes and eye share a single low-poly mesh and one draw call.
        static Mesh BuildHookMesh()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            void Tube(Vector3[] path, float[] radii)
            {
                int first = vertices.Count;
                for (int i = 0; i < path.Length; i++)
                {
                    Vector3 tangent = (path[Mathf.Min(i + 1, path.Length - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                    Vector3 across = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < .9f ? Vector3.up : Vector3.right).normalized;
                    Vector3 up = Vector3.Cross(tangent, across);
                    for (int j = 0; j < 6; j++)
                    {
                        float a = j * Mathf.PI / 3f;
                        vertices.Add(path[i] + (across * Mathf.Cos(a) + up * Mathf.Sin(a)) * radii[i]);
                        if (i == 0) continue;
                        int p = first + (i - 1) * 6 + j, q = first + (i - 1) * 6 + (j + 1) % 6;
                        triangles.Add(p); triangles.Add(q); triangles.Add(p + 6);
                        triangles.Add(q); triangles.Add(q + 6); triangles.Add(p + 6);
                    }
                }
            }
            Tube(new[] {Vector3.zero, Vector3.forward * .43f}, new[] {.052f, .038f});
            for (int i = 0; i < 4; i++)
            {
                Vector3 radial = Quaternion.AngleAxis(45f + 90f * i, Vector3.forward) * Vector3.up;
                Tube(new[] {Vector3.forward * .18f, radial * .135f + Vector3.forward * .22f,
                    radial * .235f + Vector3.forward * .15f, radial * .21f - Vector3.forward * .02f},
                    new[] {.042f, .043f, .035f, .005f});
            }
            var eye = new Vector3[13];
            var widths = new float[eye.Length];
            for (int i = 0; i < eye.Length; i++)
            {
                float a = i * Mathf.PI / 6f;
                eye[i] = new Vector3(Mathf.Sin(a) * .065f, 0f, EyeOffset + Mathf.Cos(a) * .065f);
                widths[i] = .019f;
            }
            Tube(eye, widths);
            var mesh = new Mesh { name = "Grapnel" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
