using UnityEngine;

namespace Galleon
{
    public sealed partial class CrewPlayer
    {
        internal CannonAmmo CarriedAmmo { get; private set; }
        int reservedGun = -1;
        double reserveUntil;

        internal bool ReservesGun(NavalShip owner, int index) => ship == owner && reservedGun == index &&
            !IsDead && !owner.IsBoarding && Time.timeAsDouble < reserveUntil && owner.GetGunLoad(index) == CannonAmmo.Powder;

        void ClearAmmunition()
        {
            CarriedAmmo = CannonAmmo.None;
            reservedGun = -1;
        }

        internal static string AmmoName(CannonAmmo item) => item switch
        {
            CannonAmmo.Powder => "火药",
            CannonAmmo.Round => "圆弹",
            CannonAmmo.Grape => "葡萄弹",
            CannonAmmo.Grapple => "钩爪",
            _ => "空炮"
        };

        string MissingSupply(int gun)
        {
            if (ship.GetGunLoad(gun) != CannonAmmo.Powder) return "空炮 · 到弹药箱取火药";
            if (CarriedAmmo == CannonAmmo.Grapple && !ship.CanLoad(gun, CarriedAmmo)) return "本船钩爪已占用，可换弹";
            return "已装火药 · 到弹药箱取弹";
        }

        void TakeSupply(CannonAmmo item)
        {
            if (item is CannonAmmo.Powder or CannonAmmo.Round or CannonAmmo.Grape or CannonAmmo.Grapple)
            {
                CarriedAmmo = item;
                FinishWork("已取" + AmmoName(item) + "，前往舷炮");
                return;
            }
            Prompt = "1 火药    2 圆弹    3 葡萄弹    4 钩爪    E 离开";
        }

        void OperateBroadside(CrewCommand command, float dt, float elapsed)
        {
            int gun = active.index;
            if (ship.CanLoad(gun, CarriedAmmo))
            {
                string name = AmmoName(CarriedAmmo);
                Prompt = "正在装填" + name + "    E 中断";
                if (!AdvanceWork(CannonLoadSeconds, elapsed))
                {
                    workPhase = Mathf.Repeat(workPhase + dt * 1.35f, 1f);
                    return;
                }
                CannonAmmo inserted = CarriedAmmo;
                HoldProgress = 0f;
                if (!ship.TryLoad(gun, inserted, this)) return;
                CarriedAmmo = CannonAmmo.None;
                lastGunShot = null;
                if (inserted == CannonAmmo.Powder)
                {
                    // Keep the primed gun available for the player's trip back to the ammunition box.
                    reservedGun = gun;
                    reserveUntil = Time.timeAsDouble + 60d;
                    FinishWork("火药已装好，到弹药箱取弹");
                    return;
                }
                reservedGun = -1;
                sightAmmo = inserted;
                Prompt = name + "已装好    左键 发射    E 离开";
                return;
            }

            HoldProgress = 0f;
            gunYaw = Mathf.Clamp(gunYaw + command.Look.x * .10f + command.Move.x * dt * 24f, -24f, 24f);
            gunPitch = Mathf.Clamp(gunPitch + command.Look.y * .085f + command.Move.y * dt * 18f,
                -5f, NavalShip.MaxGunPitch);
            if (command.FirePressed && ship.CanFire(gun))
            {
                var feedback = new CannonShotFeedback();
                if (ship.IgniteBroadside(gun, gunYaw, gunPitch, this, feedback)) lastGunShot = feedback;
            }
            if (ship.IsIgniting(gun)) Prompt = "已点火    E 离开";
            else if (!ship.IsLoaded(gun)) Prompt = MissingSupply(gun) + "    E 离开";
            else if (!ship.CanFire(gun)) Prompt = "钩爪飞行中    E 离开";
            else Prompt = AmmoName(ship.GetGunLoad(gun)) + "    鼠标 瞄准    左键 发射    E 离开";
        }
    }
}
