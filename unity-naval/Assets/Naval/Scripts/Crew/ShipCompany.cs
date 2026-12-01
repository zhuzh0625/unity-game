using System.Collections.Generic;
using UnityEngine;
using Role = Galleon.CrewPlayer.Role;

namespace Galleon
{
    public sealed partial class ShipCompany : MonoBehaviour
    {
        const int AimBandCount = 3;
        const int QuarterdeckShotInterval = 12;
        enum GunWork { Unavailable, Preload, Reload, Ready }

        // Each berth has a fixed manifest. Replacing an AI with the player leaves the other names in place.
        static readonly string[][] PirateNames =
        {
            new[] { "红胡子", "杰克", "银钩", "瑞德", "卡特", "独眼乔", "汉克", "巴克", "杜克", "山姆", "灰鸥", "铜扣" },
            new[] { "黑帆", "短笛", "贝克", "老鲨", "尼尔", "洛克" },
            new[] { "海狼", "凯特", "弗林", "罗伊", "石锚", "艾萨克" }
        };
        static readonly string[][] NavyNames =
        {
            new[] { "威廉", "亨利", "亚瑟", "爱德华", "托马斯", "乔治", "詹姆斯", "哈里", "路易", "查尔斯", "埃文", "奥斯汀" },
            new[] { "霍华德", "奥利弗", "克拉克", "米勒", "路易斯", "亚历克斯" },
            new[] { "理查德", "弗雷泽", "格兰特", "莱昂", "休斯", "加文" }
        };

        static string SailorName(NavalShip vessel, int slot)
        {
            var names = vessel.IsPirate ? PirateNames : NavyNames;
            int berth = vessel.FleetNumber - 1;
            if ((uint)berth < names.Length && (uint)slot < names[berth].Length) return names[berth][slot];
            return (vessel.IsPirate ? "海盗" : "海军") + vessel.FleetNumber + "号水手" + (slot + 1);
        }

        readonly List<CrewMate> mates = new();
        readonly List<(int dutyOrder, float distance, CrewMate mate, int gun)> gunCandidates = new();
        NavalShip ship, enemy;
        CrewDeckPaths paths;
        CrewMate deputy, aiAtWheel;
        CrewPlayer playerAtPost;
        Role playerRole;
        int playerIndex;
        int assignments, side = 1;
        float nextPlan, retryCaptainAt;
        bool hasSailed;
        bool fleetEngaging;
        int[] aimBandByGun, shotsByGun;
        Vector3[] gunFeet;
        GunWork[] gunWork;
        bool[] reservedGuns;

        public int Capacity => 1 + GunnerCount + DamageControlCount;
        public int GunnerCount { get; private set; }
        public int DamageControlCount { get; private set; }
        public CrewDamageTarget Captain { get; private set; }
        public CrewDamageTarget ActingCaptain { get { RefreshCaptain(); return deputy; } }
        public IReadOnlyList<CrewMate> Mates => mates;
        public int ShotsFired { get; private set; }
        public int LastShotSide { get; private set; }
        internal NavalShip TargetShip => enemy;
        internal int ShotsFiredByGun(int index) => shotsByGun[index];

        internal static int GetGunnerCount(ShipType type)
        {
            int port = 0, starboard = 0;
            foreach (var gun in ShipDefinition.For(type).Data.guns)
            {
                if (gun.forward.x > .5f) starboard++;
                else if (gun.forward.x < -.5f) port++;
            }
            return Mathf.Max(port, starboard);
        }
        internal static int GetDamageControlCount(ShipType type) => type == ShipType.Sloop ? 1 : 2;

