using UnityEngine;

namespace Galleon
{
    public sealed partial class CrewMate
    {
        internal NavalShip CurrentDeck { get; private set; }
        internal override Vector3 CombatFoot => sailor != null ? sailor.Foot : transform.position;
        internal float RespawnSecondsRemaining => Health > 0 ? 0f : Mathf.Max(0f, (float)(respawnAt - Time.timeAsDouble));
        internal bool BoardingPistolLoaded => pistolLoaded;
        internal bool ReturningHome { get; set; }
        bool pistolLoaded = true, slashRight, dealtStrike;
        float pistolReadyAt, recoilUntil, nextPistolAttempt, nextCombatPlan, slashTime = -1f, vaultTime;
        NavalShip crossingTo;
        Vector3 vaultFrom, vaultTo;
        CrewDamageTarget quarry;

        internal void BeginBoarding()
        {
            DropJob();
            if (Health <= 0) respawnAt = Time.timeAsDouble + ShipCompany.BoardingRespawnSeconds;
            pistolLoaded = Time.time >= pistolReadyAt;
            recoilUntil = nextPistolAttempt = nextCombatPlan = 0f;
            ReturningHome = false;
            crossingTo = null;
            quarry = null;
            slashTime = -1f;
        }

        internal void EndBoarding()
        {
            DropJob();
            bool abroad = CurrentDeck != ship || crossingTo;
            crossingTo = null;
            quarry = null;
            slashTime = -1f;
            if (abroad)
            {
                SetDeck(ship);
                transform.localPosition = paths.Berth(Slot);
            }
            if (Health > 0)
            {
                sailor.ShowWeapon(CrewWeapon.None);
                sailor.Pose("Idle", phase, 1f);
                paths.TryRoute(transform.localPosition, paths.Berth(Slot), route);
            }
        }

        void SetDeck(NavalShip deck)
        {
            CurrentDeck = deck;
            transform.SetParent(deck.transform, true);
            transform.localRotation = Quaternion.identity;
        }

        void FightBoarding(float dt)
        {
            if (crossingTo) { CrossRail(dt); return; }
            if (ReturningHome && CurrentDeck == ship) { sailor.Pose("Idle", phase, dt); return; }
            var enemy = ship.BoardingOpponent;
            if (!enemy || !enemy.Company) return;
            if (Time.time >= nextCombatPlan)
            {
                nextCombatPlan = Time.time + .48f + .018f * Slot;
                quarry = enemy.Company.BoardingEnemy(this);
                PlanBoardingRoute(enemy);
            }
            if (Time.time < recoilUntil) return;
            sailor.ShowWeapon(pistolLoaded ? CrewWeapon.Pistol : CrewWeapon.Cutlass);
            if (slashTime >= 0f) { Swing(dt); return; }
            if (!ReturningHome && quarry && quarry.Health > 0)
            {
                Vector3 to = quarry.CombatFoot - sailor.Foot;
                if (pistolLoaded && Time.time >= nextPistolAttempt && to.sqrMagnitude <= 60f * 60f)
                {
                    nextPistolAttempt = Time.time + .14f;
                    if (TryPistol(quarry)) return;
                }
                if (!pistolLoaded && InSwordReach(quarry))
                {
                    FaceWorld(to);
                    slashTime = 0f;
                    dealtStrike = false;
                    slashRight = !slashRight;
                    NavalAudio.Voice(this, SailorLine.Attack);
                    Swing(dt);
                    return;
                }
            }
            if (step < route.Count) { Walk(dt); return; }
            if (WantsToCross(enemy) && CurrentDeck.Company.TryBoardingPassage(out var from) &&
                (transform.localPosition - from).sqrMagnitude < .25f &&
                CurrentDeck.BoardingOpponent.Company.TryBoardingPassage(out var toFoot))
            {
                crossingTo = CurrentDeck.BoardingOpponent;
                vaultFrom = transform.localPosition;
                vaultTo = toFoot;
                vaultTime = 0f;
                CrossRail(dt);
                return;
            }
            sailor.Pose("Idle", phase, dt);
        }

        bool WantsToCross(NavalShip enemy)
        {
            if (ReturningHome) return CurrentDeck != ship;
            // Intercept a sailor already vaulting towards this deck instead of swapping ships on every pass.
            if (quarry is CrewMate incoming && incoming.crossingTo == CurrentDeck) return false;
            return quarry ? !quarry.transform.IsChildOf(CurrentDeck.transform) : CurrentDeck != enemy;
        }

