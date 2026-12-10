using System.Collections.Generic;
using UnityEngine;

namespace Galleon
{
    [DefaultExecutionOrder(120)]
    public sealed partial class CrewPlayer : CrewDamageTarget
    {
        internal enum Role { Helm, Pump, Gun, Leak, Unhook, Swivel, AmmoChest }
        internal const float CannonLoadSeconds = 1f;
        internal const float HullRepairSeconds = 3f;

        private struct Post
        {
            public Role role;
            public int index;
            public Transform target;
            public string title;
            public CannonAmmo supply;
        }

        public string Prompt { get; private set; } = "";
        public string StationName => occupied ? active.title : "";
        private double holdProgress;
        public float HoldProgress { get => (float)holdProgress; private set => holdProgress = value; }
        public bool IsAiming => occupied && active.role == Role.Gun && !ship.CanLoad(active.index, CarriedAmmo);
        public bool IsAtHelm => occupied && active.role == Role.Helm;
        public bool ReadDeviceInput { get; set; } = true;
        public float GunYaw => gunYaw;
        public float GunPitch => gunPitch;
        CannonShotFeedback lastGunShot;
        CannonAmmo sightAmmo;
        internal CannonShotResult? GunShotResult => IsAiming && !ship.IsLoaded(active.index) ? lastGunShot?.Result : null;

        internal bool TryGetGunSightPoint(float horizontalDistance, out Vector3 worldPoint)
        {
            worldPoint = default;
            if (!IsAiming || sightAmmo is CannonAmmo.Grapple or CannonAmmo.Grape ||
                !active.target || horizontalDistance < NavalShip.ShotSpawnOffset ||
                horizontalDistance > NavalShip.MaxShotRange) return false;

            Vector3 origin = active.target.position;
            Vector3 direction = NavalShip.ShotDirection(active.target, gunYaw, gunPitch);
            ship.GetShotLaunch(origin, direction, out var start, out var velocity);
            if (!NavalShip.TryGetShotRangeTime(origin, start, velocity, horizontalDistance,
                float.PositiveInfinity, out float travel)) return false;

            worldPoint = start + NavalShip.ShotDisplacement(velocity, travel);
            return true;
        }

        internal override NavalShip AllegianceShip => homeShip;
        internal override Vector3 CombatFoot => sailor != null ? sailor.Foot : transform.position;
        internal void LeaveBoardingPost()
        {
            ClearAmmunition();
            if (occupied) Leave();
        }
        bool CanContinueVoyage => homeShip && !voyageEnded && (homeShip.IsFleetShip || !homeShip.Flooding.IsSunk);

        private const int WorldMask = Physics.DefaultRaycastLayers;
        internal const float BodyHeight = 1.56f, BodyRadius = .215f, SkinWidth = .018f;
        private const float EyeHeight = 1.48f, SwimEyeHeight = .32f;
        private const float InteractionRange = 1.5f;
        private readonly List<Post> stations = new List<Post>();
        private NavalShip ship, homeShip;
        private NavalWorld sea;
        private CharacterController motor;
        private SailorModel sailor;
        private Camera view;
        private Post active;
        private bool occupied, voyageEnded;
        private Vector3 stationFoot, stationFacing;
        private bool hasStance;
        private float yaw, pitch;
        private float deathOrbitDistance, deathCameraDistance;
        private float gunYaw, gunPitch, verticalSpeed, stride, workPhase;
        private float safeFloor;
        private bool didWork;

        public void Initialize(NavalShip owner, Camera camera, NavalWorld water = null)
        {
            if (occupied) Leave();
            voyageEnded = false;
            suicideHeldSeconds = 0d;
            suicideConsumed = false;
            homeShip = owner;
            AssignVoice(0);
            sea = water ? water : FindFirstObjectByType<NavalWorld>();
            view = camera;
            transform.SetParent(owner.transform, true);
            gameObject.layer = 2; // Camera and line-of-sight queries ignore the sailor.
            motor = GetComponent<CharacterController>();
            if (!motor) motor = gameObject.AddComponent<CharacterController>();
            SetSwimCapsule(false);
            motor.slopeLimit = 69f;
            motor.skinWidth = SkinWidth;
            motor.minMoveDistance = 0f;
            motor.enableOverlapRecovery = true;
            if (sailor == null) sailor = new SailorModel(transform);
            life.Restore();
            pistolCooldown = 0f;
            BindShip(owner);
            view.nearClipPlane = 0.045f;
            Recover();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            UpdateCamera(1f);
        }

