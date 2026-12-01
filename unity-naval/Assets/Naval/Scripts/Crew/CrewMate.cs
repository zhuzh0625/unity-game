using System.Collections.Generic;
using UnityEngine;

namespace Galleon
{
    internal enum CrewDuty { Captain, Gunner, DamageControl }

    public sealed partial class CrewMate : CrewDamageTarget
    {
        internal const float WalkSpeed = 2.6f;
        readonly CrewHealth life = new();
        readonly List<Vector3> route = new();
        NavalShip ship;
        NavalWorld sea;
        CrewDeckPaths paths;
        SailorModel sailor;
        Vector3 workFoot, workFacing;
        int step;
        float phase;
        double progress;
        string workClip;

        internal CrewDuty Duty { get; private set; }
        internal int Slot { get; private set; }
        internal CrewPlayer.Role? Job { get; private set; }
        internal int JobIndex { get; private set; } = -1;
        internal override NavalShip AllegianceShip => ship;
        internal bool AtPost => Health > 0 && Job.HasValue && step >= route.Count &&
            (transform.localPosition - workFoot).sqrMagnitude < .025f * .025f;
        public override int Health => life.Current;

        internal void Initialize(NavalShip ship, CrewDeckPaths paths, int slot, CrewDuty duty, Vector3 localSpawn, int rosterIndex)
        {
            this.ship = ship;
            CurrentDeck = ship;
            sea = ship.GetComponentInParent<NavalWorld>();
            this.paths = paths;
            Slot = slot;
            Duty = duty;
            AssignVoice(rosterIndex);
            transform.SetParent(ship.transform, false);
            transform.localPosition = localSpawn;
            transform.localRotation = Quaternion.identity;
            gameObject.layer = 2; // The combat queries include this layer, camera and station queries exclude it.
            sailor = new SailorModel(transform);
            phase = Mathf.Repeat(slot * .37f, 1f);
        }

        internal bool Assign(CrewPlayer.Role role, int index = -1)
        {
            if (!ship || CurrentDeck != ship || crossingTo || ship.Flooding.IsSunk || Health <= 0) return false;
            if (role == Job && index == JobIndex) return true;
            var rig = ship.Rig;
            var target = role switch
            {
                CrewPlayer.Role.Helm => rig.Helm,
                CrewPlayer.Role.Pump => At(rig.Pumps, index),
                CrewPlayer.Role.Gun => At(rig.Guns, index),
                CrewPlayer.Role.Swivel when (uint)index < rig.SwivelGuns.Length => rig.SwivelGuns[index].Station,
                CrewPlayer.Role.Leak => At(rig.LeakInside, index),
                CrewPlayer.Role.Unhook => ship.Company.HookWork,
                _ => null
            };
            if (!target) return false;
            Physics.SyncTransforms();
            if (!CrewStationFit.TryGetPose(ship, role, index, target, transform.position,
                out var worldFoot, out var worldFacing)) return false;
            var foot = ship.transform.InverseTransformPoint(worldFoot);
            if (!paths.TryRoute(transform.localPosition, foot, route)) return false;
            ReleaseWork();
            Job = role;
            JobIndex = index;
            workFoot = foot;
            workFacing = ship.transform.InverseTransformDirection(worldFacing);
            bool small = ship.Definition.Type == ShipType.Sloop;
            workClip = role switch
            {
                CrewPlayer.Role.Swivel => "Idle",
                CrewPlayer.Role.Helm => small ? "HelmSmall" : "HelmMedium",
                CrewPlayer.Role.Leak or CrewPlayer.Role.Unhook => "Repair",
                CrewPlayer.Role.Pump => small ? "PumpSmall" : "PumpMedium",
                CrewPlayer.Role.Gun when small => "GunSmall",
                CrewPlayer.Role.Gun when foot.y > ship.Definition.Data.lowerDeck + 1f => "GunMediumUpper",
                _ => "GunMediumLower"
            };
            progress = phase = 0f;
            slashTime = -1f;
            sailor.ShowWeapon(CrewWeapon.None);
            step = (transform.localPosition - foot).sqrMagnitude < .0001f ? route.Count : 0;
            return true;
        }