        internal void Initialize(NavalShip owner, NavalShip opponent, CrewPlayer playerCaptain, CrewPlayer playerSailor = null)
        {
            ship = owner;
            enemy = opponent;
            ship.Company = this;
            GunnerCount = GetGunnerCount(ship.Definition.Type);
            DamageControlCount = GetDamageControlCount(ship.Definition.Type);
            int gunCount = ship.Rig.Guns.Length;
            aimBandByGun = new int[gunCount];
            shotsByGun = new int[gunCount];
            gunFeet = new Vector3[gunCount];
            gunWork = new GunWork[gunCount];
            reservedGuns = new bool[gunCount];
            if (ship.IsFleetShip) InitializeFleetGuns(gunCount);
            // Give both batteries the same spread independently of the rig's marker order.
            int port = 0, starboard = 0;
            for (int i = 0; i < aimBandByGun.Length; i++)
            {
                float across = ship.Definition.Data.guns[i].forward.x;
                if (across < -.5f) aimBandByGun[i] = port++ % AimBandCount;
                if (across > .5f) aimBandByGun[i] = starboard++ % AimBandCount;
                var gun = ship.Rig.Guns[i];
                if (CrewStationFit.TryGetPose(ship, Role.Gun, i, gun, ship.transform.position, out var foot, out _))
                    gunFeet[i] = ship.transform.InverseTransformPoint(foot);
            }
            Captain = playerCaptain;
            playerMember = playerCaptain ? playerCaptain : playerSailor;
            paths = new CrewDeckPaths(ship);
            // The navy roster continues after the pirate roster, regardless of creation order.
            int rosterStart = !ship.IsPirate && enemy && enemy.IsPirate
                ? 1 + GetGunnerCount(enemy.Definition.Type) + GetDamageControlCount(enemy.Definition.Type)
                : 0;
            for (int slot = playerCaptain ? 1 : 0; slot < Capacity; slot++)
            {
                if (playerSailor && slot == 1) continue;
                CrewDuty duty = slot == 0 ? CrewDuty.Captain : slot <= GunnerCount ? CrewDuty.Gunner : CrewDuty.DamageControl;
                var mate = new GameObject(SailorName(ship, slot)).AddComponent<CrewMate>();
                mate.transform.SetParent(ship.transform, false);
                mate.Initialize(ship, paths, slot, duty, paths.Spawn(slot, duty), rosterStart + slot);
                mates.Add(mate);
                if (slot == 0) Captain = mate;
            }
            if (ship.IsFleetShip)
            {
                // Acquire the nearest live hull before applying target-switch hysteresis.
                enemy = null;
                ChooseFleetTarget();
            }
        }

        void RefreshCaptain()
        {
            if (!ship || ship.IsBoarding) return;
            if (aiAtWheel && aiAtWheel.Health <= 0) RelinquishWheel();
            CrewMate next = null;
            if (Captain && Captain.Health <= 0)
            {
                if (deputy && deputy.Health > 0) return;
                if (!deputy && Time.time < retryCaptainAt) return;
                float nearest = float.PositiveInfinity;
                foreach (var mate in mates)
                {
                    if (mate.Health <= 0 || mate == Captain) continue;
                    float distance = mate.HelmWalkDistance();
                    if (distance < nearest)
                    {
                        nearest = distance;
                        next = mate;
                    }
                }
                retryCaptainAt = next ? 0f : Time.time + .32f;
            }
            else retryCaptainAt = 0f;
            if (next == deputy) return;
            if (deputy && deputy.Job == Role.Helm) deputy.ClearJob();
            deputy = next;
            RelinquishWheel();
            nextPlan = 0f;
        }

        internal bool CanSteer(CrewDamageTarget who)
        {
            RefreshCaptain();
            return who && who.Health > 0 && (who == Captain || who == deputy);
        }

        internal bool TryTakePlayerPost(CrewPlayer who, Role role, int index)
        {
            if (!who || who.Health <= 0 || (role == Role.Helm && !CanSteer(who))) return false;
            if (playerAtPost && playerAtPost != who) return false;
            playerAtPost = who;
            playerRole = role;
            playerIndex = index;
            foreach (var mate in mates)
                if (mate.Job == role && mate.JobIndex == index) mate.ClearJob();
            if (role == Role.Helm) RelinquishWheel();
            nextPlan = 0f;
            return true;
        }

        internal void ReleasePlayerPost(CrewPlayer who)
        {
            if (playerAtPost != who) return;
            playerAtPost = null;
            nextPlan = 0f;
        }

        bool PlayerUses(Role role, int index) =>
            (playerAtPost && playerAtPost.Health > 0 && playerRole == role && playerIndex == index) ||
            (role == Role.Gun && playerMember && playerMember.ReservesGun(ship, index));