        private void BindShip(NavalShip owner)
        {
            ClearAmmunition();
            ship = owner;
            stations.Clear();
            GalleonRig rig = owner.Rig;
            Add(Role.Helm, -1, rig.Helm, "舵轮");
            AddMany(Role.Pump, rig.Pumps, "舱底泵");
            AddMany(Role.Gun, rig.Guns, "舷炮");
            AddMany(Role.AmmoChest, rig.AmmoBoxStands, "弹药箱");
            for (int i = 0; i < rig.SwivelGuns.Length; i++)
                Add(Role.Swivel, i, rig.SwivelGuns[i].Station, "旋转炮");
            AddMany(Role.Leak, rig.LeakInside, "船壳破口");
            safeFloor = owner.transform.InverseTransformPoint(rig.Spawn.position).y - 12f;
            if (rig.LeakInside != null && rig.LeakInside.Length > 0)
            {
                float lowest = float.PositiveInfinity;
                foreach (var leak in rig.LeakInside)
                    if (leak) lowest = Mathf.Min(lowest, owner.transform.InverseTransformPoint(leak.position).y);
                if (!float.IsInfinity(lowest)) safeFloor = lowest - 2.4f;
            }
        }

        private void Add(Role role, int index, Transform target, string title)
        {
            if (target) stations.Add(new Post { role = role, index = index, target = target, title = title });
        }

        private void AddMany(Role role, Transform[] targets, string title)
        {
            if (targets == null) return;
            for (int i = 0; i < targets.Length; i++)
            {
                string name = title;
                if (role == Role.Gun && targets[i])
                {
                    bool starboard = Vector3.Dot(targets[i].forward, ship.transform.right) > 0f;
                    name = (starboard ? "右" : "左") + title;
                }
                Add(role, i, targets[i], name);
            }
        }

        private void Recover()
        {
            Transform spawn = ship.Rig.Spawn;
            Vector3 heading = ship.transform.InverseTransformDirection(spawn.forward);
            StandOnDeck(ship.transform.InverseTransformPoint(spawn.position) + Vector3.up * .04f,
                Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg);
        }

        private void StandOnDeck(Vector3 localFoot, float heading)
        {
            vaultDeck = null;
            if (occupied) Leave();
            ClearAmmunition();
            SetWeapon(CrewWeapon.None);
            motor.enabled = false;
            transform.SetParent(ship.transform, false);
            transform.SetLocalPositionAndRotation(localFoot, Quaternion.identity);
            SetSwimCapsule(false);
            motor.enabled = true;
            movement = Movement.Deck;
            ladder = null;
            releasedLadder = null;
            airDirection = Vector3.zero;
            yaw = heading;
            pitch = 3f;
            sailor.Face(yaw, true, 0f);
            verticalSpeed = stride = workPhase = 0f;
            Prompt = "";
            sailor.Place(Vector3.zero, 1f);
            sailor.Pose("Idle", 0f, 1f);
            Physics.SyncTransforms();
        }

        private void Update()
        {
            if (!CanContinueVoyage)
            {
                StopMedicine();
                SetRepairAudio(false);
                return;
            }
            if (Time.timeScale <= 0f)
            {
                CancelSuicideHold();
                return;
            }
            if (!ReadDeviceInput)
            {
                UpdateLife();
                return;
            }
            CrewCommand command = CrewCommand.Read();
            // The game shell owns pause/menu state. A released cursor must not steer the view.
            if (Cursor.lockState != CursorLockMode.Locked) command.Look = Vector2.zero;
            Tick(command, Time.deltaTime);
        }