        static Transform At(Transform[] targets, int index) =>
            index >= 0 && index < targets.Length ? targets[index] : null;

        internal float HelmWalkDistance()
        {
            if (!ship || ship.Flooding.IsSunk || Health <= 0) return float.PositiveInfinity;
            Physics.SyncTransforms();
            if (!CrewStationFit.TryGetPose(ship, CrewPlayer.Role.Helm, -1, ship.Rig.Helm, transform.position,
                out var foot, out _)) return float.PositiveInfinity;
            return paths.WalkingDistance(transform.localPosition, ship.transform.InverseTransformPoint(foot));
        }

        void ReleaseWork()
        {
            fetchingAmmo = false;
            carriedAmmo = CannonAmmo.None;
            SetRepairAudio(false);
            if (Job == CrewPlayer.Role.Pump) ship.Rig.SetPumpStroke(JobIndex, 0f);
        }

        void DropJob()
        {
            ReleaseWork();
            Job = null;
            JobIndex = -1;
            route.Clear();
            step = 0;
            progress = 0f;
        }

        internal void ClearJob()
        {
            if (!Job.HasValue) return;
            DropJob();
            if (Health > 0 && !ship.IsBoarding && CurrentDeck == ship && !ship.Flooding.IsSunk)
                paths.TryRoute(transform.localPosition, paths.Berth(Slot), route);
        }

        public override void TakeDamage(int amount)
        {
            if (!ship || ship.Flooding.IsSunk || !isActiveAndEnabled || Time.timeScale <= 0f) return;
            if (!life.Damage(amount) || Health != 0) return;
            Die(!IsOverboard());
        }

        internal void HandleFleetSinking()
        {
            if (ship && transform.IsChildOf(ship.transform)) DieOverboard();
        }

        void DieOverboard()
        {
            if (!life.Damage(Health)) return;
            Die(false);
            NotifySuicide();
        }

        bool IsOverboard()
        {
            if (!ship.IsFleetShip) return false;
            Vector3 foot = transform.position;
            Vector3 local = CurrentDeck.transform.InverseTransformPoint(foot);
            if (local.z >= 0f && local.z <= CurrentDeck.Definition.Length &&
                Mathf.Abs(local.x) <= CurrentDeck.Definition.HalfBreadth(local.z, local.y) + CrewPlayer.SkinWidth) return false;
            return foot.y <= (sea ? sea.SurfaceHeight(foot) : 0f);
        }