        void Update()
        {
            if (!ship || ship.Flooding.IsSunk || Time.deltaTime <= 0f) return;
            if (ship.IsBoarding)
            {
                TickBoardingOrders();
                return;
            }
            RefreshCaptain();
            if (ship.IsFleetShip) ChooseFleetTarget();
            var commander = Captain.Health > 0 ? Captain as CrewMate : deputy;
            bool opposing = enemy && !enemy.Flooding.IsSunk;
            Vector3 delta = opposing ? Centre(enemy) - Centre(ship) : Vector3.zero;
            delta.y = 0f;
            float across = Vector3.Dot(delta, ship.transform.right);
            if (Mathf.Abs(across) > 2f && side != (across > 0f ? 1 : -1))
            {
                side = -side;
                nextPlan = 0f;
            }
            // A captain may leave a secure anchorage to help the crew. A new target
            // bearing or an opponent getting underway calls the captain back to the wheel.
            bool hold = !opposing || (hasSailed && ShotsFired > 0 && enemy.Anchored &&
                delta.magnitude < 65f && Mathf.Abs(across) > .95f * delta.magnitude);
            bool needsWheel = (deputy && Captain is CrewPlayer) || !hold || !ship.Anchored;
            if (Time.time >= nextPlan)
            {
                nextPlan = Time.time + .32f;
                Plan(commander, needsWheel, opposing);
            }
            if (commander && commander.Job == Role.Helm && commander.AtPost)
            {
                aiAtWheel = commander;
                Navigate(delta, hold);
            }
            else RelinquishWheel();
        }

        // CrewPlayer restores life in its own Update, after the company's orders.
        // Revoke a deputy's helm input before NavalShip integrates another frame.
        void LateUpdate()
        {
            if (deputy || aiAtWheel) RefreshCaptain();
        }

        static Vector3 Centre(NavalShip vessel) => vessel.transform.TransformPoint(0f,
            vessel.Definition.DryDraft, vessel.Definition.PivotZ);

        bool IsLiveEnemy(NavalShip vessel) => vessel && vessel.gameObject.activeInHierarchy &&
            vessel.IsPirate != ship.IsPirate && vessel.Flooding && !vessel.Flooding.IsSunk && !vessel.IsBoarding;

        void ChooseFleetTarget()
        {
            Vector3 origin = Centre(ship);
            var current = IsLiveEnemy(enemy) ? enemy : null;
            // Keep the helm on its present opponent until an alternative is appreciably closer.
            float bestDistance = current ? (Centre(current) - origin).sqrMagnitude * .81f : float.PositiveInfinity;
            var next = current;
            var fleet = ship.FleetShips;
            for (int i = 0; i < fleet.Count; i++)
            {
                var candidate = fleet[i];
                if (candidate == current || !IsLiveEnemy(candidate)) continue;
                float distance = (Centre(candidate) - origin).sqrMagnitude;
                if (distance >= bestDistance) continue;
                next = candidate;
                bestDistance = distance;
            }
            if (next == enemy) return;
            enemy = next;
            fleetEngaging = false;
            nextPlan = 0f;
        }

        internal void ResetFleetOrders()
        {
            RelinquishWheel();
            foreach (var mate in mates) mate.ClearJob();
            deputy = null;
            playerAtPost = null;
            enemy = null;
            System.Array.Clear(fleetGunTargets, 0, fleetGunTargets.Length);
            hasSailed = false;
            fleetEngaging = false;
            nextPlan = retryCaptainAt = 0f;
        }

