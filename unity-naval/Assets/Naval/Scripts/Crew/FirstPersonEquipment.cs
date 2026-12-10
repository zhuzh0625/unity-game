using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Galleon
{
    // Only equipment gets a first-person copy. The world rig owns the pose,
    // hurtbox, weapon sockets and shadows.
    internal sealed class FirstPersonEquipment
    {
        readonly Transform stance, root, sourceMuzzle, viewMuzzle;
        readonly List<(Transform source, Transform copy)> parts = new();
        readonly List<(Renderer source, Renderer copy, string name)> props = new();

        internal bool ShowingPistol { get; private set; }
        internal Vector3 Muzzle => viewMuzzle.position;

        internal FirstPersonEquipment(Transform stance, Renderer[] renderers, Transform muzzle)
        {
            this.stance = stance;
            sourceMuzzle = muzzle;
            root = new GameObject("FirstPersonEquipment").transform;
            root.SetParent(stance, false);
            root.gameObject.layer = stance.gameObject.layer;
            foreach (var source in renderers)
            {
                if (!(source is MeshRenderer)) continue;
                var copy = CopyPart(source.transform);
                copy.gameObject.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
                var renderer = copy.gameObject.AddComponent<MeshRenderer>();
                CopyMaterials(source, renderer);
                props.Add((source, renderer, source.name));
            }
            viewMuzzle = CopyPart(muzzle);
        }

        Transform CopyPart(Transform source)
        {
            var copy = new GameObject("View_" + source.name).transform;
            copy.SetParent(root, false);
            copy.gameObject.layer = root.gameObject.layer;
            // The exported meshes can have different FBX unit scales.
            copy.localScale = source.lossyScale / stance.lossyScale.x;
            parts.Add((source, copy));
            return copy;
        }

        static void CopyMaterials(Renderer source, Renderer copy)
        {
            copy.sharedMaterials = source.sharedMaterials;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            copy.receiveShadows = false;
        }

        internal void Hide()
        {
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
            ShowingPistol = false;
        }

        internal void Draw(Transform eye, float phase)
        {
            Renderer held = null;
            string item = null;
            foreach (var prop in props)
            {
                bool show = prop.source.enabled && prop.source.gameObject.activeInHierarchy;
                if (prop.copy.enabled != show) prop.copy.enabled = show;
                if (show && prop.name != "MedicineBottleCork")
                {
                    held = prop.source;
                    item = prop.name;
                }
            }
            if (!held)
            {
                Hide();
                return;
            }
            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
            ShowingPistol = item == "Pistol";

            Vector3 origin = held.transform.position;
            Quaternion sourceRotation = stance.rotation;
            Vector3 grip;
            Quaternion tilt = Quaternion.identity;
            float scale = .68f;
            switch (item)
            {
                case "Pistol":
                    // Frame 14 of the original 36-frame clip is the raised pose.
                    float aim = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(phase * 36f / 14f));
                    grip = Vector3.Lerp(new Vector3(.17f, -.15f, .30f), new Vector3(.022f, -.060f, .33f), aim);
                    sourceRotation = Quaternion.LookRotation(sourceMuzzle.position - origin, stance.up);
                    tilt = Quaternion.Euler(Mathf.Lerp(9f, -6f, aim), -7f * (1f - aim), 0f);
                    break;
                case "Cutlass":
                    // Keep the left/right sweep from the animated grip and blade.
                    var hand = stance.InverseTransformPoint(origin);
                    grip = new Vector3(.095f + hand.x * .35f, -.17f + (hand.y - .85f) * .09f, .31f);
                    tilt = Quaternion.Euler(-44f, -8f, -8f);
                    break;
                case "MedicineBottle":
                    // The world rig presents the red cross to an observer ahead.
                    grip = new Vector3(.14f, -.13f, .28f);
                    tilt = Quaternion.Euler(0f, 201f, 0f);
                    break;
                case "RepairHammer":
                    // Follow the sampled vertical travel at a shorter distance
                    // from the eye so the hull cannot easily swallow the tool.
                    float strike = Mathf.InverseLerp(1f, .65f, stance.InverseTransformPoint(origin).y);
                    grip = Vector3.Lerp(new Vector3(.088f, -.060f, .17f), new Vector3(.055f, -.083f, .20f), strike);
                    scale = .42f;
                    tilt = Quaternion.Euler(-8f, -36f, -15f);
                    break;
                default:
                    // Cargo mesh origins came from crate coordinates.
                    origin = held.bounds.center;
                    grip = new Vector3(item == "CarryGrapple" ? .18f : .055f, -.165f, .34f);
                    break;
            }

            root.SetPositionAndRotation(eye.TransformPoint(grip), eye.rotation * tilt);
            root.localScale = Vector3.one * scale;
            var inverse = Quaternion.Inverse(sourceRotation);
            foreach (var part in parts)
            {
                part.copy.SetLocalPositionAndRotation(inverse * (part.source.position - origin), inverse * part.source.rotation);
            }
        }
    }
}