        // The keyboard, replay checks and accessibility controls use this same path.
        public void Tick(CrewCommand command, float deltaTime)
        {
            if (!CanContinueVoyage) return;
            if (Time.timeScale <= 0f)
            {
                CancelSuicideHold();
                return;
            }
            if (deltaTime <= 0f) return;
            UpdateSuicide(command.SuicideHeld, deltaTime);
            float elapsedSeconds = deltaTime;
            deltaTime = Mathf.Min(deltaTime, 0.08f);
            Physics.SyncTransforms(); // Ship translation and listing precede all deck queries.
            didWork = false;
            if (!IsAiming && !IsSwivelAiming)
            {
                yaw = Mathf.Repeat(yaw + command.Look.x * 0.115f, 360f);
                pitch = Mathf.Clamp(pitch - command.Look.y * 0.10f, IsDead ? 3f : -80f, IsDead ? 62f : 80f);
                if (IsDead)
                    deathOrbitDistance = Mathf.Clamp(deathOrbitDistance - command.Zoom * 0.35f, 1.35f, 5.2f);
            }

            if (UpdateLife()) return;
            if (!IsSwimming && ship.Flooding.IsSunk)
                EnterSea();
            if (IsSwimming)
            {
                Swim(command, deltaTime);
                return;
            }
            if (IsClimbing)
            {
                Climb(command, deltaTime);
                return;
            }
            if (TickBoardingCrossing(command, deltaTime)) return;

            if (occupied)
            {
                if (active.role == Role.Gun && ship.IsGunSubmerged(active.index))
                {
                    FinishWork(active.title + "已被淹没");
                }
                else if (command.UsePressed ||
                    (active.role == Role.Helm && !MaySteer) || !IsAvailable(active) || !InReach(active, 1.7f, out _))
                {
                    Leave();
                    Prompt = "";
                }
                else
                {
                    FacePost(deltaTime);
                    Operate(command, deltaTime, elapsedSeconds);
                }
                AnimateSailor(0f, deltaTime);
                return;
            }

            var deckLadder = LadderAtLanding();
            if (deckLadder != null && command.Move.y < -.1f && !command.JumpPressed &&
                MoveDirection(command.Move).x * Mathf.Sign(deckLadder.bottom.x) > .35f &&
                (transform.localPosition.x - deckLadder.landing.x) * Mathf.Sign(deckLadder.bottom.x) >= DeckStepReach - SkinWidth)
            {
                var path = new LadderPath(deckLadder);
                GripLadder(ship, deckLadder, path, path.AtDeckEdge, transform.localPosition.z, deltaTime);
                Climb(command, deltaTime);
                return;
            }
            float walked = Walk(command, deltaTime);
            if (IsDead) return;
            BindLandingDeck();
            if ((IsJumping || verticalSpeed < 0f) && TryCatchLadder(MoveDirection(command.Move), deltaTime)) return;
            if (IsInOpenSea())
            {
                EnterSea();
                Swim(default, deltaTime);
                return;
            }
            if (transform.localPosition.y < safeFloor) Recover();
            if (IsJumping)
            {
                Prompt = "";
            }
            else if (TryGetInteractionTarget(out Post post))
            {
                Prompt = ApproachPrompt(post);
                if (deckLadder != null) Prompt += "    S  下梯";
                if (command.UsePressed && CanTakePost(post))
                {
                    if (post.role == Role.AmmoChest)
                    {
                        TakeSupply(post.supply);
                        AnimateSailor(walked, deltaTime);
                        return;
                    }
                    if (!ship.Company || ship.Company.TryTakePlayerPost(this, post.role, post.index))
                        EnterPost(post, deltaTime, elapsedSeconds);
                }
            }
            else Prompt = deckLadder != null ? "S  下梯" : "";
            if (!occupied && !IsJumping && ship.BoardingAlongside && ship.Company.TryBoardingPassage(out var rail) &&
                (transform.localPosition - rail).sqrMagnitude < 2f * 2f)
                Prompt += (Prompt.Length > 0 ? "    " : "") + "朝对面船舷移动可登船";
            if (!occupied && command.WeaponKey != CrewWeapon.None) ClearAmmunition();
            bool firePistol = !occupied && CarriedAmmo == CannonAmmo.None && TickCombat(command, elapsedSeconds, deltaTime);
            if (!occupied && CarriedAmmo != CannonAmmo.None && Prompt.Length == 0)
                Prompt = "手持" + AmmoName(CarriedAmmo) + "，前往舷炮";
            AnimateSailor(walked, deltaTime);
            if (firePistol)
            {
                Physics.SyncTransforms(); // Use the raised muzzle at this frame's actual deck position.
                FirePistol();
            }
        }

