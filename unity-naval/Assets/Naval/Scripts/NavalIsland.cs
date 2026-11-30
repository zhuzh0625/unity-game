using System.Collections.Generic;
using UnityEngine;

namespace Galleon
{
    // The island generator builds one mountain from concentric, rising rings about its origin.
    // Its horizontal cross-section is star-shaped, including the coves between adjacent ridges.
    internal sealed class NavalIsland : MonoBehaviour
    {
        internal MeshCollider Surface { get; private set; }
        internal IReadOnlyList<Vector2> Shoreline => shore;
        readonly List<Vector2> shore = new();
        Vector2 middle, min, max;

        internal void Initialize(Mesh mesh)
        {
            Surface = gameObject.AddComponent<MeshCollider>();
            Surface.sharedMesh = mesh;
            RefreshShoreline();
        }

        internal void RefreshShoreline()
        {
            shore.Clear();
            Vector3[] vertices = Surface.sharedMesh.vertices;
            int[] indices = Surface.sharedMesh.triangles;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = transform.TransformPoint(vertices[i]);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Cut(vertices[indices[i]], vertices[indices[i + 1]]);
                Cut(vertices[indices[i + 1]], vertices[indices[i + 2]]);
                Cut(vertices[indices[i + 2]], vertices[indices[i]]);
            }
            middle = new Vector2(transform.position.x, transform.position.z);
            shore.Sort((a, b) => Mathf.Atan2(a.y - middle.y, a.x - middle.x)
                .CompareTo(Mathf.Atan2(b.y - middle.y, b.x - middle.x)));
            min = max = middle;
            foreach (var point in shore)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
        }

        void Cut(Vector3 a, Vector3 b)
        {
            if ((a.y > 0f) == (b.y > 0f)) return;
            Vector3 point = Vector3.LerpUnclamped(a, b, -a.y / (b.y - a.y));
            Vector2 xz = new(point.x, point.z);
            foreach (var existing in shore)
                if ((xz - existing).sqrMagnitude < .000001f) return;
            shore.Add(xz);
        }

        internal bool Near(Vector2 point, float reach) => isActiveAndEnabled &&
            point.x + reach >= min.x && point.x - reach <= max.x &&
            point.y + reach >= min.y && point.y - reach <= max.y;

        internal bool BlocksCourse(Vector2 origin, Vector2 ahead, float length, float clearance)
        {
            if (!Near(origin + ahead * (.5f * length), .5f * length + clearance)) return false;
            Vector2 end = origin + ahead * length;
            float radius2 = clearance * clearance;
            for (int i = 0; i < shore.Count; i++)
            {
                Vector2 a = shore[i], b = shore[(i + 1) % shore.Count];
                Vector2 offset = origin - Nearest(a, b, origin);
                // A captain already inside the clearance margin can sail away from the bank.
                if (offset.sqrMagnitude <= radius2 && Vector2.Dot(offset, ahead) >= 0f) continue;
                Vector2 edge = b - a;
                float cross = ahead.x * edge.y - ahead.y * edge.x;
                if (Mathf.Abs(cross) > .00001f)
                {
                    Vector2 fromStart = a - origin;
                    float travel = (fromStart.x * edge.y - fromStart.y * edge.x) / cross;
                    float alongEdge = (fromStart.x * ahead.y - fromStart.y * ahead.x) / cross;
                    if (travel >= 0f && travel <= length && alongEdge >= 0f && alongEdge <= 1f) return true;
                }
                if (offset.sqrMagnitude < radius2 || (end - Nearest(a, b, end)).sqrMagnitude < radius2 ||
                    (a - Nearest(origin, end, a)).sqrMagnitude < radius2 ||
                    (b - Nearest(origin, end, b)).sqrMagnitude < radius2) return true;
            }
            return false;
        }

        static Vector2 Nearest(Vector2 a, Vector2 b, Vector2 point)
        {
            Vector2 edge = b - a;
            float length2 = edge.sqrMagnitude;
            return length2 > .000001f ? a + edge * Mathf.Clamp01(Vector2.Dot(point - a, edge) / length2) : a;
        }

