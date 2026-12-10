using System;
using System.Collections.Generic;
using UnityEngine;

namespace Galleon
{
    /// <summary>Ships use metres, starboard +X, up +Y and bow +Z, with Y=0 at the keel reference.</summary>
    public sealed class GalleonRig : MonoBehaviour
    {
        public const int CrewObstacleLayer = 8;
        internal const int ProjectileMask = ~(1 << CrewObstacleLayer);
        public Transform Spawn, Helm;
        public Transform[] GunMuzzles { get; private set; }
        public Transform[] AmmoBoxes { get; private set; }
        public Transform[] AmmoBoxStands { get; private set; }
        internal MeshCollider[] AmmoContents { get; private set; }
        public Transform[] Pumps, Guns, LeakInside, LeakOutside;
        public MeshFilter[] OuterPlanking, InnerPlanking;
        public ShipDefinition Definition { get; private set; }
        public SwivelGun[] SwivelGuns { get; private set; }
        internal Texture2D SectionTexture { get; private set; }
        Transform wheel;
        Transform[] levers;
        readonly List<Transform> canvas = new();
        Vector3 wheelAxis, pumpAxis;

        public static GalleonRig Create(Transform ship, bool pirate, ShipDefinition definition)
        {
            var asset = Resources.Load<GameObject>(definition.ModelPath);
            if (!asset) throw new InvalidOperationException("Missing ship model: " + definition.ModelPath);
            var model = Instantiate(asset, ship, false);
            model.name = definition.DisplayName;
            var rig = model.AddComponent<GalleonRig>();
            rig.Definition = definition;
            rig.SectionTexture = definition.CreateSectionTexture();
            rig.Bind(pirate);
            return rig;
        }

        void Bind(bool pirate)
        {
            var measures = Definition.Data;
            transform.Find("FlagsPirate").gameObject.SetActive(pirate);
            transform.Find("FlagsBritish").gameObject.SetActive(!pirate);
            wheel = transform.Find("Wheel");
            levers = new Transform[measures.pumps.Length];
            for (int i = 0; i < levers.Length; i++) levers[i] = transform.Find("PumpLever" + i);
            wheelAxis = measures.wheelAxis == Vector3.zero ? Vector3.forward : measures.wheelAxis;
            pumpAxis = measures.pumpAxis == Vector3.zero ? Vector3.right : measures.pumpAxis;
            var outer = new List<MeshFilter>();
            var inner = new List<MeshFilter>();
            foreach (Transform part in transform)
            {
                if (part.name.StartsWith("Sail", StringComparison.Ordinal)) canvas.Add(part);
                if (!part.TryGetComponent<MeshFilter>(out var filter)) continue;
                if (part.name.StartsWith("HULL_", StringComparison.Ordinal) || part.name == "TRANSOM_PLANKING") outer.Add(filter);
                if (part.name.StartsWith("INNER_", StringComparison.Ordinal)) inner.Add(filter);
            }
            OuterPlanking = outer.ToArray();
            InnerPlanking = inner.ToArray();
            Spawn = Marker(measures.spawn);
            Helm = Marker(measures.helm);
            Pumps = Markers(measures.pumps, "Pumps");
            Guns = Markers(measures.guns,"Guns");
            GunMuzzles = Markers(measures.gunMuzzles, "GunMuzzles");
            AmmoBoxes = Markers(measures.ammoBoxes, "AmmoBoxes");
            AmmoBoxStands = Markers(measures.ammoBoxStands, "AmmoBoxStands");
            AmmoContents = new MeshCollider[AmmoBoxes.Length];
            for (int i = 0; i < AmmoBoxes.Length; i++)
            {
                string name = AmmoBoxes[i].name.Replace("_Center", "");
                AmmoContents[i] = transform.Find(name).GetComponent<MeshCollider>();
            }
            BindSwivels(measures.swivelGuns);
            LeakInside = Markers(measures.inside,"Inside");
            LeakOutside = Markers(measures.outside,"Outside");
        }

        Transform Marker(ShipMark mark) => Point(mark.name, mark.position, mark.forward);

        Transform Point(string label,Vector3 local,Vector3 forward,Transform parent=null)
        {
            var point = new GameObject(label).transform;
            point.SetParent(parent ? parent : transform,false);
            point.localPosition = local;
            point.localRotation = Quaternion.LookRotation(forward,Vector3.up);
            return point;
        }