        internal bool TryStartAtHelm()
        {
            if (!CanContinueVoyage || IsDead || ship != homeShip || !MaySteer) return false;
            if (IsAtHelm) return true;
            foreach (var post in stations)
            {
                if (post.role != Role.Helm ||
                    !CrewStationFit.TryGetPose(ship, Role.Helm, -1, post.target, transform.position, out var foot, out var forward))
                    continue;
                if (occupied) Leave();
                if (ship.Company && !ship.Company.TryTakePlayerPost(this, Role.Helm, -1)) return false;
                if (!InReach(post, InteractionRange, out _))
                {
                    var heading = ship.transform.InverseTransformDirection(forward);
                    var localFoot = ship.transform.InverseTransformPoint(foot);
                    StandOnDeck(localFoot + Vector3.up * SkinWidth, Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg);
                }
                EnterPost(post, 1f, 0f);
                AnimateSailor(0f, 1f);
                UpdateCamera(1f);
                return true;
            }
            return false;
        }

        void EnterPost(Post post, float dt, float elapsed)
        {
            if (post.role == Role.Gun && reservedGun != post.index) reservedGun = -1;
            if (post.role != Role.Gun) ClearAmmunition();
            SetWeapon(CrewWeapon.None);
            active = post;
            occupied = true;
            workPhase = 0f;
            gunYaw = 0f;
            gunPitch = 0f;
            if (post.role == Role.Gun) sightAmmo = ship.GetGunLoad(post.index);
            if (post.role == Role.Swivel) ReadSwivelAim(post.index);
            hasStance = CrewStationFit.TryGetPose(ship, post.role, post.index, post.target, transform.position,
                out var foot, out var forward);
            if (hasStance)
            {
                // The first-person eye and hurtbox share the sailor's feet. Keep both where the helm was taken.
                stationFoot = transform.InverseTransformPoint(post.role == Role.Helm ? sailor.Foot : foot);
                stationFacing = ship.transform.InverseTransformDirection(forward);
            }
            FacePost(dt);
            Operate(default, dt, elapsed);
        }

        private void AnimateSailor(float walked, float dt)
        {
            sailor.Place(occupied && hasStance ? stationFoot : Vector3.zero, dt);
            if (!occupied)
            {
                stride = Mathf.Repeat(stride + walked / 1.6f, 1f);
                bool moving = IsJumping || walked > .0005f;
                if (CarriedAmmo != CannonAmmo.None) sailor.PoseCarry(CarriedAmmo, moving, stride, dt);
                else if (Weapon == CrewWeapon.Pistol) PosePistol(moving, dt);
                else if (attackClip != null) sailor.Pose(attackClip, attackTime / attackLength, dt * CutlassSwingSpeed);
                else if (Weapon == CrewWeapon.Cutlass && !moving) sailor.Pose("CutlassSlash", 0f, dt);
                else sailor.Pose(moving ? "Run" : "Idle", stride, dt);
                return;
            }

            bool small = ship.Definition.Type == ShipType.Sloop;
            string clip = active.role switch
            {
                Role.Helm => small ? "HelmSmall" : "HelmMedium",
                Role.Gun when small => "GunSmall",
                Role.Swivel => small ? "GunSmall" : "GunMediumUpper",
                Role.Gun => ship.Rig.transform.InverseTransformPoint(active.target.position).y < ship.Definition.Data.mainDeck
                    ? "GunMediumLower" : "GunMediumUpper",
                Role.Pump => small ? "PumpSmall" : "PumpMedium",
                Role.Leak or Role.Unhook => "Repair",
                _ => "Idle"
            };
            sailor.Pose(clip, workPhase, dt);
        }

        private bool NeedsPumping => ship.Flooding.WaterLevel01 > 0f || ship.Flooding.ActiveLeaks > 0;
        private bool MaySteer => ship == homeShip && (!ship.Company || ship.Company.CanSteer(this));

        private bool CanTakePost(Post post)
        {
            if (post.role == Role.Helm) return MaySteer;
            if (post.role == Role.Gun) return !ship.IsGunSubmerged(post.index);
            return post.role != Role.Pump || NeedsPumping;
        }

