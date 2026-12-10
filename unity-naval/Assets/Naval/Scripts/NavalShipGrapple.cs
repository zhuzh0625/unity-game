using UnityEngine;

namespace Galleon
{
    public sealed partial class NavalShip
    {
        internal const float GrappleRange = 50f;
        const float BoardingClosingSpeed = 1.5f; // Relative motion of both hulls, in metres per second.
        const float BoardingTurnSpeed = 6.25f; // Degrees per second toward parallel headings.
        GrappleTether outgoingHook;
        GrappleTether boardingLink;
        readonly RaycastHit[] hookContacts = new RaycastHit[16];

        public bool IsBoarding => boardingLink != null;
        public NavalShip BoardingOpponent => IsBoarding ? boardingLink.Other(this) : null;
        public bool BoardingAlongside => IsBoarding && boardingLink.Alongside;
        public Vector3 HookPosition => IsBoarding ? boardingLink.HitPosition : transform.position;
        public Vector3 BoardingAnchor => IsBoarding && boardingLink.Source == this
            ? boardingLink.Muzzle.position : HookPosition;
        public bool GrappleInFlight => outgoingHook && !IsBoarding;
        public int LoadedGrappleGun => loaded == null ? -1 : System.Array.IndexOf(loaded, CannonAmmo.Grapple);
        public bool GrappleReady => IsSolid(this) && !IsBoarding && !outgoingHook;

        bool CanHook(NavalShip other) => IsSolid(other) && other != this &&
            other.IsPirate != IsPirate && !other.IsBoarding;

        internal bool TryAimGrappleAt(int index, NavalShip target, out Vector2 angles)
        {
            angles = default;
            if (!HasGun(index) || !GrappleReady || !CanHook(target)) return false;
            var gun = Rig.Guns[index];
            Vector3 origin = Rig.GunMuzzles[index].position;
            float reach = GrappleRange + target.footprint.Radius;
            if ((target.centre - new Vector2(origin.x, origin.z)).sqrMagnitude > reach * reach) return false;
            var local = target.transform.InverseTransformPoint(origin);
            float z = Mathf.Clamp(local.z, target.Definition.Length * .12f, target.Definition.Length * .88f);
            float y = Mathf.Clamp(local.y, target.Definition.DryDraft, target.Definition.Data.mainDeck - .24f);
            float x = Mathf.Sign(local.x) * target.Definition.HalfBreadth(z, y) * .94f;
            Vector3 aim = target.transform.TransformPoint(x, y, z);
            if (!GrappleTether.TryGetLaunchDirection(origin, aim, out var direction)) return false;
            var heading = gun.InverseTransformDirection(direction);
            angles = new Vector2(Mathf.Atan2(heading.x, heading.z),
                Mathf.Atan2(heading.y, new Vector2(heading.x, heading.z).magnitude)) * Mathf.Rad2Deg;
            // At the edge of the gun arc the centre point can be unreachable while planking is in reach.
            angles = new Vector2(Mathf.Clamp(angles.x, -MaxGunYaw, MaxGunYaw),
                Mathf.Clamp(angles.y, MinGunPitch, MaxGunPitch));
            return GrappleTether.TryFindContact(this, origin, ShotDirection(gun, angles.x, angles.y),
                out _, out var struck) && struck == target;
        }

        internal bool CastHook(Vector3 origin, Vector3 direction, float distance, out RaycastHit contact, out NavalShip struck)
        {
            contact = default;
            struck = null;
            float nearest = float.PositiveInfinity;
            var hits = hookContacts;
            const int mask = Physics.DefaultRaycastLayers & GalleonRig.ProjectileMask;
            int count = Physics.RaycastNonAlloc(origin, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
            if (count == hits.Length)
            {
                hits = Physics.RaycastAll(origin, direction, distance, mask, QueryTriggerInteraction.Ignore);
                count = hits.Length;
            }
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.distance >= nearest || hit.collider is CharacterController) continue;
                var vessel = hit.collider.GetComponentInParent<NavalShip>();
                if (vessel == this || (vessel && !IsSolid(vessel))) continue;
                if (!vessel && !hit.collider.TryGetComponent<NavalIsland>(out _)) continue;
                nearest = hit.distance;
                contact = hit;
                struck = vessel;
            }
            return !float.IsPositiveInfinity(nearest);
        }

        internal bool TryAttachGrapple(NavalShip target, int index, Vector3 worldHit, Vector3 hitNormal)
        {
            var link = outgoingHook;
            if (!link || link.GunIndex != index || !IsSolid(this) || IsBoarding || !CanHook(target)) return false;
            if ((worldHit - link.Origin).sqrMagnitude > GrappleRange * GrappleRange + .0001f) return false;

            if (target.outgoingHook) target.outgoingHook.Miss();
            outgoingHook = null;
            boardingLink = target.boardingLink = link;
            link.Attach(target, worldHit, hitNormal);
            NavalAudio.Effect(NavalSound.HookImpact, worldHit, this, target);
            StopForBoarding();
            target.StopForBoarding();
            Company?.BeginBoarding();
            target.Company?.BeginBoarding();
            return true;
        }

        void StopForBoarding()
        {
            CancelIgnitions();
            ResetSailOrders(0);
            Speed = driveSpeed = requestedHelm = Rudder = 0f;
            Rig.SetWheel(0f);
        }

        public bool TryDetachGrapple() => TryDetachGrapple(null);

        internal bool TryDetachGrapple(CrewDamageTarget worker)
        {
            if (!boardingLink) return false;
            boardingLink.Release();
            worker?.Score?.AddPoints(100);
            return true;
        }

        internal void ClearGrapple(GrappleTether link)
        {
            if (outgoingHook == link) outgoingHook = null;
            if (boardingLink == link) boardingLink = null;
        }

        internal void RetireGrapple()
        {
            if (boardingLink) boardingLink.Release();
            if (outgoingHook) outgoingHook.Release();
        }

        // Move the amidships pivots symmetrically. Opposite headings can stay opposite, so a
        // bow-to-stern boarding does not spin one ship through the other on the way alongside.
        internal bool DrawAlongside(NavalShip target, float targetCourse, float side, float dt)
        {
            target.Course = Mathf.Repeat(Mathf.MoveTowardsAngle(target.Course, targetCourse, BoardingTurnSpeed * dt), 360f);
            Vector2 heading = Heading();
            Vector2 right = new(heading.y, -heading.x);
            float separation = .5f * (Definition.Beam + target.Definition.Beam) + .35f;
            Vector2 goal = right * (side * separation);
            Vector2 current = target.centre - centre;
            Vector2 halfStep = .5f * (Vector2.MoveTowards(current, goal, BoardingClosingSpeed * dt) - current);
            centre -= halfStep;
            target.centre += halfStep;
            if (footprint.Overlap(centre, Course, target.footprint, target.centre, target.Course, out var shift))
            {
                centre += shift * .5f;
                target.centre -= shift * .5f;
            }
            // Translate the whole pair off a shore so the line cannot pull either hull ashore.
            Vector2 before = centre;
            SeparateShore();
            target.centre += centre - before;
            before = target.centre;
            target.SeparateShore();
            centre += target.centre - before;
            return Mathf.Abs(Mathf.DeltaAngle(target.Course, targetCourse)) < .2f &&
                (target.centre - centre - goal).sqrMagnitude < .04f;
        }
    }
}
