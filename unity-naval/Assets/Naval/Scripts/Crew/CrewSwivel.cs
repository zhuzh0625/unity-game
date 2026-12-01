using UnityEngine;

namespace Galleon
{
    public sealed partial class CrewPlayer
    {
        internal bool IsSwivelAiming => occupied && active.role == Role.Swivel;
        internal int AimedSwivelIndex => IsSwivelAiming ? active.index : -1;

        void ReadSwivelAim(int index)
        {
            var gun = ship.Rig.SwivelGuns[index];
            Vector3 direction = ship.transform.InverseTransformDirection(gun.Muzzle.forward);
            gunYaw = Mathf.DeltaAngle(gun.RestYawDegrees, Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
            gunPitch = Mathf.Atan2(direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg;
        }

        void OperateSwivel(CrewCommand command)
        {
            var gun = ship.Rig.SwivelGuns[active.index];
            gunYaw = Mathf.Clamp(gunYaw + command.Look.x * .16f, gun.MinYawDegrees, gun.MaxYawDegrees);
            gunPitch = Mathf.Clamp(gunPitch + command.Look.y * .12f, gun.MinPitchDegrees, gun.MaxPitchDegrees);
            gun.AimLocal(gunYaw, gunPitch);
            if (command.AttackPressed)
                ship.TryFireSwivel(active.index, this);
            string status = ship.IsSwivelReady(active.index)
                ? "左键 发射小型炮弹" : $"自动装填 {Mathf.CeilToInt(ship.SwivelReloadRemaining(active.index))} 秒";
            Prompt = "鼠标 瞄准    " + status + "    E 离开";
        }
    }
}
