using UnityEngine;

namespace Galleon
{
    public sealed partial class CrewMate
    {
        bool fetchingAmmo;
        CannonAmmo carriedAmmo;
        internal CannonAmmo CarriedAmmo => carriedAmmo;

        // The reservation remains on the gun while its loader walks both legs.
        bool TickGunSupply(float dt)
        {
            if (ship.IsGunSubmerged(JobIndex))
            {
                ClearJob();
                return true;
            }
            if (ship.IsLoaded(JobIndex))
            {
                if (fetchingAmmo)
                {
                    if (!paths.TryRoute(transform.localPosition, workFoot, route)) { ClearJob(); return true; }
                    step = 0;
                }
                fetchingAmmo = false;
                carriedAmmo = CannonAmmo.None;
                progress = 0d;
                return false;
            }
            if (!fetchingAmmo && carriedAmmo == CannonAmmo.None)
            {
                if (!RouteToAmmoBox()) { ClearJob(); return true; }
                fetchingAmmo = true;
            }
            if (step < route.Count)
            {
                Walk(dt);
                return true;
            }
            if (fetchingAmmo)
            {
                if (!paths.TryRoute(transform.localPosition, workFoot, route)) { ClearJob(); return true; }
                carriedAmmo = ship.GetGunLoad(JobIndex) == CannonAmmo.None
                    ? CannonAmmo.Powder : ship.Company.ChooseShot(JobIndex);
                fetchingAmmo = false;
                step = 0;
                sailor.PoseCarry(carriedAmmo, false, phase, dt);
                return true;
            }
            sailor.Face(Heading(workFacing), true, dt);
            sailor.PoseCarry(carriedAmmo, false, phase, dt);
            progress += dt;
            if (progress + .000001d < CrewPlayer.CannonLoadSeconds) return true;
            ship.TryLoad(JobIndex, carriedAmmo, this);
            progress = 0d;
            carriedAmmo = CannonAmmo.None;
            return true;
        }

        bool RouteToAmmoBox()
        {
            var stands = ship.Rig.AmmoBoxStands;
            float best = float.PositiveInfinity;
            Vector3 goal = default;
            foreach (var stand in stands)
            {
                if (!stand) continue;
                Vector3 foot = ship.transform.InverseTransformPoint(stand.position);
                float distance = paths.WalkingDistance(transform.localPosition, foot);
                if (distance >= best) continue;
                best = distance;
                goal = foot;
            }
            if (float.IsPositiveInfinity(best) || !paths.TryRoute(transform.localPosition, goal, route)) return false;
            step = 0;
            return true;
        }
    }
}