        void Plan(CrewMate commander, bool needsWheel, bool opposing)
        {
            assignments = 0;
            GunWork bestGun = PrepareGuns(opposing);
            var water = ship.Flooding;
            bool soloGunner = bestGun >= GunWork.Reload && HasSingleAvailableMate() &&
                (bestGun == GunWork.Ready || (water.ActiveLeaks == 0 && water.WaterLevel01 == 0f));
            if (commander && needsWheel && !soloGunner && !PlayerUses(Role.Helm, -1))
            {
                assignments |= 1 << commander.Slot;
                if (!commander.Assign(Role.Helm)) commander.ClearJob();
            }

            if (!soloGunner && (water.ActiveLeaks > 0 || water.WaterLevel01 > 0f))
            {
                int firstRepair = -1;
                for (int i = 0; i < ship.Rig.LeakInside.Length; i++)
                {
                    if (!water.IsLeaking(i) || !Staff(Role.Leak, i, CrewDuty.DamageControl, ship.Rig.LeakInside[i])) continue;
                    firstRepair = i;
                    break;
                }
                bool needsPump = water.ActiveLeaks == 0 || water.WaterLevel01 >= .025f || PumpIsStaffed();
                if (needsPump)
                {
                    int pumps = water.WaterLevel01 > .35f ? ship.Rig.Pumps.Length : 1;
                    for (int i = 0; i < pumps; i++)
                        Staff(Role.Pump, i, CrewDuty.DamageControl, ship.Rig.Pumps[i]);
                }
                for (int i = 0; i < ship.Rig.LeakInside.Length; i++)
                    if (i != firstRepair && water.IsLeaking(i))
                        Staff(Role.Leak, i, CrewDuty.DamageControl, ship.Rig.LeakInside[i]);
            }
            // Walking routes use physics queries against the moving deck.
            if (bestGun != GunWork.Unavailable) Physics.SyncTransforms();
            StaffHookGun(GunWork.Ready);
            if (bestGun == GunWork.Ready) StaffGuns(GunWork.Ready);
            if (opposing) StaffReadySwivels();
            StaffHookGun(GunWork.Reload);
            if (bestGun >= GunWork.Reload) StaffGuns(GunWork.Reload);
            if (bestGun >= GunWork.Preload) StaffGuns(GunWork.Preload);
            if (commander && (assignments & 1 << commander.Slot) == 0 && !PlayerUses(Role.Helm, -1))
            {
                commander.Assign(Role.Helm);
                assignments |= 1 << commander.Slot;
            }
            foreach (var mate in mates)
                if (mate.Job.HasValue && (assignments & 1 << mate.Slot) == 0) mate.ClearJob();
        }

        bool HasSingleAvailableMate()
        {
            int count = 0;
            foreach (var mate in mates)
            {
                if (!mate.isActiveAndEnabled || mate.Health <= 0) continue;
                if (++count == 2) return false;
            }
            return count == 1;
        }

        GunWork PrepareGuns(bool opposing)
        {
            ChooseHookGun(opposing);
            if (!ship.IsFleetShip) return ClassifyGuns(opposing, null);

            System.Array.Clear(fleetGunCounts, 0, fleetGunCounts.Length);
            System.Array.Clear(fleetTargetStaffed, 0, fleetTargetStaffed.Length);
            // Empty guns cannot claim target coverage ahead of guns that can fire now.
            var loaded = ClassifyGuns(opposing, true);
            var empty = ClassifyGuns(opposing, false);
            return loaded > empty ? loaded : empty;
        }

        GunWork ClassifyGuns(bool opposing, bool? loaded)
        {
            GunWork best = GunWork.Unavailable;
            for (int i = 0; i < gunWork.Length; i++)
            {
                bool ready = ship.IsLoaded(i);
                if (loaded.HasValue && loaded.Value != ready) continue;
                reservedGuns[i] = false;
                var work = GunWork.Unavailable;
                if (ship.Rig.Guns[i] && !PlayerUses(Role.Gun, i) && !ship.IsGunSubmerged(i))
                {
                    bool canAim = opposing && (ship.IsFleetShip ? SelectFleetGunTarget(i) : TryAim(i, out _));
                    if (canAim) work = ready ? GunWork.Ready : GunWork.Reload;
                    else if (!ready) work = GunWork.Preload;
                }
                if (ship.IsFleetShip && work <= GunWork.Preload) fleetGunTargets[i] = null;
                gunWork[i] = work;
                if (work > best) best = work;
            }
            return best;
        }

        int GunSide(int index) => ship.Definition.Data.guns[index].forward.x > 0f ? 1 : -1;

        bool CanAssign(CrewMate mate) => mate.isActiveAndEnabled && mate.Health > 0 && (assignments & 1 << mate.Slot) == 0;

