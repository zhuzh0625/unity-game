using System.Collections.Generic;
using UnityEngine;

namespace Galleon
{
    public sealed partial class NavalShip
    {
        // Bound the relative travel of the bow/stern as well as the centres during a contact step.
        const float MaxContactTravel = .12f;
        const float ContactReleaseClearance = .15f;
        HullFootprint footprint;
        NavalWorld shorelineWorld;
        ShoreHull shoreHull;
        int shoreDetourSide;
        NavalIsland lastShoreContact;
        float lastShoreContactTime;
        NavalShip contactPartner;
        readonly HashSet<NavalShip> contacts = new();
        int motionFrame = -1;
        float driveSpeed;
        Vector2 fleetMotionStart;
        bool fleetTouched;

        internal void SetContactPartner(NavalShip other)
        {
            contactPartner = other;
            other.contactPartner = this;
        }

        internal void PlaceAtSea(Vector3 centreAtSea, float course, float? seaTime = null)
        {
            foreach (var other in contacts)
                if (other) other.contacts.Remove(this);
            contacts.Clear();
            shoreDetourSide = 0;
            lastShoreContact = null;
            centre = new Vector2(centreAtSea.x, centreAtSea.z);
            Course = Mathf.Repeat(course, 360f);
            Speed = driveSpeed = Rudder = requestedHelm = 0f;
            ApplyPose(seaTime ?? Time.time);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (!Rig || Flooding.IsSunk || dt <= 0f || motionFrame == Time.frameCount) return;
            if (IsFleetShip)
            {
                AdvanceFleet(FleetShips, dt);
                return;
            }
            if (IsBoarding)
            {
                var otherShip = BoardingOpponent;
                motionFrame = otherShip.motionFrame = Time.frameCount;
                boardingLink.StepDock(dt);
                FinishMotion(dt);
                otherShip.FinishMotion(dt);
                return;
            }
            motionFrame = Time.frameCount;
            AdvanceControls(dt);
            NavalShip other = contactPartner;
            if (!other || !other.gameObject.activeInHierarchy || other.Flooding.IsSunk)
            {
                ClearCollisionContact(other);
                Vector2 startSolo = centre;
                int slices = Mathf.Max(1, Mathf.CeilToInt(ShoreTravel(dt) / MaxContactTravel));
                bool atShore = false;
                for (int i = 0; i < slices; i++)
                {
                    AdvancePosition(dt / slices);
                    atShore |= SeparateShore();
                }
                if (atShore) Speed = (centre - startSolo).magnitude / dt;
                FinishMotion(dt);
                return;
            }

            // Whichever ship updates first integrates both before the crew, camera or guns see either pose.
            bool sailing = other.isActiveAndEnabled;
            Vector2 otherCentre = other.centre;
            float otherCourse = other.Course;
            if (sailing)
            {
                other.motionFrame = Time.frameCount;
                other.AdvanceControls(dt);
            }
            else
            {
                Vector3 pivot = other.transform.TransformPoint(0f, 0f, other.Definition.PivotZ);
                otherCentre = new Vector2(pivot.x, pivot.z);
                Vector3 bow = other.transform.forward;
                otherCourse = Mathf.Atan2(bow.x, bow.z) * Mathf.Rad2Deg;
            }

            float travel = (SweepSpeed + (sailing ? other.SweepSpeed : 0f)) * dt;
            float reach = footprint.Radius + other.footprint.Radius + travel;
            bool near = (centre - otherCentre).sqrMagnitude < reach * reach;
            float shoreTravel = Mathf.Max(ShoreTravel(dt), sailing ? other.ShoreTravel(dt) : 0f);
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(near ? travel : 0f, shoreTravel) / MaxContactTravel));
            float step = dt / steps;
            float share = near ? ContactShare(other, sailing) : 0f;
            if (near) SeparateHulls(other, ref otherCentre, otherCourse, share);
            if (sailing) other.centre = otherCentre;
            Vector2 start = centre, otherStart = otherCentre;
            bool touched = false;
            for (int i = 0; i < steps; i++)
            {
                AdvancePosition(step);
                if (sailing)
                {
                    other.AdvancePosition(step);
                    otherCentre = other.centre;
                    otherCourse = other.Course;
                }
                for (int pass = 0; pass < 4; pass++)
                {
                    bool hitShip = near && SeparateHulls(other, ref otherCentre, otherCourse, share);
                    if (sailing) other.centre = otherCentre;
                    bool hitShore = SeparateShore();
                    if (sailing)
                    {
                        hitShore |= other.SeparateShore();
                        otherCentre = other.centre;
                    }
                    touched |= hitShip || hitShore;
                    if (!hitShore) break;
                }
            }

