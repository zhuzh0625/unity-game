using UnityEngine;
using UnityEngine.Pool;
using System.Collections;
using System.Collections.Generic;

namespace Galleon
{
    public enum CannonAmmo { None, Powder, Round, Grape, Grapple }

    [DefaultExecutionOrder(-150)]
    public sealed partial class NavalShip : MonoBehaviour
    {
        internal const float MaxGunYaw = 30f;
        internal const float MinGunPitch = -15f;
        internal const float MaxGunPitch = 6f;
        internal const float MaxShotRange = 500f;
        internal const float ShotSpeed = 180f;
        internal const float ShotDrop = 12f;
        internal const float ShotSpawnOffset = 1.4f;
        internal const double BroadsideFireDelay = .5d;
        internal const double SailOrderDelay = 1d;

        public ShipDefinition Definition { get; private set; }

        public GalleonRig Rig { get; private set; }
        public ShipCompany Company { get; internal set; }
        public HullFlooding Flooding { get; private set; }
        public int SailStep { get; private set; }
        internal int OrderedSailStep { get; private set; }
        public bool Anchored => SailStep == 0;
        public float Speed { get; private set; }
        internal Vector3 ShotCarryVelocity => transform.forward * Speed;
        public float Rudder { get; private set; }
        public float Course { get; private set; }
        public bool IsPirate { get; private set; }
        internal IReadOnlyList<NavalShip> FleetShips { get; set; }
        internal bool IsFleetShip => FleetShips != null;
        internal event System.Action<NavalShip> FleetSunk;
        internal Vector3 SpawnCentre { get; private set; }
        float spawnHeading;
        internal double FleetRespawnAt { get; private set; }
        const float SinkDuration = 6f;
        readonly List<Collider> sinkingColliders = new();
        Coroutine descent;
        internal float RespawnSecondsRemaining => IsFleetShip && Flooding.IsSunk
            ? Mathf.Max(0f, (float)(FleetRespawnAt - Time.timeAsDouble)) : 0f;
        public int HitsLanded { get; private set; }
        internal int EnemyCrewKills
        {
            get
            {
                int total = 0;
                foreach (var sailor in scoringCrew) total += sailor.Kills;
                return total;
            }
        }
        internal int FleetNumber { get; set; } = 1;
        readonly List<SailorScore> scoringCrew = new();
        internal IReadOnlyList<SailorScore> ScoringCrew => scoringCrew;
        internal void RegisterSailor(SailorScore score) => scoringCrew.Add(score);
        public float Draft
        {
            get
            {
                if (!Flooding) return Definition.DryDraft;
                // The bilge starts below the sea. By the first gun deck, inside water and
                // outside mean sea level must meet at the ports, including as the ship refloats.
                float height = Flooding.WaterHeight;
                float bilgeFill = Mathf.InverseLerp(Flooding.DryHeight, Definition.EqualizationHeight, height);
                return height + (Definition.DryDraft - Flooding.DryHeight) * (1f - bilgeFill);
            }
        }

        CannonAmmo[] loaded;
        Coroutine[] ignitions;
        Vector2 centre; // World X/Z of the amidships pivot.
        float requestedHelm;
        readonly Queue<(double due, int step)> sailOrders = new();
        float sailDisplay;
        float wavePhase;

        public void Initialize(bool pirate, Vector3 centreAtSea, float course, ShipType type = ShipType.Sloop)
        {
            Definition = ShipDefinition.For(type);
            IsPirate = pirate;
            SpawnCentre = centreAtSea;
            spawnHeading = course;
            wavePhase = pirate ? 0f : 2.2f;
            PlaceAtSea(centreAtSea, course, 0f);
            Rig = GalleonRig.Create(transform, pirate, Definition);
            footprint = HullFootprint.For(Rig);
            shorelineWorld = GetComponentInParent<NavalWorld>();
            loaded = new CannonAmmo[Rig.Guns.Length];
            ignitions = new Coroutine[loaded.Length];
            Flooding = gameObject.AddComponent<HullFlooding>();
            Flooding.Initialize(Rig);
            Flooding.Sunk += SettleOnSinking;
            ResetSwivelReload();
            Rig.SetSail(sailDisplay);
        }

        public void SetHelm(float input)
        {
            if (!Flooding.IsSunk && !IsBoarding) requestedHelm = Mathf.Clamp(input, -1f, 1f);
        }

