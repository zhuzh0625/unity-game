using UnityEngine;
using Role = Galleon.CrewPlayer.Role;

namespace Galleon
{
    public sealed partial class ShipCompany
    {
        int hookGun = -1;
        NavalShip hookTarget;
        CrewDamageTarget[] swivelTargets;

        void ChooseHookGun(bool opposing)
        {
            if (opposing && ship.GrappleReady)
            {
                int loaded = ship.LoadedGrappleGun;
                if (loaded >= 0)
                {
                    hookGun = FindHookTarget(loaded, out hookTarget) ? loaded : -1;
                    return;
                }
                if (FindHookTarget(hookGun, out hookTarget)) return;
                for (int i = 0; i < gunWork.Length; i++)
                {
                    if (!FindHookTarget(i, out hookTarget)) continue;
                    hookGun = i;
                    return;
                }
                // At the end of a long approach the entire battery can already
                // hold round shot. Fire one of those rounds and keep that gun for the hook.
                for (int i = 0; i < gunWork.Length; i++)
                {
                    if (ship.GetGunLoad(i) != CannonAmmo.Round || !FindHookTarget(i, out hookTarget, true)) continue;
                    hookGun = i;
                    return;
                }
            }
            hookGun = -1;
            hookTarget = null;
        }

        bool FindHookTarget(int index, out NavalShip target, bool allowRound = false)
        {
            target = null;
            if (index < 0 || PlayerUses(Role.Gun, index) || ship.IsGunSubmerged(index) ||
                (ship.IsLoaded(index) && ship.GetGunLoad(index) != CannonAmmo.Grapple && !allowRound)) return false;
            if (CanHookFromGun(index, enemy) && (!allowRound || TryAimAtShip(index, enemy, out _))) target = enemy;
            else if (ship.IsFleetShip)
            {
                foreach (var vessel in ship.FleetShips)
                {
                    if (vessel == enemy || !CanHookFromGun(index, vessel) ||
                        (allowRound && !TryAimAtShip(index, vessel, out _))) continue;
                    target = vessel;
                    break;
                }
            }
            return target;
        }

        bool CanHookFromGun(int index, NavalShip target)
        {
            if (!IsLiveEnemy(target) || !ship.Rig.GunMuzzles[index]) return false;
            float reach = NavalShip.GrappleRange + target.Definition.Length;
            return (Centre(target) - ship.Rig.GunMuzzles[index].position).sqrMagnitude <= reach * reach &&
                ship.TryAimGrappleAt(index, target, out _);
        }

        void StaffHookGun(GunWork priority)
        {
            if (hookGun < 0 || gunWork[hookGun] != priority) return;
            if (Staff(Role.Gun, hookGun, CrewDuty.Gunner, ship.Rig.Guns[hookGun]))
                reservedGuns[hookGun] = true;
        }

        internal CannonAmmo ChooseShot(int gun)
        {
            if (gun == hookGun && ship.CanLoad(gun, CannonAmmo.Grapple) && CanHookFromGun(gun, hookTarget)) return CannonAmmo.Grapple;
            if (KeepsRoundShot(gun)) return CannonAmmo.Round;
            var opponent = ship.IsFleetShip ? fleetGunTargets[gun] : enemy;
            return FindGrapeAim(gun, opponent, out _) ? CannonAmmo.Grape : CannonAmmo.Round;
        }

        bool KeepsRoundShot(int gun)
        {
            // Keep a conventional shot available if the close-range opponent sails away.
            // Leave the sole gun on a side available for the boarding order.
            int reserve = -1, count = 0;
            for (int i = gunWork.Length - 1; i >= 0; i--)
            {
                if (GunSide(i) != GunSide(gun) || !ship.Rig.Guns[i] || ship.IsGunSubmerged(i) || PlayerUses(Role.Gun, i)) continue;
                count++;
                if (i != hookGun && reserve < 0) reserve = i;
            }
            return count > 1 && reserve == gun;
        }

        bool TryAimAmmunition(int gun, NavalShip target, out Vector2 angles)
        {
            switch (ship.GetGunLoad(gun))
            {
                case CannonAmmo.Grapple:
                    return ship.TryAimGrappleAt(gun, target, out angles);
                case CannonAmmo.Grape:
                    return FindGrapeAim(gun, target, out angles);
                case CannonAmmo.Powder:
                case CannonAmmo.None:
                    if (gun == hookGun && target == hookTarget && ship.TryAimGrappleAt(gun, target, out angles)) return true;
                    if (FindGrapeAim(gun, target, out angles)) return true;
                    break;
            }
            return TryAimAtShip(gun, target, out angles);
        }