        void Die(bool onDeck)
        {
            DropJob();
            crossingTo = null;
            quarry = null;
            slashTime = -1f;
            ReturningHome = false;
            Physics.SyncTransforms();
            Vector3 up = CurrentDeck.transform.up;
            Vector3 forward = sailor.Forward;
            if (onDeck && Physics.Raycast(sailor.Foot + up * .24f, -up, out var support, .65f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                support.transform.IsChildOf(CurrentDeck.transform) && Vector3.Dot(support.normal, up) > .35f)
            {
                CrewPlayer.FitOnDeck(CurrentDeck, ref support, ref forward);
                transform.position = support.point + support.normal * .008f;
                up = support.normal;
            }
            sailor.LieDown(forward, up);
            respawnAt = Time.timeAsDouble + (ship.IsBoarding ? ShipCompany.BoardingRespawnSeconds : 10f);
            NavalAudio.Voice(this, SailorLine.Death);
            NotifyDeath();
        }

        void Update()
        {
            if (!ship || ship.Flooding.IsSunk)
            {
                SetRepairAudio(false);
                return;
            }
            if (Time.deltaTime <= 0f) return;
            if (Health == 0)
            {
                if (Time.timeAsDouble >= respawnAt && CrewRespawnArea.TryPickLocalFoot(ship, out var foot))
                {
                    SetDeck(ship);
                    transform.localPosition = foot;
                    life.Restore();
                    pistolLoaded = true;
                    nextCombatPlan = 0f;
                    sailor.Face(0f, true, 0f);
                    sailor.Pose("Idle", 0f, 1f);
                    paths.TryRoute(foot, paths.Berth(Slot), route);
                }
                return;
            }
            if (IsOverboard())
            {
                DieOverboard();
                return;
            }
            if (ship.Company && !ship.Company.enabled) return;
            float dt = Time.deltaTime;
            if (ship.IsBoarding && !Job.HasValue)
            {
                FightBoarding(dt);
                return;
            }
            if (Job == CrewPlayer.Role.Gun && TickGunSupply(dt)) return;
            if (step < route.Count)
            {
                SetRepairAudio(false);
                Walk(dt);
                return;
            }
            if (!AtPost)
            {
                SetRepairAudio(false);
                sailor.Pose("Idle", phase, dt);
                return;
            }
            sailor.Face(Heading(workFacing), true, dt);
            bool working = true;
            switch (Job.Value)
            {
                case CrewPlayer.Role.Gun:
                    ship.Company.FireReadyGun(this);
                    working = false;
                    break;
                case CrewPlayer.Role.Swivel:
                    ship.Company.FireReadySwivel(this);
                    working = false;
                    break;
                case CrewPlayer.Role.Leak:
                    if (!ship.Flooding.IsLeaking(JobIndex)) { ClearJob(); return; }
                    SetRepairAudio(true);
                    if ((progress += dt) >= CrewPlayer.HullRepairSeconds)
                    {
                        ship.Flooding.Repair(JobIndex, this);
                        ClearJob();
                        return;
                    }
                    break;
                case CrewPlayer.Role.Unhook:
                    if (!ship.IsBoarding) { ClearJob(); return; }
                    SetRepairAudio(true);
                    if ((progress += dt) >= ShipCompany.UnhookSeconds)
                    {
                        ship.TryDetachGrapple(this);
                        return;
                    }
                    break;
                case CrewPlayer.Role.Pump:
                    if (ship.Flooding.ActiveLeaks == 0 && ship.Flooding.WaterLevel01 <= 0f) { ClearJob(); return; }
                    ship.Flooding.Pump(dt, this);
                    break;
                case CrewPlayer.Role.Helm:
                    working = Mathf.Abs(ship.Rudder) > .02f;
                    break;
            }
            if (working) phase = Mathf.Repeat(phase + dt * 1.35f, 1f);
            sailor.Pose(workClip, phase, dt);
            if (Job == CrewPlayer.Role.Pump) ship.Rig.SetPumpStroke(JobIndex, phase);
        }

        static float Heading(Vector3 local) => Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;

        void Walk(float dt)
        {
            float speed = Job == CrewPlayer.Role.Helm ? CrewPlayer.RunSpeed : WalkSpeed;
            float remaining = speed * dt;
            while (remaining > 0f && step < route.Count)
            {
                Vector3 current = transform.localPosition;
                Vector3 delta = route[step] - current;
                float distance = delta.magnitude;
                if (distance > .005f) sailor.Face(Heading(delta), false, dt);
                if (distance > remaining)
                {
                    transform.localPosition = current + delta * (remaining / distance);
                    remaining = 0f;
                }
                else
                {
                    transform.localPosition = route[step++];
                    remaining -= distance;
                }
            }
            phase = Mathf.Repeat(phase + speed * dt / 1.6f, 1f);
            if (carriedAmmo == CannonAmmo.None) sailor.Pose("Run", phase, dt);
            else sailor.PoseCarry(carriedAmmo, true, phase, dt);
        }
    }
}