        public void ChangeSail(int direction)
        {
            OrderSailStep(OrderedSailStep + System.Math.Sign(direction));
        }

        internal void OrderSailStep(int step)
        {
            step = Mathf.Clamp(step, 0, 2);
            if (Flooding.IsSunk || IsBoarding || step == OrderedSailStep) return;
            OrderedSailStep = step;
            sailOrders.Enqueue((Time.timeAsDouble + SailOrderDelay, step));
        }

        // Direct placement is used by scenario setup and validation.
        internal void SetSailStep(int step)
        {
            if (!Flooding.IsSunk && !IsBoarding) ResetSailOrders(Mathf.Clamp(step, 0, 2));
        }

        void ResetSailOrders(int step)
        {
            sailOrders.Clear();
            SailStep = OrderedSailStep = step;
        }

        bool HasGun(int index) => loaded != null && index >= 0 && index < loaded.Length && Rig.Guns[index];
        public CannonAmmo GetGunLoad(int index) => HasGun(index) ? loaded[index] : CannonAmmo.None;
        public bool IsLoaded(int index) => HasGun(index) && IsProjectile(loaded[index]);

        static bool IsProjectile(CannonAmmo ammo) =>
            ammo == CannonAmmo.Round || ammo == CannonAmmo.Grape || ammo == CannonAmmo.Grapple;

        internal bool IsIgniting(int index) => HasGun(index) && ignitions[index] != null;

        public bool CanFire(int index) => IsLoaded(index) && !IsIgniting(index) && !IsBoarding && !Flooding.IsSunk && !IsGunSubmerged(index) &&
            (loaded[index] != CannonAmmo.Grapple || GrappleReady);

        public bool IsGunSubmerged(int index)
        {
            // R13 gun markers are measured on the barrel axis in the moving ship.
            return HasGun(index) && Flooding.WaterHeight >= Rig.transform.InverseTransformPoint(Rig.Guns[index].position).y;
        }

        public bool CanLoad(int index, CannonAmmo cargo)
        {
            if (!HasGun(index) || IsBoarding || Flooding.IsSunk || IsGunSubmerged(index)) return false;
            if (cargo == CannonAmmo.Powder) return loaded[index] == CannonAmmo.None;
            return loaded[index] == CannonAmmo.Powder && IsProjectile(cargo) &&
                (cargo != CannonAmmo.Grapple || (GrappleReady && LoadedGrappleGun < 0));
        }

        public bool TryLoad(int index, CannonAmmo cargo, CrewDamageTarget worker = null)
        {
            if (!CanLoad(index, cargo)) return false;
            loaded[index] = cargo;
            worker?.Score?.AddPoints(20);
            return true;
        }

        public static Vector3 ShotDirection(Transform gun, float yaw, float pitch)
        {
            Vector3 lateral = Quaternion.AngleAxis(Mathf.Clamp(yaw, -MaxGunYaw, MaxGunYaw), gun.up) * gun.forward;
            return Quaternion.AngleAxis(-Mathf.Clamp(pitch, MinGunPitch, MaxGunPitch), Vector3.Cross(gun.up, lateral).normalized) * lateral;
        }

        internal static bool IsWithinShotRange(Vector3 origin, Vector3 point)
        {
            double x = (double)point.x - origin.x, z = (double)point.z - origin.z;
            return x * x + z * z <= MaxShotRange * MaxShotRange;
        }

        internal static bool TryGetShotRangeTime(Vector3 origin, Vector3 start, Vector3 velocity,
            float range, float maxTime, out float time)
        {
            time = 0f;
            double x = (double)start.x - origin.x, z = (double)start.z - origin.z;
            double remaining = (double)range * range - x * x - z * z;
            if (remaining <= 0d) return true;

            double vx = velocity.x, vz = velocity.z;
            double speedSquared = vx * vx + vz * vz;
            double along = x * vx + z * vz;
            if (speedSquared == 0d || maxTime * (2d * along + speedSquared * maxTime) < remaining) return false;

            // The spawn offset and the firing ship's motion can point along different axes.
            // Intersect the horizontal trajectory with the circle centred on the original gun position.
            time = (float)((System.Math.Sqrt(along * along + speedSquared * remaining) - along) / speedSquared);
            return true;
        }

        internal void GetShotLaunch(Vector3 gunPosition, Vector3 direction, out Vector3 start, out Vector3 velocity)
        {
            start = gunPosition + direction * ShotSpawnOffset;
            velocity = direction * ShotSpeed + ShotCarryVelocity;
        }

