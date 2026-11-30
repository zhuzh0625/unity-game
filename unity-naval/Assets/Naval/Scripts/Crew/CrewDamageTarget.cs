using UnityEngine;

namespace Galleon
{
    internal enum CrewKillWeapon { Pistol, Cutlass, Cannon, Suicide }

    internal readonly struct CrewKill
    {
        internal CrewDamageTarget Attacker { get; }
        internal CrewDamageTarget Victim { get; }
        internal CrewKillWeapon Weapon { get; }
        internal bool SuppressPoints { get; }

        internal CrewKill(CrewDamageTarget attacker, CrewDamageTarget victim, CrewKillWeapon weapon, bool suppressPoints = false)
        {
            Attacker = attacker;
            Victim = victim;
            Weapon = weapon;
            SuppressPoints = suppressPoints;
        }
    }

    public sealed class CrewHealth
    {
        public const int Maximum = 100;
        public int Current { get; private set; } = Maximum;

        public bool Damage(int amount)
        {
            if (amount <= 0 || Current == 0) return false;
            Current = Mathf.Max(0, Current - amount);
            return true;
        }

        internal void Heal(int amount)
        {
            if (amount <= 0 || Current == 0) return;
            Current += Mathf.Min(amount, Maximum - Current);
        }

        public void Restore() => Current = Maximum;
    }

    public abstract class CrewDamageTarget : MonoBehaviour
    {
        internal const int VoiceCount = 3;
        bool repairAudioActive;
        protected double respawnAt;

        internal void LimitRespawnDeadline(double deadline)
        {
            if (Health == 0) respawnAt = System.Math.Min(respawnAt, deadline);
        }

        internal event System.Action<CrewKill> Killed;
        internal event System.Action<CrewDamageTarget> Died;
        protected void NotifyDeath() => Died?.Invoke(this);
        protected void NotifySuicide() => Killed?.Invoke(new CrewKill(this, this, CrewKillWeapon.Suicide));
        internal int VoiceIndex { get; private set; } = -1;
        internal virtual NavalShip AllegianceShip => null;
        internal virtual Vector3 CombatFoot => transform.position;
        internal SailorScore Score { get; set; }

        public abstract int Health { get; }
        public abstract void TakeDamage(int amount);

        protected void AssignVoice(int rosterIndex)
        {
            if (VoiceIndex < 0) VoiceIndex = rosterIndex % VoiceCount;
        }

        protected void SetRepairAudio(bool active)
        {
            if (active == repairAudioActive) return;
            repairAudioActive = active;
            NavalAudio.SetAction(this, NavalSound.Repair, active);
        }

        protected virtual void OnDisable() => SetRepairAudio(false);

        internal void TakeWeaponDamage(int amount, CrewDamageTarget attacker, CrewKillWeapon weapon, bool? firingPirate = null,
            bool suppressPoints = false)
        {
            if (!firingPirate.HasValue && attacker && attacker.AllegianceShip)
                firingPirate = attacker.AllegianceShip.IsPirate;
            if (NavalSettings.IsProtected(firingPirate, AllegianceShip)) return;
            // A projectile retains its gunner even if that sailor dies before impact.
            bool canAttribute = amount > 0 && !ReferenceEquals(attacker, null) && Health > 0;
            TakeDamage(amount);
            if (canAttribute && Health == 0)
                Killed?.Invoke(new CrewKill(attacker, this, weapon, suppressPoints));
        }
    }
}