        private string ApproachPrompt(Post post)
        {
            if (post.role == Role.Unhook) return "E  拆除钩爪（10秒）";
            if (post.role == Role.Helm) return MaySteer ? "E  掌舵" : "舵轮仅限本船船长";
            if (post.role == Role.Pump) return NeedsPumping ? "E  使用舱底泵排水" : "舱底泵  舱水已排干";
            if (post.role == Role.Leak) return "E  修补船壳破口";
            if (post.role == Role.AmmoChest) return "E  拿取" + AmmoName(post.supply);
            if (post.role == Role.Swivel) return "E  瞄准" + post.title;
            if (post.role == Role.Gun)
            {
                if (ship.IsGunSubmerged(post.index)) return post.title + "已被淹没";
                if (ship.CanLoad(post.index, CarriedAmmo)) return "E  装填" + AmmoName(CarriedAmmo) + "（1秒）";
                if (!ship.IsLoaded(post.index)) return MissingSupply(post.index);
                return "E  瞄准" + post.title + " · " + AmmoName(ship.GetGunLoad(post.index));
            }
            return "E  " + post.title;
        }

        private bool IsAvailable(Post post)
        {
            if (post.role == Role.AmmoChest) return !ship.IsBoarding && !ship.Flooding.IsSunk && post.target;
            if (post.role == Role.Swivel)
                return ship == homeShip && !ship.IsBoarding && !ship.Flooding.IsSunk && post.target;
            if (ship.IsBoarding && (post.role == Role.Helm || post.role == Role.Gun)) return false;
            return post.target && (post.role != Role.Unhook || ship.IsBoarding) &&
                (post.role != Role.Leak || ship.Flooding.IsLeaking(post.index));
        }

        private bool InReach(Post post, float range, out float distance)
        {
            if (post.role == Role.AmmoChest)
            {
                distance = Vector3.Distance(transform.position, post.target.position);
                return distance <= Mathf.Min(range, .95f) &&
                    Mathf.Abs(Vector3.Dot(transform.position - post.target.position, ship.transform.up)) < .9f;
            }
            if (post.role == Role.Swivel)
            {
                distance = Vector3.Distance(transform.position + ship.transform.up * .9f, post.target.position);
                return distance <= range;
            }
            return CanReach(transform.position, ship.transform.up, post.target, post.role == Role.Leak, range, out distance);
        }

        internal static bool CanStandAndRepair(Transform hull, Vector3 localStand, Transform patch)
        {
            Vector3 up = hull.up;
            Vector3 stand = hull.TransformPoint(localStand);
            if (!Physics.Raycast(stand + up * .18f, -up, out var deck, .36f, WorldMask, QueryTriggerInteraction.Ignore) ||
                !deck.transform.IsChildOf(hull) || Vector3.Dot(deck.normal, up) <= .36f)
                return false;

            Vector3 foot = deck.point + up * (SkinWidth * 2f);
            if (Physics.CheckCapsule(foot + up * BodyRadius, foot + up * (BodyHeight - BodyRadius), BodyRadius,
                    WorldMask, QueryTriggerInteraction.Ignore))
                return false;
            return CanReach(foot, up, patch, true, InteractionRange, out _);
        }

        private static bool CanReach(Vector3 foot, Vector3 up, Transform target, bool repair, float range, out float distance)
        {
            Vector3 start = foot + up * 1.02f;
            Vector3 end = target.position;
            Vector3 delta = end - start;
            distance = delta.magnitude;
            if (distance > range || Mathf.Abs(Vector3.Dot(delta, up)) > 1.05f) return false;
            if (repair && Vector3.Dot(start - end, target.forward) < 0.03f) return false;
            return distance < 0.14f || !Physics.Raycast(start, delta / distance, distance - 0.12f,
                WorldMask, QueryTriggerInteraction.Ignore);
        }