        void PlanBoardingRoute(NavalShip enemy)
        {
            var deck = CurrentDeck.Company;
            Vector3 goal;
            if (WantsToCross(enemy) || (quarry is CrewMate incoming && incoming.crossingTo == CurrentDeck))
            {
                if (!deck.TryBoardingPassage(out goal)) return;
            }
            else
            {
                if (!quarry) return;
                goal = deck.DeckPaths.ClosestFoot(CurrentDeck.transform.InverseTransformPoint(quarry.CombatFoot));
            }
            if (step < route.Count && (route[route.Count - 1] - goal).sqrMagnitude < .25f) return;
            if (deck.DeckPaths.TryRoute(transform.localPosition, goal, route)) step = 0;
        }

        void CrossRail(float dt)
        {
            Vector3 a = CurrentDeck.transform.TransformPoint(vaultFrom);
            Vector3 b = crossingTo.transform.TransformPoint(vaultTo);
            vaultTime = Mathf.Min(1f, vaultTime + dt * CrewPlayer.RunSpeed / Mathf.Max(.5f, Vector3.Distance(a, b)));
            transform.position = CrewPlayer.CrossingPoint(a, b, vaultTime);
            FaceWorld(b - a);
            phase = Mathf.Repeat(phase + dt * 2f, 1f);
            sailor.Pose("Run", phase, dt);
            if (vaultTime < 1f) return;
            SetDeck(crossingTo);
            crossingTo = null;
            route.Clear();
            step = 0;
            nextCombatPlan = 0f;
        }

        void FaceWorld(Vector3 to) => sailor.Face(Heading(CurrentDeck.transform.InverseTransformDirection(to)), true, 0f);

        bool TryPistol(CrewDamageTarget target)
        {
            Vector3 chest = sailor.Foot + CurrentDeck.transform.up * 1.25f;
            Vector3 aim = target.CombatFoot + target.transform.up * 1.05f;
            Vector3 line = aim - chest;
            if (line.sqrMagnitude < .001f ||
                !CrewPlayer.TraceShot(this, new Ray(chest, line), line.magnitude + .12f, out _, out var hit) || hit != target)
                return false;
            FaceWorld(line);
            float pitch = -Mathf.Asin(Mathf.Clamp(Vector3.Dot(line.normalized, CurrentDeck.transform.up), -1f, 1f)) * Mathf.Rad2Deg;
            sailor.PosePistol(22f / 36f, false, 0f, 1f, pitch);
            Vector3 muzzle = sailor.PistolMuzzle;
            var toMuzzle = muzzle - chest;
            if (CrewPlayer.TraceShot(this, new Ray(chest, toMuzzle), toMuzzle.magnitude, out _, out var obstruction) &&
                obstruction != target) return false;
            line = aim - muzzle;
            if (!CrewPlayer.TraceShot(this, new Ray(muzzle, line), line.magnitude + .15f, out _, out hit) ||
                hit != target) return false;
            pistolLoaded = false;
            recoilUntil = Time.time + .20f;
            pistolReadyAt = Time.time + 5f;
            NavalAudio.Effect(NavalSound.Pistol, muzzle, ship);
            NavalAudio.Voice(this, SailorLine.Attack);
            PistolSmoke.Emit(transform, muzzle, line.normalized);
            target.TakeWeaponDamage(CrewPlayer.PistolDamage, this, CrewKillWeapon.Pistol);
            return true;
        }

        bool InSwordReach(CrewDamageTarget target)
        {
            if (!target || target.Health <= 0 || !target.transform.IsChildOf(CurrentDeck.transform)) return false;
            Vector3 up = CurrentDeck.transform.up;
            Vector3 offset = target.CombatFoot - sailor.Foot;
            return Vector3.ProjectOnPlane(offset, up).sqrMagnitude <= 1.8f * 1.8f &&
                Mathf.Abs(Vector3.Dot(offset, up)) <= 1.15f &&
                !Physics.Linecast(sailor.Foot + up * 1.05f, target.CombatFoot + up * 1.05f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        void Swing(float dt)
        {
            string clip = slashRight ? "CutlassSlashRight" : "CutlassSlash";
            float duration = sailor.ClipSeconds(clip) * .5f;
            slashTime += dt;
            sailor.Pose(clip, Mathf.Clamp01(slashTime / duration), dt * 2f);
            if (!dealtStrike && slashTime >= duration * (20.5f / 45f))
            {
                dealtStrike = true;
                NavalAudio.Effect(NavalSound.Cutlass, sailor.Foot, ship);
                if (InSwordReach(quarry) && Vector3.Dot(sailor.Forward, quarry.CombatFoot - sailor.Foot) >= 0f)
                    quarry.TakeWeaponDamage(CrewPlayer.CutlassDamage, this, CrewKillWeapon.Cutlass);
            }
            if (slashTime >= duration) slashTime = -1f;
        }
    }
}