        internal static Vector3 ShotDisplacement(Vector3 velocity, float dt) =>
            velocity * dt + Vector3.down * (.5f * ShotDrop * dt * dt);

        internal Vector3 GunSightPosition(Transform gun, Vector3 direction)
        {
            // Gun markers sit at different depths behind the ports on each model. Follow the
            // sight line to the hull skin, including on the bow and stern chase guns.
            Transform hull = Rig.transform;
            Vector3 origin = hull.InverseTransformPoint(gun.position);
            Vector3 heading = hull.InverseTransformDirection(direction);
            float inside = 0f;
            float outside = Definition.Length + Definition.Beam;
            for (int i = 0; i < 12; i++)
            {
                float distance = (inside + outside) * .5f;
                Vector3 point = origin + heading * distance;
                if (Mathf.Abs(point.x) < Definition.HalfBreadth(point.z, point.y)) inside = distance;
                else outside = distance;
            }
            // Keep the near plane past the static barrel lip and the gunport lining.
            const float portClearance = .5f;
            return gun.position + direction * (outside + portClearance);
        }

        public bool Fire(int index, float yawDegrees, float pitchDegrees, CrewDamageTarget gunner = null)
            => Fire(index, yawDegrees, pitchDegrees, gunner, null);

        internal bool IgniteBroadside(int index, float yaw, float pitch, CrewPlayer gunner, CannonShotFeedback feedback)
        {
            if (!CanFire(index)) return false;
            ignitions[index] = StartCoroutine(FireAfterDelay(index, yaw, pitch, gunner, feedback));
            return true;
        }

        IEnumerator FireAfterDelay(int index, float yaw, float pitch, CrewPlayer gunner, CannonShotFeedback feedback)
        {
            double due = Time.timeAsDouble + BroadsideFireDelay;
            while (Time.timeAsDouble < due) yield return null;
            ignitions[index] = null;
            Fire(index, yaw, pitch, gunner, feedback);
        }

        void CancelIgnitions()
        {
            if (ignitions == null) return;
            for (int i = 0; i < ignitions.Length; i++)
            {
                if (ignitions[i] == null) continue;
                StopCoroutine(ignitions[i]);
                ignitions[i] = null;
            }
        }

        void OnDisable() => CancelIgnitions();

        internal bool Fire(int index, float yawDegrees, float pitchDegrees, CrewDamageTarget gunner, CannonShotFeedback feedback)
        {
            if (!CanFire(index)) return false;
            Transform gun = Rig.Guns[index];
            Vector3 direction = ShotDirection(gun, yawDegrees, pitchDegrees);
            CannonAmmo ammo = loaded[index];
            Vector3 origin = ammo == CannonAmmo.Round ? gun.position : Rig.GunMuzzles[index].position;
            loaded[index] = CannonAmmo.None;
            NavalAudio.Effect(NavalSound.Cannon, origin, this);
            NavalAudio.Voice(gunner, SailorLine.Attack);
            if (ammo == CannonAmmo.Grapple)
            {
                outgoingHook = GrappleTether.Launch(this, index, direction, gunner, feedback);
                return true;
            }
            if (ammo == CannonAmmo.Grape)
            {
                FireGrape(origin, direction, gunner, feedback);
                return true;
            }
            GetShotLaunch(origin, direction, out var start, out var velocity);
            GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "Round shot";
            ball.transform.position = start;
            ball.transform.localScale = Vector3.one * .32f;
            ball.GetComponent<Collider>().enabled = false;
            ball.GetComponent<MeshRenderer>().sharedMaterial = NavalWorld.ShotMaterial;
            ball.AddComponent<RoundShot>().Launch(this, velocity, gunner, origin, feedback);
            return true;
        }

        internal void RegisterHit() => HitsLanded++;

        void FinishMotion(float dt)
        {
            ApplyPose(Time.time);
            Rig.SetWheel(Rudder);
            float sailTarget = SailStep * .5f;
            if (!Mathf.Approximately(sailDisplay, sailTarget))
            {
                sailDisplay = Mathf.MoveTowards(sailDisplay, sailTarget, dt * .7f);
                Rig.SetSail(sailDisplay);
            }
        }