        // Test the convex hull against the union of shoreline triangles, not against a convex
        // island outline. The ship's narrow-phase vertices and the rendered cuts share world X/Z.
        internal bool Separate(ShoreHull hull, ref Vector2 centre)
        {
            if (!Near(centre, hull.Radius)) return false;
            bool changed = false;
            for (int i = 0; i < shore.Count; i++)
            {
                var a = shore[i];
                var b = shore[(i + 1) % shore.Count];
                float r = hull.Radius;
                if (centre.x + r < Mathf.Min(middle.x, Mathf.Min(a.x, b.x)) ||
                    centre.x - r > Mathf.Max(middle.x, Mathf.Max(a.x, b.x)) ||
                    centre.y + r < Mathf.Min(middle.y, Mathf.Min(a.y, b.y)) ||
                    centre.y - r > Mathf.Max(middle.y, Mathf.Max(a.y, b.y))) continue;
                if (!hull.SeparateTriangle(middle - centre, a - centre, b - centre, out var shift)) continue;
                centre += shift;
                changed = true;
            }
            return changed;
        }
    }

    // Support intervals of the ship's existing outer-planking polygon at the current course.
    // Cached arrays keep near-shore substeps allocation-free.
    internal sealed class ShoreHull
    {
        readonly Vector2[] vertices, normals, localNormals;
        readonly float[] minimum, maximum;
        public float Radius { get; }
        readonly HullFootprint footprint;
        float heading = float.NaN;

        internal ShoreHull(HullFootprint shape)
        {
            footprint = shape;
            Radius = shape.Radius;
            int count = shape.Corners.Count;
            vertices = new Vector2[count];
            normals = new Vector2[count];
            localNormals = new Vector2[count];
            minimum = new float[count];
            maximum = new float[count];
            for (int i = 0; i < count; i++) vertices[i] = footprint.Corners[i];
            for (int i = 0; i < count; i++)
            {
                var edge = vertices[(i + 1) % count] - vertices[i];
                localNormals[i] = new Vector2(-edge.y, edge.x).normalized;
                ProjectHull(localNormals[i], out minimum[i], out maximum[i]);
            }
        }

        internal void SetHeading(float course)
        {
            if (course == heading) return;
            heading = course;
            float c = Mathf.Cos(course * Mathf.Deg2Rad), s = Mathf.Sin(course * Mathf.Deg2Rad);
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector2 v = footprint.Corners[i];
                vertices[i] = new Vector2(v.x * c + v.y * s, -v.x * s + v.y * c);
                var n = localNormals[i];
                normals[i] = new Vector2(n.x * c + n.y * s, -n.x * s + n.y * c);
            }
        }

        void ProjectHull(Vector2 axis, out float lo, out float hi)
        {
            lo = hi = Vector2.Dot(vertices[0], axis);
            for (int i = 1; i < vertices.Length; i++)
            {
                float value = Vector2.Dot(vertices[i], axis);
                lo = Mathf.Min(lo, value);
                hi = Mathf.Max(hi, value);
            }
        }

        internal bool SeparateTriangle(Vector2 a, Vector2 b, Vector2 c, out Vector2 shift)
        {
            shift = Vector2.zero;
            float depth = float.PositiveInfinity;
            // b-c is a true coastal edge. Prefer its axis in ties over internal edges.
            if (!Edge(b, c, a, ref depth, ref shift) || !Edge(c, a, b, ref depth, ref shift) ||
                !Edge(a, b, c, ref depth, ref shift)) return false;
            for (int i = 0; i < normals.Length; i++)
            {
                Vector2 axis = normals[i];
                if (axis == Vector2.zero) continue;
                float x = Vector2.Dot(a, axis), y = Vector2.Dot(b, axis), z = Vector2.Dot(c, axis);
                if (!Axis(axis, minimum[i], maximum[i], Mathf.Min(x, Mathf.Min(y, z)),
                    Mathf.Max(x, Mathf.Max(y, z)), ref depth, ref shift)) return false;
            }
            return true;
        }

        bool Edge(Vector2 a, Vector2 b, Vector2 c, ref float depth, ref Vector2 shift)
        {
            Vector2 edge = b - a;
            Vector2 axis = new Vector2(-edge.y, edge.x).normalized;
            if (axis == Vector2.zero) return true;
            ProjectHull(axis, out float lo, out float hi);
            float x = Vector2.Dot(a, axis), z = Vector2.Dot(c, axis);
            return Axis(axis, lo, hi, Mathf.Min(x, z), Mathf.Max(x, z), ref depth, ref shift);
        }

        static bool Axis(Vector2 axis, float hullMin, float hullMax, float landMin, float landMax,
            ref float depth, ref Vector2 shift)
        {
            float positive = landMax - hullMin, negative = hullMax - landMin;
            if (positive <= 0f || negative <= 0f) return false;
            float signed = positive < negative ? positive : -negative;
            if (Mathf.Abs(signed) < depth)
            {
                depth = Mathf.Abs(signed);
                shift = axis * (signed + Mathf.Sign(signed) * .0005f);
            }
            return true;
        }
    }
}