        static Vector3 Chest(CrewDamageTarget person) => person.CombatFoot + person.transform.up * 1.05f;

        bool FindGrapeAim(int gun, NavalShip target, out Vector2 angles)
        {
            angles = default;
            if (!IsLiveEnemy(target) || !target.Company) return false;
            var barrel = ship.Rig.GunMuzzles[gun];
            float reach = NavalShip.GrapeRange + target.Definition.Length;
            if ((Centre(target) - barrel.position).sqrMagnitude > reach * reach) return false;
            var crew = target.Company;
            for (int i = -1; i < crew.mates.Count; i++)
            {
                CrewDamageTarget person = i < 0 ? crew.playerMember : crew.mates[i];
                if (!person || !person.isActiveAndEnabled || person.Health <= 0) continue;
                Vector3 point = Chest(person);
                Vector3 local = barrel.InverseTransformDirection(point - barrel.position);
                float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -NavalShip.MaxGunYaw, NavalShip.MaxGunYaw);
                float pitch = Mathf.Clamp(Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg,
                    NavalShip.MinGunPitch, NavalShip.MaxGunPitch);
                if (!NavalShip.InGrapeSector(barrel.position, NavalShip.ShotDirection(barrel, yaw, pitch), point)) continue;
                angles = new Vector2(yaw, pitch);
                return true;
            }
            return false;
        }

        void StaffReadySwivels()
        {
            var guns = ship.Rig.SwivelGuns;
            swivelTargets ??= new CrewDamageTarget[guns.Length];
            for (int i = 0; i < guns.Length; i++)
            {
                swivelTargets[i] = null;
                if (!ship.IsSwivelReady(i) || PlayerUses(Role.Swivel, i)) continue;
                if (ship.IsFleetShip)
                {
                    foreach (var opponent in ship.FleetShips)
                    {
                        swivelTargets[i] = FindSwivelTarget(i, opponent);
                        if (swivelTargets[i]) break;
                    }
                }
                else swivelTargets[i] = FindSwivelTarget(i, enemy);
                if (swivelTargets[i]) Staff(Role.Swivel, i, CrewDuty.Gunner, guns[i].Station);
            }
        }

        CrewDamageTarget FindSwivelTarget(int index, NavalShip opponent)
        {
            if (!IsLiveEnemy(opponent) || !opponent.Company) return null;
            var crew = opponent.Company;
            var pivot = ship.Rig.SwivelGuns[index].Pivot;
            float reach = NavalShip.SwivelRange + 1f + opponent.Definition.Length;
            if ((Centre(opponent) - pivot.position).sqrMagnitude > reach * reach) return null;
            for (int i = -1; i < crew.mates.Count; i++)
            {
                CrewDamageTarget person = i < 0 ? crew.playerMember : crew.mates[i];
                if (TrySwivelAim(index, person, null, out _)) return person;
            }
            return null;
        }

        bool TrySwivelAim(int index, CrewDamageTarget person, CrewMate operatorCrew, out Vector2 angles)
        {
            angles = default;
            if (!person || !person.isActiveAndEnabled || person.Health <= 0) return false;
            var gun = ship.Rig.SwivelGuns[index];
            Vector3 point = Chest(person);
            Vector3 direction = point - gun.Pivot.position;
            Vector3 muzzle = gun.MuzzleAtAim(direction);
            direction = point - muzzle;
            if (direction.sqrMagnitude > NavalShip.SwivelRange * NavalShip.SwivelRange) return false;
            Vector3 local = gun.Pivot.parent.InverseTransformDirection(direction);
            angles = new Vector2(Mathf.DeltaAngle(gun.RestYawDegrees, Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg),
                Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg);
            if (angles.x < gun.MinYawDegrees || angles.x > gun.MaxYawDegrees ||
                angles.y < gun.MinPitchDegrees || angles.y > gun.MaxPitchDegrees) return false;
            return ship.TraceSwivel(gun.MuzzleAtAim(direction), direction.normalized, operatorCrew) == person;
        }

        internal void FireReadySwivel(CrewMate gunner)
        {
            int index = gunner.JobIndex;
            if (swivelTargets == null || PlayerUses(Role.Swivel, index) || !ship.IsSwivelReady(index) ||
                !TrySwivelAim(index, swivelTargets[index], gunner, out var aim)) return;
            ship.Rig.SwivelGuns[index].AimLocal(aim.x, aim.y);
            if (ship.TryFireSwivel(index, gunner)) nextPlan = 0f;
        }
    }
}
