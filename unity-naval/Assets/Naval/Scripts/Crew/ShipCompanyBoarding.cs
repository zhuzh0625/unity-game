using UnityEngine;
using Role = Galleon.CrewPlayer.Role;

namespace Galleon
{
    public sealed partial class ShipCompany
    {
        internal const float BoardingRespawnSeconds = 60f, UnhookSeconds = 10f;
        CrewPlayer playerMember;
        Transform hookWork;
        bool hasBoardingPassage;
        Vector3 boardingFoot;
        internal CrewDeckPaths DeckPaths => paths;
        internal Transform HookWork => hookWork;
        internal int PlayerSwivelIndex => playerAtPost ? playerAtPost.AimedSwivelIndex : -1;
        internal int LivingCrewCount
        {
            get
            {
                int count = playerMember && playerMember.Health > 0 ? 1 : 0;
                foreach (var mate in mates)
                    if (mate && mate.Health > 0) count++;
                return count;
            }
        }

        bool HasLivingAI()
        {
            foreach (var mate in mates)
                if (mate.isActiveAndEnabled && mate.Health > 0) return true;
            return false;
        }

        internal CrewDamageTarget GrappleGunner(int swivelIndex)
        {
            if (!ship || !ship.Rig || ship.Flooding.IsSunk ||
                (uint)swivelIndex >= ship.Rig.SwivelGuns.Length) return null;
            Vector3 station = ship.Rig.SwivelGuns[swivelIndex].Station.position;
            CrewMate nearest = null;
            float best = float.PositiveInfinity;
            foreach (var mate in mates)
            {
                if (!mate.isActiveAndEnabled || mate.Health <= 0 || mate.CurrentDeck != ship ||
                    mate.transform.parent != ship.transform) continue;
                Vector3 foot = mate.CombatFoot;
                var local = ship.transform.InverseTransformPoint(foot);
                if (local.z < 0f || local.z > ship.Definition.Length || local.y < 0f ||
                    Mathf.Abs(local.x) > ship.Definition.HalfBreadth(local.z, local.y) + CrewPlayer.BodyRadius) continue;
                float distance = (foot - station).sqrMagnitude;
                if (distance >= best) continue;
                nearest = mate;
                best = distance;
            }
            return nearest;
        }

        internal void BeginBoarding()
        {
            RelinquishWheel();
            deputy = null;
            nextPlan = 0f;
            hasBoardingPassage = false;
            playerMember?.ResetBoardingRespawn();
            foreach (var mate in mates) mate.BeginBoarding();
            if (!hookWork)
            {
                hookWork = new GameObject("钩爪拆除位置").transform;
                hookWork.SetParent(ship.transform, false);
            }
            var hook = ship.transform.InverseTransformPoint(ship.BoardingAnchor);
            // Project the outer planking hit onto a foot position reachable from inside the ship.
            hookWork.localPosition = paths.ClosestFoot(hook - Vector3.up * .6f) + Vector3.up;
            hookWork.gameObject.SetActive(true);
            if (playerAtPost && (playerRole == Role.Helm || playerRole == Role.Gun || playerRole == Role.Swivel))
                playerAtPost.LeaveBoardingPost();
        }

        internal void EndBoarding()
        {
            if (playerAtPost && playerRole == Role.Unhook) playerAtPost.LeaveBoardingPost();
            if (hookWork) hookWork.gameObject.SetActive(false);
            foreach (var mate in mates) mate.EndBoarding();
            nextPlan = retryCaptainAt = 0f;
            hasBoardingPassage = false;
        }

        internal void LimitDefeatedCrewRespawns(double shipRespawnAt)
        {
            // A sailor may have fallen on the other deck or into the water. Use the home roster.
            playerMember?.LimitRespawnDeadline(shipRespawnAt);
            foreach (var mate in mates) mate.LimitRespawnDeadline(shipRespawnAt);
        }

        internal bool TryBoardingPassage(out Vector3 foot)
        {
            foot = boardingFoot;
            if (!ship.BoardingAlongside || !ship.BoardingOpponent) return false;
            if (hasBoardingPassage) return true;
            // Both hulls lie alongside at their midpoints. Approach the facing rail from the open deck.
            var other = ship.transform.InverseTransformPoint(Centre(ship.BoardingOpponent));
            var wanted = new Vector3(Mathf.Sign(other.x) * ship.Definition.Beam * .5f,
                ship.Definition.Data.mainDeck + .15f, ship.Definition.PivotZ);
            foot = boardingFoot = paths.ClosestFoot(wanted, true);
            hasBoardingPassage = true;
            return true;
        }

        void TickBoardingOrders()
        {
            if (Time.time < nextPlan) return;
            nextPlan = Time.time + .5f;
            var opponent = ship.BoardingOpponent;
            if (!opponent || !opponent.Company) return;
            assignments = 0;
            var water = ship.Flooding;
            bool needsHand = false;
            int firstRepair = -1;
            for (int i = 0; i < ship.Rig.LeakInside.Length && water.ActiveLeaks > 0; i++)
                if (water.IsLeaking(i) && Staff(Role.Leak, i, CrewDuty.DamageControl, ship.Rig.LeakInside[i]))
                {
                    firstRepair = i;
                    break;
                }
            if (water.WaterLevel01 >= .025f || (water.ActiveLeaks == 0 && water.WaterLevel01 > 0f))
                needsHand |= !PlayerUses(Role.Pump, 0) && !Staff(Role.Pump, 0, CrewDuty.DamageControl, ship.Rig.Pumps[0]);
            needsHand |= water.ActiveLeaks > 0 && firstRepair < 0 && !(playerAtPost && playerRole == Role.Leak);
            int living = LivingCrewCount;
            if (water.WaterLevel01 >= .40f || (living <= Capacity / 2 && living + 1 < opponent.Company.LivingCrewCount))
                needsHand |= !PlayerUses(Role.Unhook, -1) && !Staff(Role.Unhook, -1, CrewDuty.DamageControl, hookWork);
            if (water.WaterLevel01 >= .35f)
                for (int i = 0; i < ship.Rig.LeakInside.Length; i++)
                    if (i != firstRepair && water.IsLeaking(i)) Staff(Role.Leak, i, CrewDuty.DamageControl, ship.Rig.LeakInside[i]);
            foreach (var mate in mates)
                if (mate.Job.HasValue && (assignments & 1 << mate.Slot) == 0) mate.ClearJob();
            CrewMate recalled = null;
            foreach (var mate in mates)
                if (needsHand && CanAssign(mate) && (mate.CurrentDeck != ship || mate.ReturningHome) &&
                    (!recalled || mate.ReturningHome || mate.Duty == CrewDuty.DamageControl))
                    recalled = mate;
            foreach (var mate in mates) mate.ReturningHome = mate == recalled;
        }

        internal CrewDamageTarget BoardingEnemy(CrewMate seeker)
        {
            float best = float.PositiveInfinity;
            CrewDamageTarget result = null;
            Consider(playerMember);
            foreach (var mate in mates) Consider(mate);
            return result;

            void Consider(CrewDamageTarget target)
            {
                if (!target || !target.isActiveAndEnabled || target.Health <= 0) return;
                var deck = target.transform.parent;
                if (deck != ship.transform && deck != seeker.AllegianceShip.transform) return;
                float distance = (target.transform.position - seeker.transform.position).sqrMagnitude;
                if (deck != seeker.transform.parent) distance += 12f;
                if (distance >= best) return;
                best = distance;
                result = target;
            }
        }
    }
}