        void ApplyPose(float time)
        {
            float t = time + wavePhase;
            float draft = Draft;
            // As the remaining freeboard disappears, waves no longer lift the deck clear.
            float waveResponse = Mathf.Clamp01((Definition.SinkingHeight - draft) / .65f);
            float pitch = Mathf.Sin(t * .65f + centre.y * .05f) * .48f * waveResponse;
            float roll = (Mathf.Sin(t * .50f + centre.x * .07f) * 1.05f + Rudder * Mathf.Min(Speed, 5.8f) * .12f) * waveResponse;
            Quaternion rotation = Quaternion.Euler(pitch, Course, roll);
            float heave = Mathf.Sin(t * .63f + centre.y * .06f) * .095f * waveResponse;
            Vector3 amidships = new Vector3(centre.x, -draft + heave, centre.y);
            transform.SetPositionAndRotation(amidships - rotation * new Vector3(0, 0, Definition.PivotZ), rotation);
        }

        void SettleOnSinking()
        {
            CancelIgnitions();
            ResetSailOrders(SailStep);
            NavalAudio.ShipSunk(this);
            RetireGrapple();
            Speed = driveSpeed = Rudder = requestedHelm = 0f;
            ApplyPose(Time.time);
            Rig.SetWheel(0f);
            if (IsFleetShip)
            {
                FleetRespawnAt = Time.timeAsDouble + 10;
                FleetSunk?.Invoke(this);
                foreach (var mate in Company.Mates) mate.gameObject.SetActive(false);
            }

            // Survivors have left the deck. The wreck is visible, but cannot catch a swimmer or a shot.
            Rig.GetComponentsInChildren(false, sinkingColliders);
            sinkingColliders.RemoveAll(collider => !collider.enabled);
            foreach (var collider in sinkingColliders) collider.enabled = false;
            descent = StartCoroutine(SinkBelowSurface());
        }

        IEnumerator SinkBelowSurface()
        {
            Vector3 start = transform.position;
            float highest = start.y;
            foreach (var part in Rig.GetComponentsInChildren<Renderer>())
                if (part.enabled) highest = Mathf.Max(highest, part.bounds.max.y);
            // End with even the highest flag a metre below mean sea level, beneath the wave troughs.
            float distance = Mathf.Max(0f, highest + 1f);
            var game = GetComponentInParent<NavalGame>();
            float elapsed = 0f;
            while (elapsed < SinkDuration)
            {
                yield return null;
                // The outcome freezes combat. Let the wreck finish moving behind the result panel.
                elapsed += game && game.IsGameOver ? Time.unscaledDeltaTime : Time.deltaTime;
                transform.position = start + Vector3.down * Mathf.SmoothStep(0f, distance, elapsed / SinkDuration);
            }
            Rig.gameObject.SetActive(false);
            descent = null;
        }

        internal void RespawnAtBerth()
        {
            if (descent != null)
            {
                StopCoroutine(descent);
                descent = null;
            }
            Flooding.ResetForLaunch();
            ResetSwivelReload();
            ResetSailOrders(0);
            sailDisplay = 0f;
            System.Array.Clear(loaded, 0, loaded.Length);
            PlaceAtSea(SpawnCentre, spawnHeading);
            Rig.SetSail(0f);
            Rig.SetWheel(0f);
            foreach (var collider in sinkingColliders) collider.enabled = true;
            sinkingColliders.Clear();
            Rig.gameObject.SetActive(true);
            foreach (var mate in Company.Mates) mate.gameObject.SetActive(true);
            Physics.SyncTransforms();
            Company.ResetFleetOrders();
        }

        void OnDestroy()
        {
            if (Flooding) Flooding.Sunk -= SettleOnSinking;
        }
    }

    internal enum CannonShotResult { EnemyShip, FriendlyShip, Miss, EnemyCrew, FriendlyCrew }

    // The gunner holds this shot's result only while reloading at the same post.
    internal sealed class CannonShotFeedback
    {
        internal CannonShotResult? Result;
    }

    public sealed class RoundShot : MonoBehaviour
    {
        internal const float InnerRadius = 1.8f;
        internal const float OuterRadius = 3f;
        // Both playable hulls remain above this depth until the voyage ends.
        const float MaxUnderwaterDepth = 6f;
        const float MaxFlightSeconds = 15f;
        // Allow for floating point error at tangency when comparing world-space metres.
        const float BoundaryTolerance = .00001f;
        NavalShip source;
        CrewDamageTarget gunner;
        SailorScore gunnerScore;
        CannonShotFeedback feedback;
        NavalWorld world;
        Vector3 velocity;
        Vector3 rangeOrigin;
        float age;
        bool firingPirate, splashed, finished;