            // Penetration correction itself mints a zero-overlap frame. Wait for a real gap
            // before rearming the onset, including when both ships stop against each other.
            if (contacts.Contains(other) && !footprint.Overlap(centre, Course, other.footprint, otherCentre,
                    otherCourse, out _, ContactReleaseClearance))
                ClearCollisionContact(other);

            // The HUD reports actual motion. Keeping the helm under sail lets the captain steer off a hull.
            if (touched)
            {
                Speed = (centre - start).magnitude / dt;
                if (sailing) other.Speed = (otherCentre - otherStart).magnitude / dt;
            }
            FinishMotion(dt);
            if (sailing) other.FinishMotion(dt);
        }

        static bool IsSolid(NavalShip vessel) => vessel && vessel.Rig && vessel.gameObject.activeInHierarchy &&
            vessel.Flooding && !vessel.Flooding.IsSunk;

        // The first live ship to update steps every hull on this battlefield together.
        // Resolving pairs only after all ships have moved avoids integrating a ship once per neighbour.
        static void AdvanceFleet(IReadOnlyList<NavalShip> fleet, float dt)
        {
            for (int i = 0; i < fleet.Count; i++)
            {
                var vessel = fleet[i];
                if (!IsSolid(vessel)) continue;
                vessel.motionFrame = Time.frameCount;
                if (vessel.IsBoarding)
                {
                    if (vessel.boardingLink.Source == vessel) vessel.boardingLink.StepDock(dt);
                }
                else if (vessel.enabled) vessel.AdvanceControls(dt);
                else
                {
                    var pivot = vessel.transform.TransformPoint(0f, 0f, vessel.Definition.PivotZ);
                    vessel.centre = new Vector2(pivot.x, pivot.z);
                    var bow = vessel.transform.forward;
                    vessel.Course = Mathf.Atan2(bow.x, bow.z) * Mathf.Rad2Deg;
                }
                vessel.fleetMotionStart = vessel.centre;
                vessel.fleetTouched = false;
            }

            float nearTravel = 0f;
            for (int i = 0; i < fleet.Count; i++)
            {
                var a = fleet[i];
                if (!IsSolid(a)) continue;
                if (a.enabled) nearTravel = Mathf.Max(nearTravel, a.ShoreTravel(dt));
                for (int j = i + 1; j < fleet.Count; j++)
                {
                    var b = fleet[j];
                    if (!IsSolid(b)) continue;
                    float travel = dt * ((a.enabled ? a.SweepSpeed : 0f) + (b.enabled ? b.SweepSpeed : 0f));
                    float reach = a.footprint.Radius + b.footprint.Radius + travel;
                    if ((a.centre - b.centre).sqrMagnitude < reach * reach)
                        nearTravel = Mathf.Max(nearTravel, travel);
                }
            }
            int steps = Mathf.Max(1, Mathf.CeilToInt(nearTravel / MaxContactTravel));
            float step = dt / steps;
            for (int k = 0; k < steps; k++)
            {
                for (int i = 0; i < fleet.Count; i++)
                {
                    var vessel = fleet[i];
                    if (IsSolid(vessel) && vessel.enabled && !vessel.IsBoarding) vessel.AdvancePosition(step);
                }
                // A third hull can push an already-separated pair together again.
                for (int pass = 0; pass < fleet.Count; pass++)
                {
                    bool moved = ResolveFleetContacts(fleet);
                    for (int i = 0; i < fleet.Count; i++)
                    {
                        var vessel = fleet[i];
                        if (!IsSolid(vessel) || !vessel.enabled || vessel.IsBoarding || !vessel.SeparateShore()) continue;
                        vessel.fleetTouched = moved = true;
                    }
                    if (!moved) break;
                }
            }

            for (int i = 0; i < fleet.Count; i++)
            {
                var a = fleet[i];
                if (!IsSolid(a)) continue;
                for (int j = 0; j < fleet.Count; j++)
                {
                    var b = fleet[j];
                    if (!a.contacts.Contains(b)) continue;
                    if (!IsSolid(b) || !a.footprint.Overlap(a.centre, a.Course, b.footprint, b.centre,
                        b.Course, out _, ContactReleaseClearance))
                        a.ClearCollisionContact(b);
                }
                if (!a.enabled) continue;
                if (a.fleetTouched && !a.IsBoarding) a.Speed = (a.centre - a.fleetMotionStart).magnitude / dt;
                a.FinishMotion(dt);
            }
        }

        static bool ResolveFleetContacts(IReadOnlyList<NavalShip> fleet)
        {
            bool moved = false;
            for (int i = 0; i < fleet.Count; i++)
            {
                var a = fleet[i];
                if (!IsSolid(a)) continue;
                for (int j = i + 1; j < fleet.Count; j++)
                {
                    var b = fleet[j];
                    if (!IsSolid(b)) continue;
                    bool moveA = a.enabled && !a.IsBoarding, moveB = b.enabled && !b.IsBoarding;
                    if (!moveA && !moveB) continue;
                    float reach = a.footprint.Radius + b.footprint.Radius;
                    if ((a.centre - b.centre).sqrMagnitude >= reach * reach) continue;
                    float share = moveA ? a.ContactShare(b, moveB) : 0f;
                    if (!a.SeparateHulls(b, ref b.centre, b.Course, share)) continue;
                    a.fleetTouched = b.fleetTouched = moved = true;
                }
            }
            return moved;
        }

        float TurnRate => Rudder * Mathf.Min(driveSpeed * 3.6f, 12f);
        float SweepSpeed => driveSpeed + Mathf.Abs(TurnRate) * Mathf.Deg2Rad * footprint.Radius;

        float ShoreTravel(float dt)
        {
            if (!shorelineWorld) return 0f;
            float travel = SweepSpeed * dt;
            var islands = shorelineWorld.Islands;
            for (int i = 0; i < islands.Count; i++)
                if (islands[i].Near(centre, footprint.Radius + travel)) return travel;
            return 0f;
        }

        bool SeparateShore()
        {
            if (!shorelineWorld) return false;
            bool moved = false;
            var islands = shorelineWorld.Islands;
            for (int i = 0; i < islands.Count; i++)
            {
                var island = islands[i];
                if (!island.Near(centre, footprint.Radius)) continue;
                shoreHull ??= new ShoreHull(footprint);
                shoreHull.SetHeading(Course);
                if (!island.Separate(shoreHull, ref centre)) continue;
                moved = true;
                // At a notch the correction from a second edge can touch the first edge again.
                for (int pass = 1; pass < 5; pass++)
                    if (!island.Separate(shoreHull, ref centre)) break;
                if (island != lastShoreContact || Time.time - lastShoreContactTime > .6f)
                {
                    Vector3 land = island.transform.position;
                    Vector2 point = footprint.ClosestBoundaryPoint(centre, Course, new Vector2(land.x, land.z));
                    NavalAudio.Effect(NavalSound.Collision, new Vector3(point.x, 0f, point.y), this);
                }
                lastShoreContact = island;
                lastShoreContactTime = Time.time;
            }
            return moved;
        }

        internal float ClearShoreCourse(float desired)
        {
            if (!shorelineWorld) return desired;
            float reach = Definition.Length * 1.8f + driveSpeed * 4f;
            float width = Definition.Beam * .5f + 3f;
            // Require a little more open water before abandoning an active detour.
            if (!ShoreAhead(desired, reach, width + (shoreDetourSide == 0 ? 0f : 2f)))
            {
                shoreDetourSide = 0;
                return desired;
            }
            int side = shoreDetourSide == 0 ? 1 : shoreDetourSide;
            for (int angle = 10; angle <= 170; angle += 10)
            {
                if (!ShoreAhead(desired + side * angle, reach, width))
                {
                    shoreDetourSide = side;
                    return desired + side * angle;
                }
                if (shoreDetourSide != 0 && angle < 90) continue;
                if (!ShoreAhead(desired - side * angle, reach, width))
                {
                    shoreDetourSide = -side;
                    return desired - side * angle;
                }
            }
            return desired + side * 180f;
        }

        bool ShoreAhead(float course, float reach, float width)
        {
            float radians = course * Mathf.Deg2Rad;
            var ahead = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
            var islands = shorelineWorld.Islands;
            for (int i = 0; i < islands.Count; i++)
                if (islands[i].BlocksCourse(centre, ahead, reach, width)) return true;
            return false;
        }

        void AdvanceControls(float dt)
        {
            double now = Time.timeAsDouble;
            while (sailOrders.Count > 0 && sailOrders.Peek().due <= now)
                SailStep = sailOrders.Dequeue().step;
            Rudder = Mathf.MoveTowards(Rudder, requestedHelm, (Mathf.Abs(requestedHelm) > .01f ? 1.3f : .48f) * dt);
            float wind = Mathf.Lerp(.48f, 1f, .5f + .5f * Vector2.Dot(Heading(), new Vector2(.60f, .80f)));
            float target = SailStep * 2.9f * wind;
            driveSpeed = Mathf.MoveTowards(driveSpeed, target, dt * (Anchored ? 2f : .68f));
            Speed = driveSpeed;
        }

        Vector2 Heading()
        {
            float angle = Course * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        }

        void AdvancePosition(float dt)
        {
            Course = Mathf.Repeat(Course + TurnRate * dt, 360f);
            centre += Heading() * (driveSpeed * dt);
        }

        float ContactShare(NavalShip other, bool otherMoves)
        {
            if (!otherMoves) return 1f;
            if (Anchored != other.Anchored) return Anchored ? 0f : 1f;
            if (Anchored && (driveSpeed == 0f) != (other.driveSpeed == 0f))
                return driveSpeed == 0f ? 0f : 1f;
            // In open water the smaller hull yields more. Displaced volume is proportional to L × B × draft.
            float volume = Definition.Length * Definition.Beam * Definition.DryDraft;
            float otherVolume = other.Definition.Length * other.Definition.Beam * other.Definition.DryDraft;
            return otherVolume / (volume + otherVolume);
        }

        bool SeparateHulls(NavalShip other, ref Vector2 otherCentre, float otherCourse, float share)
        {
            if (!footprint.Overlap(centre, Course, other.footprint, otherCentre, otherCourse, out Vector2 shift))
                return false;
            // Only cancel penetration along the contact normal, retaining travel along the planking.
            centre += shift * share;
            otherCentre -= shift * (1f - share);
            if (contacts.Add(other))
            {
                other.contacts.Add(this);
                Vector2 near = footprint.ClosestBoundaryPoint(centre, Course, otherCentre);
                Vector2 far = other.footprint.ClosestBoundaryPoint(otherCentre, otherCourse, near);
                Vector2 contact = (footprint.ClosestBoundaryPoint(centre, Course, far) + far) * .5f;
                NavalAudio.Effect(NavalSound.Collision, new Vector3(contact.x, 0f, contact.y), this, other);
            }
            return true;
        }

        void ClearCollisionContact(NavalShip other)
        {
            contacts.Remove(other);
            if (other) other.contacts.Remove(this);
        }
    }
}