        private bool TryGetInteractionTarget(out Post result)
        {
            result = default;
            Vector3 eye = EyePosition;
            Vector3 forward = LookRotation * Vector3.forward;
            const float minAlignment = .7660444f; // 40 degrees from the center of the view.
            float Alignment(Vector3 point) => Vector3.Dot(forward, (point - eye).normalized);
            float bestAlignment = minAlignment;
            float bestDistance = float.PositiveInfinity;
            if (ship.IsBoarding && ship.Company && ship.Company.HookWork)
            {
                var hook = new Post { role = Role.Unhook, index = -1, target = ship.Company.HookWork, title = "钩爪" };
                float alignment = Alignment(hook.target.position);
                if (alignment >= minAlignment && InReach(hook, InteractionRange, out float distance))
                {
                    result = hook;
                    bestAlignment = alignment;
                    bestDistance = distance;
                }
            }

            foreach (var post in stations)
            {
                if (!IsAvailable(post) || !InReach(post, InteractionRange, out float distance)) continue;
                if (post.role == Role.AmmoChest)
                {
                    if (!TryAimSupply(post.index, out var supply)) continue;
                    result = post;
                    result.supply = supply;
                    return true;
                }
                Vector3 point = post.role == Role.Swivel ? ship.Rig.SwivelGuns[post.index].Barrel.position : post.target.position;
                float alignment = Alignment(point);
                if (alignment < bestAlignment || (alignment == bestAlignment && distance >= bestDistance)) continue;
                if (post.role == Role.Leak && !CanSeePatch(eye, point)) continue;
                bestAlignment = alignment;
                bestDistance = distance;
                result = post;
            }
            return result.target;
        }

        private static bool CanSeePatch(Vector3 start, Vector3 surface)
        {
            Vector3 delta = surface - start;
            return delta.magnitude < .12f || !Physics.Raycast(start, delta.normalized, delta.magnitude - .12f,
                WorldMask, QueryTriggerInteraction.Ignore);
        }

        private void FacePost(float dt)
        {
            if (hasStance)
            {
                sailor.Face(Mathf.Atan2(stationFacing.x, stationFacing.z) * Mathf.Rad2Deg, false, dt);
                return;
            }
            Vector3 direction = active.role == Role.Gun || active.role == Role.Helm
                ? active.target.forward : active.target.position - transform.position;
            Vector3 local = ship.transform.InverseTransformDirection(direction);
            if (local.x * local.x + local.z * local.z > .001f)
                sailor.Face(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, false, dt);
        }

        private float Walk(CrewCommand command, float dt)
        {
            Vector3 up = ship.transform.up;
            Vector3 before = transform.position;
            Vector3 local = MoveDirection(command.Move);
            Vector3 desired = ship.transform.TransformDirection(local);
            bool ground = Physics.SphereCast(before + up * 0.38f, 0.145f, -up,
                out RaycastHit contact, 0.49f, WorldMask, QueryTriggerInteraction.Ignore)
                && Vector3.Dot(contact.normal, up) > 0.34f && (motor.isGrounded || contact.distance < .34f);
            bool walking = local.sqrMagnitude > 0.001f;
            if (command.JumpPressed && ground && !IsJumping)
            {
                movement = Movement.Jump;
                verticalSpeed = Mathf.Sqrt(2f * Gravity * JumpHeight);
                airDirection = local;
            }
            // Keep an idle sailor planted on steep stair ramps and on a turning or rolling deck.
            float rise;
            if (ground && !IsJumping && verticalSpeed >= -SafeLandingSpeed)
            {
                verticalSpeed = 0f;
                if (!walking) return 0f;
                desired = Vector3.ProjectOnPlane(desired, contact.normal).normalized * local.magnitude;
                rise = -.45f * dt;
            }
            else
            {
                float oldSpeed = verticalSpeed;
                verticalSpeed = Mathf.Max(-14f, oldSpeed - Gravity * dt);
                rise = (oldSpeed + verticalSpeed) * .5f * dt;
                if (IsJumping)
                {
                    if (walking) airDirection = local;
                    desired = ship.transform.TransformDirection(airDirection);
                }
            }
            float speed = command.Sprint || IsJumping ? RunSpeed : 2.24f;
            CollisionFlags flags = motor.Move(desired * (speed * dt) + up * rise);
            if ((flags & CollisionFlags.Above) != 0 && verticalSpeed > 0f) verticalSpeed = 0f;
            if ((flags & CollisionFlags.Below) != 0 && rise <= 0f)
            {
                float impactSpeed = -verticalSpeed;
                verticalSpeed = 0f;
                movement = Movement.Deck;
                if (impactSpeed > SafeLandingSpeed)
                    TakeDamage(Mathf.CeilToInt((impactSpeed - SafeLandingSpeed) * 25f));
            }
            if (walking && !IsDead && Weapon != CrewWeapon.Cutlass && !IsPistolAiming)
                sailor.Face(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, false, dt);
            return Vector3.ProjectOnPlane(transform.position - before, up).magnitude;
        }