        internal void Launch(NavalShip ship, Vector3 initialVelocity, CrewDamageTarget gunner = null,
            Vector3? gunPosition = null, CannonShotFeedback feedback = null)
        {
            source = ship;
            this.gunner = gunner;
            this.feedback = feedback;
            gunnerScore = gunner ? gunner.Score : null;
            world = ship.GetComponentInParent<NavalWorld>();
            NavalShip allegiance = gunner ? gunner.AllegianceShip : null;
            firingPirate = allegiance ? allegiance.IsPirate : ship.IsPirate;
            velocity = initialVelocity;
            rangeOrigin = gunPosition ?? transform.position;
            // The visible ball spawns outside the gunport. A nearby bank can intersect that short segment.
            if (world && gunPosition.HasValue)
            {
                Vector3 barrel = transform.position - rangeOrigin;
                var ray = new Ray(rangeOrigin, barrel.normalized);
                foreach (var island in world.Islands)
                    if (island.Surface.Raycast(ray, out var hit, barrel.magnitude))
                    {
                        transform.position = hit.point;
                        FinishMiss();
                        return;
                    }
            }
        }

        void Update()
        {
            if (finished) return;
            // Returning to the fleet retires both the ships and their airborne rounds.
            if (!source || !source.gameObject.activeInHierarchy)
            {
                Destroy(gameObject);
                return;
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 start = transform.position;
            bool endOfRange = NavalShip.TryGetShotRangeTime(rangeOrigin, start, velocity, NavalShip.MaxShotRange,
                dt, out float rangeTime);
            if (endOfRange) dt = rangeTime;
            Vector3 displacement = NavalShip.ShotDisplacement(velocity, dt);
            velocity += Vector3.down * (NavalShip.ShotDrop * dt);
            float distance = displacement.magnitude;
            if (distance > 0f)
            {
                var hits = Physics.RaycastAll(start, displacement / distance, distance, GalleonRig.ProjectileMask, QueryTriggerInteraction.Collide);
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (var hit in hits)
                {
                    // The cast uses float metres. Check the actual contact before applying damage.
                    if (!NavalShip.IsWithinShotRange(rangeOrigin, hit.point)) continue;
                    if (hit.collider.TryGetComponent<NavalIsland>(out _))
                    {
                        PlayWaterEntry(start, hit.point);
                        transform.position = hit.point;
                        FinishMiss();
                        return;
                    }
                    NavalShip struckShip = null;
                    var crew = hit.collider.GetComponentInParent<CrewDamageTarget>();
                    if (crew)
                    {
                        // Only the hitbox follows the visible sailor at a station or on a ladder.
                        if (!hit.collider.isTrigger || crew.Health <= 0) continue;
                    }
                    else
                    {
                        if (hit.collider.isTrigger) continue;
                        struckShip = hit.collider.GetComponentInParent<NavalShip>();
                        if (!struckShip || struckShip == source) continue;
                    }

                    PlayWaterEntry(start, hit.point);
                    // Boarders and swimmers keep their home allegiance. Only the deck actually struck earns a ship hit.
                    NavalShip hitShip = struckShip ? struckShip : crew.GetComponentInParent<NavalShip>();
                    bool boardingHit = ThirdPartyBoardingHit(source, hitShip);
                    if (!boardingHit) ScoreShipContact(hitShip);
                    if (struckShip && !NavalAudio.IsOtherFriendly(source))
                        NavalAudio.Effect(NavalSound.HullHit, hit.point, struckShip);
                    if ((!hitShip || !hitShip.IsBoarding) &&
                        NavalSettings.IsProtected(firingPirate, struckShip ? struckShip : crew.AllegianceShip))
                    {
                        Finish(null, hitShip);
                        return;
                    }
                    SailorLine result = DamageCrewAt(hit.point, gunner, firingPirate, source, boardingHit);
                    if (struckShip)
                    {
                        // A real hull strike can land even with every breach site occupied.
                        if (struckShip.Flooding.Hit(hit.point, hit.normal)) source.RegisterHit();
                        if (result == SailorLine.Miss && struckShip.IsPirate != firingPirate) result = SailorLine.Hit;
                    }
                    Finish(result, hitShip);
                    return;
                }
            }
            transform.position = start + displacement;
            PlayWaterEntry(start, transform.position);
            age += dt;
            if (endOfRange || transform.position.y < -MaxUnderwaterDepth || age >= MaxFlightSeconds)
                FinishMiss();
        }

        void ScoreShipContact(NavalShip target)
        {
            if (gunnerScore == null || !target) return;
            if (target.IsPirate == firingPirate)
            {
                gunnerScore.AddPoints(-100);
                return;
            }
            gunnerScore.AddPoints(100);
            if (source.IsPirate != firingPirate) return;
            foreach (var sailor in source.ScoringCrew)
                if (sailor != gunnerScore)
                    sailor.AddPoints(sailor.Member == source.Company.Captain ? 20 : 10);
        }

        void FinishMiss()
        {
            gunnerScore?.AddPoints(-20);
            Finish(SailorLine.Miss);
        }

        void PlayWaterEntry(Vector3 start, Vector3 end)
        {
            if (splashed) return;
            float aboveStart = start.y - SurfaceHeight(start);
            float aboveEnd = end.y - SurfaceHeight(end);
            if (aboveStart <= 0f || aboveEnd > 0f) return;
            Vector3 entry = Vector3.Lerp(start, end, aboveStart / (aboveStart - aboveEnd));
            entry.y = SurfaceHeight(entry);
            splashed = true;
            NavalAudio.Effect(NavalSound.Splash, entry, source);
        }

        float SurfaceHeight(Vector3 point) => world ? world.SurfaceHeight(point) : 0f;

        void Finish(SailorLine? result, NavalShip hitShip = null)
        {
            finished = true;
            if (feedback != null)
                feedback.Result = !hitShip ? CannonShotResult.Miss
                    : hitShip.IsPirate == firingPirate ? CannonShotResult.FriendlyShip : CannonShotResult.EnemyShip;
            if (result.HasValue && gunner && gunner.isActiveAndEnabled && gunner.Health > 0)
                NavalAudio.Voice(gunner, result.Value);
            Destroy(gameObject);
        }

        internal static void DamageCrewAt(Vector3 impactPoint) => DamageCrewAt(impactPoint, null, null);

        internal static bool ThirdPartyBoardingHit(NavalShip firingShip, NavalShip deck) =>
            deck && deck.IsBoarding && deck != firingShip && deck.BoardingOpponent != firingShip;

        static SailorLine DamageCrewAt(Vector3 impactPoint, CrewDamageTarget gunner, bool? firingPirate,
            NavalShip firingShip = null, bool boardingHit = false)
        {
            using var lease = DictionaryPool<CrewDamageTarget, int>.Get(out var victims);
            var bodies = Physics.OverlapSphere(impactPoint, OuterRadius + BoundaryTolerance,
                Physics.AllLayers, QueryTriggerInteraction.Collide);
            foreach (var body in bodies)
            {
                if (!body.isTrigger) continue;
                var target = body.GetComponentInParent<CrewDamageTarget>();
                if (!target || !target.isActiveAndEnabled || target.Health <= 0) continue;

                float distance = Vector3.Distance(impactPoint, body.ClosestPoint(impactPoint));
                if (distance > OuterRadius + BoundaryTolerance) continue;
                int amount = distance <= InnerRadius + BoundaryTolerance ? 100 : 50;
                if (!victims.TryGetValue(target, out int previous) || amount > previous)
                    victims[target] = amount;
            }
            // Resolve the whole impact before any sailor falls, releases a station or moves a hurtbox.
            SailorLine result = SailorLine.Miss;
            foreach (var victim in victims)
            {
                CrewDamageTarget target = victim.Key;
                int previous = target.Health;
                bool suppressPoints = boardingHit || ThirdPartyBoardingHit(firingShip, target.GetComponentInParent<NavalShip>());
                target.TakeWeaponDamage(victim.Value, gunner, CrewKillWeapon.Cannon, firingPirate, suppressPoints);
                NavalShip allegiance = target.AllegianceShip;
                if (!firingPirate.HasValue || (allegiance && allegiance.IsPirate == firingPirate.Value) ||
                    target.Health >= previous) continue;
                if (target.Health == 0) result = SailorLine.Kill;
                else if (result == SailorLine.Miss) result = SailorLine.Hit;
            }
            return result;
        }
    }
}