        void StaffGuns(GunWork work)
        {
            if (ship.IsFleetShip && work >= GunWork.Reload) CoverFleetTargets(work);

            // Honour an operator already at, or on the way to, a gun of this priority.
            foreach (var mate in mates)
            {
                if (!CanAssign(mate) || mate.Job != Role.Gun ||
                    gunWork[mate.JobIndex] != work || reservedGuns[mate.JobIndex]) continue;
                reservedGuns[mate.JobIndex] = true;
                assignments |= 1 << mate.Slot;
            }

            // Only vacancies need a route search. A gun directly overhead can be a long walk via the stairs.
            CollectGunCandidates(work);
            foreach (var candidate in gunCandidates)
            {
                if (reservedGuns[candidate.gun] || !CanAssign(candidate.mate)) continue;
                if (!candidate.mate.Assign(Role.Gun, candidate.gun)) continue;
                reservedGuns[candidate.gun] = true;
                assignments |= 1 << candidate.mate.Slot;
            }
        }

        void CollectGunCandidates(GunWork work, NavalShip target = null)
        {
            gunCandidates.Clear();
            for (int gun = 0; gun < gunWork.Length; gun++)
            {
                if (gunWork[gun] != work || reservedGuns[gun] || (target && fleetGunTargets[gun] != target)) continue;
                foreach (var mate in mates)
                {
                    if (!CanAssign(mate)) continue;
                    float distance = paths.WalkingDistance(mate.transform.localPosition, gunFeet[gun]);
                    if (float.IsPositiveInfinity(distance)) continue;
                    // The nearest hand takes a live shot; routine loading goes to gunners first.
                    int dutyOrder = work == GunWork.Ready || mate.Duty == CrewDuty.Gunner ? 0 : 1;
                    gunCandidates.Add((dutyOrder, distance, mate, gun));
                }
            }
            gunCandidates.Sort((a, b) => a.dutyOrder != b.dutyOrder
                ? a.dutyOrder.CompareTo(b.dutyOrder) : a.distance.CompareTo(b.distance));
        }

        bool PumpIsStaffed()
        {
            foreach (var mate in mates)
                if (mate.Job == Role.Pump && mate.Health > 0) return true;
            return false;
        }

        bool Staff(Role role, int index, CrewDuty preferred, Transform station)
        {
            if (!station || PlayerUses(role, index)) return false;
            int tried = assignments;
            while (true)
            {
                CrewMate best = null;
                float bestScore = float.PositiveInfinity;
                foreach (var mate in mates)
                {
                    if ((tried & 1 << mate.Slot) != 0 || !mate.isActiveAndEnabled || mate.Health <= 0 ||
                        (ship.IsBoarding && mate.CurrentDeck != ship)) continue;
                    float score = Vector3.Distance(mate.transform.position, station.position);
                    if (mate.Duty == preferred) score -= 100f;
                    if (mate.Job == role && mate.JobIndex == index) score -= 60f;
                    if (score >= bestScore) continue;
                    best = mate;
                    bestScore = score;
                }
                if (!best) return false;
                int bit = 1 << best.Slot;
                if (best.Assign(role, index))
                {
                    assignments |= bit;
                    return true;
                }
                tried |= bit;
            }
        }

        void Navigate(Vector3 delta, bool hold)
        {
            float distance = delta.magnitude;
            int sail = hold ? 0 : distance > 64f ? 2 : 1;
            if (ship.SailStep != sail) ship.ChangeSail(sail - ship.SailStep);
            if (!ship.Anchored) hasSailed = true;
            float bearing = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            if (hold) ship.SetHelm(0f);
            else if (ship.IsFleetShip)
            {
                SetCourse(ClearFleetCourse(FleetCombatCourse(distance, bearing)));
            }
            else
            {
                float offset = Mathf.Clamp(90f + (41f - distance) * 1.5f, 15f, 145f);
                SetCourse(bearing - side * offset);
            }
        }