        Transform[] Markers(ShipMark[] marks,string group)
        {
            var groupTransform = Point(group, Vector3.zero, Vector3.forward);
            var result = new Transform[marks.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = Point(marks[i].name,marks[i].position,marks[i].forward,groupTransform);
            return result;
        }

        void BindSwivels(SwivelGunMark[] marks)
        {
            SwivelGuns = new SwivelGun[marks?.Length ?? 0];
            for (int i = 0; i < SwivelGuns.Length; i++)
            {
                var mark = marks[i];
                var pivot = transform.Find(mark.name + "_Pivot");
                var barrel = transform.Find(mark.name + "_Barrel");
                if (!pivot || !barrel || !transform.Find(mark.name + "_Base"))
                    throw new InvalidOperationException("Missing swivel gun meshes: " + mark.name);

                // Meshes are baked in the ship frame with separate yaw and elevation origins.
                barrel.localPosition -= pivot.localPosition;
                barrel.SetParent(pivot, false);
                var station = Point(mark.name, mark.position, mark.forward);
                var muzzle = Point(mark.name + "_Muzzle",
                    mark.muzzle - pivot.localPosition - barrel.localPosition, mark.muzzleForward, barrel);
                SwivelGuns[i] = new SwivelGun(station, pivot, barrel, muzzle);
            }
        }

        public sealed class SwivelGun
        {
            public Transform Station { get; }
            public Transform Pivot { get; }
            public Transform Barrel => barrel;
            public Transform Muzzle { get; }
            public Vector3 RestForward => Station.forward;
            public float RestYawDegrees { get; }
            public float RestPitchDegrees { get; }
            public float MinYawDegrees { get; }
            public float MaxYawDegrees { get; }
            public float MinPitchDegrees => -15f;
            public float MaxPitchDegrees => 30f;
            readonly Transform barrel;
            readonly Vector3 restHeading, pitchAxis;

            internal SwivelGun(Transform station, Transform pivot, Transform barrel, Transform muzzle)
            {
                Station = station;
                Pivot = pivot;
                Muzzle = muzzle;
                this.barrel = barrel;
                var muzzleForward = muzzle.localRotation * Vector3.forward;
                restHeading = Vector3.ProjectOnPlane(muzzleForward, Vector3.up).normalized;
                pitchAxis = Vector3.Cross(Vector3.up, restHeading);
                RestYawDegrees = Mathf.Atan2(restHeading.x, restHeading.z) * Mathf.Rad2Deg;
                RestPitchDegrees = Elevation(muzzleForward);
                bool starboard = pivot.localPosition.x > 0f;
                MinYawDegrees = (starboard ? 0f : -180f) - RestYawDegrees;
                MaxYawDegrees = (starboard ? 180f : 0f) - RestYawDegrees;
            }

            /// <summary>Yaw starts at the authored heading. Pitch is the elevation above the ship plane.</summary>
            public void AimLocal(float yawDegrees, float pitchDegrees)
            {
                float yaw = Mathf.Clamp(yawDegrees, MinYawDegrees, MaxYawDegrees);
                float pitch = Mathf.Clamp(pitchDegrees, MinPitchDegrees, MaxPitchDegrees);
                Pivot.localRotation = Quaternion.AngleAxis(yaw, Vector3.up);
                barrel.localRotation = PitchRotation(pitch);
            }

            public void Aim(Vector3 worldDirection)
            {
                if (worldDirection.sqrMagnitude < .000001f) return;
                GetAimRotations(worldDirection, out var yaw, out var pitch);
                Pivot.localRotation = yaw;
                barrel.localRotation = pitch;
            }

            internal Vector3 MuzzleAtAim(Vector3 worldDirection)
            {
                // Both mesh pivots are authored in metres. Preview the muzzle without
                // moving a barrel while the company compares possible targets.
                GetAimRotations(worldDirection, out var yaw, out var pitch);
                Vector3 barrelTip = barrel.localPosition + pitch * Muzzle.localPosition;
                return Pivot.parent.TransformPoint(Pivot.localPosition + yaw * barrelTip);
            }

            void GetAimRotations(Vector3 worldDirection, out Quaternion yaw, out Quaternion pitch)
            {
                Vector3 direction = Pivot.parent.InverseTransformDirection(worldDirection.normalized);
                Vector3 heading = Vector3.ProjectOnPlane(direction, Vector3.up);
                yaw = heading.sqrMagnitude > .000001f
                    ? Quaternion.AngleAxis(Vector3.SignedAngle(restHeading, heading, Vector3.up), Vector3.up)
                    : Pivot.localRotation;
                pitch = PitchRotation(Elevation(direction));
            }

            Quaternion PitchRotation(float elevation) => Quaternion.AngleAxis(RestPitchDegrees - elevation, pitchAxis);

            static float Elevation(Vector3 direction) =>
                Mathf.Atan2(direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg;

            public void ResetAim()
            {
                Pivot.localRotation = Quaternion.identity;
                barrel.localRotation = Quaternion.identity;
            }
        }

        public void SetPumpStroke(int index,float phase01)
        {
            if (index < 0 || index >= levers.Length || !levers[index]) return;
            // Both handles point aft. Their local rotation axes have opposite signs.
            float stroke = .5f - .5f * Mathf.Cos(phase01 * 2f * Mathf.PI);
            float angle = -19f * Mathf.Sign(pumpAxis.x) * stroke;
            levers[index].localRotation = Quaternion.AngleAxis(angle,pumpAxis);
        }

        public void SetWheel(float signed01)
        {
            if (wheel) wheel.localRotation = Quaternion.AngleAxis(-Mathf.Clamp(signed01,-1f,1f)*120f,wheelAxis);
        }

        public void SetSail(float fraction01)
        {
            float drop = Mathf.Lerp(.12f,1f,Mathf.Clamp01(fraction01));
            for (int i = 0; i < canvas.Count; i++)
            {
                if (!canvas[i]) continue;
                // Each cloth group scales perpendicular to its yard.
                canvas[i].localScale = new Vector3(1f,drop,1f);
            }
        }

        void OnDestroy()
        {
            if (SectionTexture) Destroy(SectionTexture);
        }
    }
}
