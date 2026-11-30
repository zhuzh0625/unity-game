using UnityEngine;

namespace Galleon
{
    public sealed partial class NavalShip
    {
        internal const float GrappleRange = 50f;
        internal const float GrappleReloadSeconds = 10f;
        const float BoardingClosingSpeed = 1.5f; // Relative motion of both hulls, in metres per second.
        const float BoardingTurnSpeed = 6.25f; // Degrees per second toward parallel headings.
        GrappleTether outgoingHook;
        GrappleTether boardingLink;
        readonly RaycastHit[] hookContacts = new RaycastHit[16];
        double grappleReadyAt;
        double nextGrappleSearch;

        public bool IsBoarding => boardingLink != null;
        public NavalShip BoardingOpponent => IsBoarding ? boardingLink.Other(this) : null;
        public bool BoardingAlongside => IsBoarding && boardingLink.Alongside;
        public Vector3 HookPosition => IsBoarding ? boardingLink.HitPosition : transform.position;
        public Vector3 BoardingAnchor => IsBoarding && boardingLink.Source == this
            ? boardingLink.Muzzle.position : HookPosition;
        public bool GrappleInFlight => outgoingHook && !IsBoarding;
        public bool GrappleReady => IsSolid(this) && !IsBoarding && !outgoingHook && Time.timeAsDouble >= grappleReadyAt;
        internal float GrappleReloadRemaining => Mathf.Max(0f, (float)(grappleReadyAt - Time.timeAsDouble));
        internal bool HasGrappleOnSwivel(int index) =>
            (outgoingHook && outgoingHook.SwivelIndex == index) ||
            (boardingLink && boardingLink.Source == this && boardingLink.SwivelIndex == index);

        void ReloadGrapple()
        {
            grappleReadyAt = Time.timeAsDouble + GrappleReloadSeconds;
            nextGrappleSearch = 0d;
        }

        internal bool TryLaunchAIGrapple()
        {
            if (GrappleInFlight) return true;
            if (!GrappleReady || Time.timeAsDouble < nextGrappleSearch || (Company && Company.PlayerSwivelIndex >= 0))
                return false;
            nextGrappleSearch = Time.timeAsDouble + .18d;
            return TryFireAtEnemy();
        }

        internal bool TryFireAimedGrapple(int index, CrewPlayer player)
        {
            if (!GrappleReady || !player || player.AllegianceShip != this || player.AimedSwivelIndex != index ||
                (uint)index >= Rig.SwivelGuns.Length) return false;
            return LaunchGrapple(index, player);
        }

        bool TryFireAtEnemy()
        {
            int bestIndex = -1;
            Vector3 bestDirection = default;
            float bestDistanceSquared = float.PositiveInfinity;
            var vessels = IsFleetShip ? FleetShips : shorelineWorld ? shorelineWorld.Ships : null;
            if (vessels == null) return false;
            foreach (var target in vessels)
            {
                if (!CanHook(target)) continue;
                float reach = GrappleRange + footprint.Radius + target.footprint.Radius;
                if ((target.centre - centre).sqrMagnitude > reach * reach) continue;
                for (int i = 0; i < Rig.SwivelGuns.Length; i++)
                {
                    var gun = Rig.SwivelGuns[i];
                    var origin = gun.Pivot.position;
                    var local = target.transform.InverseTransformPoint(origin);
                    // Aim into the planking abreast of this swivel, compensating for drop
                    // from the actual muzzle after the barrel turns about its two pivots.
                    float z = Mathf.Clamp(local.z, target.Definition.Length * .12f, target.Definition.Length * .88f);
                    float y = target.Definition.Data.mainDeck - .24f;
                    Vector3 aim = target.transform.TransformPoint(0f, y, z);
                    if (!FacesOutboard(i, aim - origin) ||
                        !GrappleTether.TryGetLaunchDirection(origin, aim, out var direction) ||
                        !GrappleTether.TryGetLaunchDirection(gun.MuzzleAtAim(direction), aim, out direction)) continue;
                    Vector3 muzzle = gun.MuzzleAtAim(direction);
                    if (!GrappleTether.TryFindContact(this, muzzle, direction, out var hit, out var struck) ||
                        struck != target) continue;
                    float distanceSquared = (hit.point - muzzle).sqrMagnitude;
                    if (distanceSquared >= bestDistanceSquared) continue;
                    bestDistanceSquared = distanceSquared;
                    bestIndex = i;
                    bestDirection = direction;
                }
            }
            if (bestIndex < 0) return false;
            var gunner = Company?.GrappleGunner(bestIndex);
            return gunner && TryFireGrapple(bestIndex, bestDirection, gunner);
        }

        bool CanHook(NavalShip other) => IsSolid(other) && other != this &&
            other.IsPirate != IsPirate && !other.IsBoarding;

        bool FacesOutboard(int index, Vector3 direction)
        {
            float side = Mathf.Sign(Rig.transform.InverseTransformPoint(Rig.SwivelGuns[index].Pivot.position).x);
            return side * Vector3.Dot(transform.right, direction) >= 0f;
        }

        internal bool TryFireGrapple(int index, Vector3 direction, CrewDamageTarget gunner = null)
        {
            if (!GrappleReady || (uint)index >= Rig.SwivelGuns.Length || direction.sqrMagnitude < .0001f ||
                !FacesOutboard(index, direction)) return false;
            Rig.SwivelGuns[index].Aim(direction);
            return LaunchGrapple(index, gunner);
        }

        bool LaunchGrapple(int index, CrewDamageTarget gunner)
        {
            outgoingHook = GrappleTether.Launch(this, index, gunner);
            NavalAudio.Effect(NavalSound.Cannon, outgoingHook.Origin, this);
            return true;
        }

        internal bool CastHook(Vector3 origin, Vector3 direction, float distance, out RaycastHit contact, out NavalShip struck)
        {
            contact = default;
            struck = null;
            float nearest = float.PositiveInfinity;
            var hits = hookContacts;
            int count = Physics.RaycastNonAlloc(origin, direction, hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == hits.Length)
            {
                hits = Physics.RaycastAll(origin, direction, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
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
            if (!IsSolid(this) || IsBoarding || !CanHook(target) || (uint)index >= Rig.SwivelGuns.Length) return false;
            if (outgoingHook && outgoingHook.SwivelIndex != index) return false;
            Vector3 origin = outgoingHook ? outgoingHook.Origin : Rig.SwivelGuns[index].Muzzle.position;
            if ((worldHit - origin).sqrMagnitude > GrappleRange * GrappleRange + .0001f) return false;

            var link = outgoingHook ? outgoingHook : GrappleTether.Launch(this, index);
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
            SailStep = 0;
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
            ReloadGrapple();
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