        float FleetCombatCourse(float distance, float bearing)
        {
            const float pursuitRange = NavalShip.MaxShotRange + 40f;
            if (distance <= NavalShip.MaxShotRange) fleetEngaging = true;
            else if (distance >= pursuitRange) fleetEngaging = false;
            if (!fleetEngaging) return bearing;

            // Keep the selected battery facing the target while closing or opening the distance.
            float offset = Mathf.Lerp(75f, 105f, Mathf.InverseLerp(250f, 50f, distance));
            // If the target slips out of range, ease back into pursuit without reversing the helm at 500 m.
            float turn = Mathf.InverseLerp(pursuitRange, NavalShip.MaxShotRange, distance);
            return bearing - side * offset * turn;
        }

        float ClearFleetCourse(float heading)
        {
            Vector3 origin = Centre(ship);
            Vector3 ahead = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
            Vector3 right = new Vector3(ahead.z, 0f, -ahead.x);
            var fleet = ship.FleetShips;
            float nearest = float.PositiveInfinity;
            float detour = 0f;
            for (int i = 0; i < fleet.Count; i++)
            {
                var vessel = fleet[i];
                if (!vessel || vessel == ship || !vessel.gameObject.activeInHierarchy || vessel.Flooding.IsSunk) continue;
                Vector3 delta = Centre(vessel) - origin;
                float along = Vector3.Dot(delta, ahead);
                float clearance = (ship.Definition.Length + vessel.Definition.Length) * .5f + 5f;
                if (along <= 0f || along > 2.5f * clearance || along >= nearest) continue;
                float across = Vector3.Dot(delta, right);
                if (Mathf.Abs(across) >= clearance) continue;
                nearest = along;
                float turn = Mathf.Atan2(clearance - Mathf.Abs(across), along) * Mathf.Rad2Deg;
                detour = across > 1f ? -turn : turn;
            }
            return heading + detour;
        }

        void SetCourse(float heading)
        {
            float turn = Mathf.DeltaAngle(ship.Course, ship.ClearShoreCourse(heading));
            ship.SetHelm(Mathf.Clamp(turn / 15f, -1f, 1f));
        }

        void RelinquishWheel()
        {
            if (!aiAtWheel) return;
            ship.SetHelm(0f);
            aiAtWheel = null;
        }

        internal void FireReadyGun(CrewMate gunner)
        {
            if (ship.IsBoarding || ship.GrappleInFlight) return;
            int index = gunner.JobIndex;
            if (PlayerUses(Role.Gun, index) || !TryAim(index, out var angles)) return;
            if (!ship.Fire(index, angles.x, angles.y, gunner)) return;
            shotsByGun[index]++;
            ShotsFired++;
            LastShotSide = GunSide(index);
            nextPlan = 0f;
        }

        internal bool TryAim(int gunIndex, out Vector2 angles)
        {
            angles = default;
            if (aimBandByGun == null ||
                gunIndex < 0 || gunIndex >= aimBandByGun.Length) return false;
            NavalShip target = ship.IsFleetShip ? fleetGunTargets[gunIndex] : enemy;
            return TryAimAmmunition(gunIndex, target, out angles);
        }

