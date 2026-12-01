using UnityEngine;
using UnityEngine.Pool;

namespace Galleon
{
    public sealed partial class NavalShip
    {
        internal const float SwivelRange = 200f;
        internal const float SwivelReloadSeconds = 10f;
        internal const float GrapeRange = 20f;
        internal const float GrapeHalfAngle = 5f;
        static readonly float grapeEdgeCosine = Mathf.Cos(GrapeHalfAngle * Mathf.Deg2Rad);
        double[] swivelReadyAt;

        void ResetSwivelReload()
        {
            swivelReadyAt ??= new double[Rig.SwivelGuns.Length];
            for (int i = 0; i < swivelReadyAt.Length; i++)
                swivelReadyAt[i] = Time.timeAsDouble + SwivelReloadSeconds;
        }

        bool HasSwivel(int index) => swivelReadyAt != null && (uint)index < swivelReadyAt.Length;

        public float SwivelReloadRemaining(int index) => HasSwivel(index)
            ? Mathf.Max(0f, (float)(swivelReadyAt[index] - Time.timeAsDouble)) : 0f;

        public bool IsSwivelReady(int index) => HasSwivel(index) && IsSolid(this) && !IsBoarding &&
            Time.timeAsDouble >= swivelReadyAt[index];

        internal CrewDamageTarget TraceSwivel(Vector3 origin, Vector3 direction, CrewDamageTarget gunner)
        {
            CrewPlayer.TraceShot(gunner, new Ray(origin, direction), SwivelRange, out _, out var victim);
            return victim;
        }

        public bool TryFireSwivel(int index, CrewDamageTarget gunner = null)
        {
            if (!IsSwivelReady(index)) return false;
            swivelReadyAt[index] = Time.timeAsDouble + SwivelReloadSeconds;
            var muzzle = Rig.SwivelGuns[index].Muzzle;
            NavalAudio.Effect(NavalSound.Cannon, muzzle.position, this);
            NavalAudio.Voice(gunner, SailorLine.Attack);
            PistolSmoke.Emit(transform, muzzle.position, muzzle.forward);
            var ray = new Ray(muzzle.position, muzzle.forward);
            bool hit = CrewPlayer.TraceShot(gunner, ray, SwivelRange, out var contact, out var victim);
            CannonBallVisual.Emit(this, muzzle.position, hit ? contact.point : ray.GetPoint(SwivelRange), .15f);
            if (victim)
            {
                var result = HitSailor(victim, 100, gunner);
                if (result.HasValue) NavalAudio.Voice(gunner, result.Value);
            }
            return true;
        }

        internal static bool InGrapeSector(Vector3 origin, Vector3 direction, Vector3 point)
        {
            Vector2 heading = new(direction.x, direction.z);
            Vector2 offset = new(point.x - origin.x, point.z - origin.z);
            float distance = offset.magnitude;
            return distance <= GrapeRange + .00001f && heading.sqrMagnitude > .000001f &&
                Vector2.Dot(heading.normalized, offset) + .00001f >= distance * grapeEdgeCosine;
        }

        void FireGrape(Vector3 origin, Vector3 direction, CrewDamageTarget gunner, CannonShotFeedback feedback)
        {
            Vector3 forward = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
            for (int i = -2; i <= 2; i++)
            {
                Vector3 flight = Quaternion.AngleAxis(i * GrapeHalfAngle * .5f, Vector3.up) * forward;
                CannonBallVisual.Emit(this, origin, origin + flight * GrapeRange, .085f);
            }
            using var lease = HashSetPool<CrewDamageTarget>.Get(out var victims);
            // The sector covers every deck at these X/Z coordinates.
            var bounds = new Vector3(GrapeRange, 1000f, GrapeRange);
            foreach (var body in Physics.OverlapBox(origin, bounds, Quaternion.identity, Physics.AllLayers,
                         QueryTriggerInteraction.Collide))
            {
                if (!body.isTrigger || !InGrapeSector(origin, direction, body.bounds.center)) continue;
                var target = body.GetComponentInParent<CrewDamageTarget>();
                if (target && target != gunner && target.isActiveAndEnabled && target.Health > 0) victims.Add(target);
            }

            SailorLine voice = SailorLine.Miss;
            CannonShotResult result = CannonShotResult.Miss;
            foreach (var victim in victims)
            {
                var outcome = HitSailor(victim, 50, gunner);
                if (outcome.HasValue)
                {
                    result = CannonShotResult.EnemyCrew;
                    if (voice != SailorLine.Kill) voice = outcome.Value;
                }
                else if (result == CannonShotResult.Miss) result = CannonShotResult.FriendlyCrew;
            }
            if (feedback != null) feedback.Result = result;
            NavalAudio.Voice(gunner, voice);
        }

        SailorLine? HitSailor(CrewDamageTarget victim, int damage, CrewDamageTarget gunner)
        {
            bool pirate = gunner && gunner.AllegianceShip ? gunner.AllegianceShip.IsPirate : IsPirate;
            var deck = victim.GetComponentInParent<NavalShip>();
            int previous = victim.Health;
            victim.TakeWeaponDamage(damage, gunner, CrewKillWeapon.Cannon, pirate,
                RoundShot.ThirdPartyBoardingHit(this, deck));
            if (victim.Health >= previous || (victim.AllegianceShip && victim.AllegianceShip.IsPirate == pirate))
                return null;
            return victim.Health == 0 ? SailorLine.Kill : SailorLine.Hit;
        }
    }
}