        private void Operate(CrewCommand command, float dt, float elapsedSeconds)
        {
            string action;
            switch (active.role)
            {
                case Role.Swivel:
                    OperateSwivel(command);
                    return;
                case Role.Helm:
                    ship.SetHelm(command.Move.x);
                    if (command.SailChange != 0) ship.ChangeSail(command.SailChange);
                    didWork = Mathf.Abs(command.Move.x) > .05f || command.SailChange != 0;
                    action = ship.OrderedSailStep switch
                    {
                        0 => "A/D 转舵   W 加速",
                        1 => "A/D 转舵   W 加速   S 减速（停船）",
                        _ => "A/D 转舵   S 减速"
                    };
                    break;
                case Role.Gun:
                    OperateBroadside(command, dt, elapsedSeconds);
                    return;
                case Role.Pump:
                    // Drain and ingress use the same elapsed time, even on a long movement frame.
                    ship.Flooding.Pump(elapsedSeconds, this);
                    if (!NeedsPumping)
                    {
                        FinishWork("舱底泵  舱水已排干");
                        return;
                    }
                    didWork = true;
                    HoldProgress = ship.Flooding.WaterLevel01;
                    int percent = Mathf.CeilToInt(HoldProgress * 100f);
                    action = percent == 0 ? "排水中   船壳仍在漏水" : $"排水中   舱水 {percent}%";
                    break;
                case Role.Unhook:
                    SetRepairAudio(true);
                    if (AdvanceWork(ShipCompany.UnhookSeconds, elapsedSeconds) && ship.TryDetachGrapple(this))
                    {
                        if (occupied) Leave();
                        Prompt = "已拆除钩爪";
                        return;
                    }
                    action = "正在拆除钩爪";
                    break;
                default:
                    SetRepairAudio(true);
                    if (AdvanceWork(HullRepairSeconds, elapsedSeconds) && ship.Flooding.Repair(active.index, this))
                    {
                        FinishWork("已封堵破口");
                        return;
                    }
                    action = "正在修补破口";
                    break;
            }
            if (didWork) workPhase = Mathf.Repeat(workPhase + dt * 1.35f, 1f);
            if (active.role == Role.Pump) ship.Rig.SetPumpStroke(active.index, workPhase);
            Prompt = action + "   E 离开";
        }

        private bool AdvanceWork(float duration, float dt)
        {
            didWork = true;
            holdProgress = System.Math.Min(1d, holdProgress + (double)dt / duration);
            return holdProgress >= 1d || Mathf.Approximately((float)holdProgress, 1f);
        }

        private void FinishWork(string message)
        {
            Leave();
            Prompt = message;
        }

        internal void EndVoyage(NavalShip sunkShip)
        {
            voyageEnded = true;
            ClearAmmunition();
            if (occupied) Leave();
            SetWeapon(CrewWeapon.None);
            if (!IsDead && !IsSwimming) sailor.Pose("Idle", 0f, 1f);
            sailor.SetVisible(true);
            Prompt = "";
            // Frame the flooded weather deck even when the sailor was below it or on the raised stern.
            float length = sunkShip.Definition.Length;
            float deckHeight = sunkShip.Flooding.SinkingHeight + .6f;
            Vector3 eye = sunkShip.transform.TransformPoint(.54f * length, deckHeight + .42f * length, .13f * length);
            Vector3 deck = sunkShip.transform.TransformPoint(0f, deckHeight, sunkShip.Definition.PivotZ);
            view.fieldOfView = 52f;
            view.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(deck - eye, sunkShip.transform.up));
        }

        private void Leave()
        {
            lastGunShot = null;
            SetRepairAudio(false);
            if (ship.Company) ship.Company.ReleasePlayerPost(this);
            if (active.role == Role.Helm) ship.SetHelm(0f);
            if (active.role == Role.Pump) ship.Rig.SetPumpStroke(active.index, 0f);
            if (IsSwivelAiming)
                ship.Rig.SwivelGuns[active.index].ResetAim();
            occupied = false;
            hasStance = false;
            didWork = false;
            HoldProgress = 0f;
        }