        bool TryAimAtShip(int gunIndex, NavalShip enemy, out Vector2 angles)
        {
            angles = default;
            if (!IsLiveEnemy(enemy)) return false;
            Transform gun = ship.Rig.Guns[gunIndex];
            if (!gun) return false;

            Vector3 targetLocal = enemy.transform.InverseTransformPoint(gun.position);
            ShipDefinition hull = enemy.Definition;
            Vector3 bore = enemy.transform.InverseTransformDirection(gun.forward);
            float crossing = Mathf.Abs(bore.x) > .1f ? -targetLocal.x / bore.x : 0f;
            float projectedZ = targetLocal.z + bore.z * Mathf.Max(0f, crossing);
            float z = Mathf.Clamp(projectedZ, .18f * hull.Length, .82f * hull.Length);
            float targetSide = Mathf.Sign(targetLocal.x);
            bool hasRaisedQuarterdeck = hull.Type == ShipType.Brigantine;
            // Open with two ordinary hull shots. Count launches so ready guns never wait for one another.
            bool quarterdeckFirst = hasRaisedQuarterdeck && ShotsFired % QuarterdeckShotInterval == 2;
            if (quarterdeckFirst && TryAimAtQuarterdeck(enemy, gun, targetSide, projectedZ, out angles)) return true;

            // The top band follows the planking alongside the deck, even as the waterline rises.
            float high = Mathf.Max(hull.Data.mainDeck - .05f, hull.Data.deckCrown - .20f);
            float low = Mathf.Min(high - .60f, Mathf.Max(hull.DryDraft + .65f, enemy.Draft - .50f));
            int preferredBand = (aimBandByGun[gunIndex] + shotsByGun[gunIndex]) % AimBandCount;
            int direction = preferredBand == AimBandCount - 1 ? -1 : 1;
            for (int attempt = 0; attempt < AimBandCount; attempt++)
            {
                // If the preferred height is outside the traverse, try the remaining heights.
                int band = (preferredBand + direction * attempt + AimBandCount) % AimBandCount;
                float height = Mathf.Lerp(low, high, (float)band / (AimBandCount - 1));
                if (TryAimAtHullSection(enemy, gun, targetSide, z, height, out angles)) return true;
            }
            return hasRaisedQuarterdeck && !quarterdeckFirst && TryAimAtQuarterdeck(enemy, gun, targetSide, projectedZ, out angles);
        }

        bool TryAimAtQuarterdeck(NavalShip enemy, Transform gun, float sideSign, float projectedZ, out Vector2 angles)
        {
            // On the brigantine R06 the upper planking below the quarterdeck spans this aft section.
            var hull = enemy.Definition;
            float z = Mathf.Clamp(projectedZ, .08f * hull.Length, .12f * hull.Length);
            return TryAimAtHullSection(enemy, gun, sideSign, z, hull.Data.maxHullHeight - .20f, out angles);
        }

        bool TryAimAtHullSection(NavalShip enemy, Transform gun, float sideSign, float z, float height, out Vector2 angles)
        {
            float skin = enemy.Definition.HalfBreadth(z, height);
            if (skin > 0f)
                return TryAimAtTarget(enemy, gun, enemy.transform.TransformPoint(sideSign * skin, height, z), out angles);
            angles = default;
            return false;
        }

        bool TryAimAtTarget(NavalShip enemy, Transform gun, Vector3 target, out Vector2 angles)
        {
            angles = default;
            Vector3 origin = gun.position;
            Vector3 offset = target - origin;
            if (!NavalShip.IsWithinShotRange(origin, target)) return false;
            Vector3 targetMotion = enemy.ShotCarryVelocity;
            Vector3 relativeMotion = targetMotion - ship.ShotCarryVelocity;
            float travel = 0f;
            Vector3 sightLine = offset;
            // Refine the travel time against the same motion used by the in-game projectile.
            // A level-distance estimate alone puts long shots short of the selected strip of hull.
            for (int i = 0; i < 8; i++)
            {
                float next = Mathf.Max(0f, sightLine.magnitude - NavalShip.ShotSpawnOffset) / NavalShip.ShotSpeed;
                float difference = Mathf.Abs(next - travel);
                travel = next;
                sightLine = offset + relativeMotion * travel;
                sightLine.y += .5f * NavalShip.ShotDrop * travel * travel;
                if (difference < .0005f) break;
            }
            if (!NavalShip.IsWithinShotRange(origin, target + targetMotion * travel)) return false;
            Vector3 local = gun.InverseTransformDirection(sightLine);
            angles = new Vector2(Mathf.Atan2(local.x, local.z), Mathf.Atan2(local.y,
                Mathf.Sqrt(local.x * local.x + local.z * local.z))) * Mathf.Rad2Deg;
            return Mathf.Abs(angles.x) <= NavalShip.MaxGunYaw &&
                angles.y >= NavalShip.MinGunPitch && angles.y <= NavalShip.MaxGunPitch &&
                (!ship.IsFleetShip || ClearFleetShot(enemy, origin, sightLine.normalized, travel));
        }

        void OnDisable()
        {
            RelinquishWheel();
            foreach (var mate in mates)
                if (mate && mate.Job.HasValue) mate.ClearJob();
            nextPlan = 0f;
        }
    }
}