        private void LateUpdate()
        {
            sailor?.ApplyPistolAim();
            if (view && CanContinueVoyage) UpdateCamera(Time.unscaledDeltaTime);
        }

        // Anchor to the fitted stance at a workstation and stay inside the movement capsule on deck.
        Vector3 EyePosition => sailor.Foot + transform.up * (IsSwimming ? SwimEyeHeight : EyeHeight);
        Quaternion LookRotation => transform.rotation * Quaternion.Euler(pitch, yaw, 0f);

        private void UpdateCamera(float dt)
        {
            Vector3 up = transform.up;
            if (IsSwivelAiming)
            {
                var muzzle = ship.Rig.SwivelGuns[active.index].Muzzle;
                view.fieldOfView = 52f;
                view.transform.SetPositionAndRotation(muzzle.position + muzzle.forward * .06f,
                    Quaternion.LookRotation(muzzle.forward, up));
                sailor.SetVisible(false);
                return;
            }
            if (IsAiming)
            {
                Vector3 barrel = NavalShip.ShotDirection(active.target, gunYaw, gunPitch);
                Vector3 eye = sightAmmo is CannonAmmo.Grape or CannonAmmo.Grapple
                    ? ship.Rig.GunMuzzles[active.index].position + barrel * .08f
                    : ship.GunSightPosition(active.target, barrel);
                view.fieldOfView = 52f;
                view.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(barrel, up));
                sailor.SetVisible(false);
                return;
            }

            if (IsDead)
            {
                Vector3 pivot = sailor.Foot + up * .32f;
                Vector3 offset = LookRotation * new Vector3(.16f, .06f, -deathOrbitDistance);
                float length = ClearCameraArm(pivot, offset, out var direction);
                length = ClipAgainstDeckUndersides(pivot, direction, length, up);
                deathCameraDistance = deathCameraDistance <= 0f || length < deathCameraDistance ? length
                    : Mathf.Lerp(deathCameraDistance, length, 1f - Mathf.Exp(-7f * dt));
                view.fieldOfView = 63f;
                view.transform.SetPositionAndRotation(pivot + direction * deathCameraDistance, LookRotation);
                return;
            }

            view.fieldOfView = IsPistolAiming ? 62f : 74f;
            view.transform.SetPositionAndRotation(EyePosition, LookRotation);
            sailor.ShowFirstPerson(view);
        }

        static float ClearCameraArm(Vector3 pivot, Vector3 offset, out Vector3 direction)
        {
            float distance = offset.magnitude;
            direction = offset / distance;
            return Physics.SphereCast(pivot, .13f, direction, out var obstacle, distance,
                WorldMask, QueryTriggerInteraction.Ignore) ? Mathf.Max(.045f, obstacle.distance - .035f) : distance;
        }

        private static float ClipAgainstDeckUndersides(Vector3 pivot, Vector3 direction, float length, Vector3 up)
        {
            // Deck colliders face up. Cast back towards the camera pivot to find a ceiling
            // from its solid side, stopping at the nearest deck in a stacked hold.
            if (Vector3.Dot(direction, up) <= .001f) return length;
            // Reserve clearance for exposed beams and the near plane below the deck.
            Vector3 top = pivot + up * .39f;
            const float segment = .75f;
            for (float start = 0f; start < length; start += segment)
            {
                float end = Mathf.Min(start + segment, length);
                if (Physics.Raycast(top + direction * end, -direction, out RaycastHit roof,
                        end - start + .004f, WorldMask, QueryTriggerInteraction.Ignore))
                    return Mathf.Max(.045f, end - roof.distance - .035f);
            }
            return length;
        }

        protected override void OnDisable()
        {
            if (ship && (IsSwivelAiming || (occupied && !gameObject.activeInHierarchy))) FinishWork("");
            if (!gameObject.activeInHierarchy) ClearAmmunition();
            CancelSuicideHold();
            StopMedicine();
            base.OnDisable();
        }

        private void OnDestroy()
        {
            if (ship && occupied) Leave();
        }
    }
}
