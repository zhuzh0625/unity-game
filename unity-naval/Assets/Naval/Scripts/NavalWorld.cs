using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System.Collections.Generic;

namespace Galleon
{
    public sealed class NavalWorld : MonoBehaviour
    {
        public static Material ShotMaterial { get; private set; }
        internal static Material HookMaterial { get; private set; }
        internal static Material RopeMaterial { get; private set; }
        public NavalShip Pirate;
        public NavalShip Navy;
        internal IReadOnlyList<NavalShip> Ships { get; set; }
        const int MaxShips = 6;
        readonly Matrix4x4[] shipFrames = new Matrix4x4[MaxShips];
        readonly Vector4[] shipBounds = new Vector4[MaxShips];
        readonly Vector4[] shipState = new Vector4[MaxShips];
        GameObject ocean;
        Transform islands;
        readonly List<NavalIsland> shores = new();
        internal IReadOnlyList<NavalIsland> Islands => shores;
        Camera viewer;
        Material sea, sky, rock;
        Mesh seaMesh, fleetSeaMesh;

        internal void Initialize(Camera camera, Light sun)
        {
            viewer = camera;
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .045f;
            camera.farClipPlane = 2500f;
            camera.fieldOfView = 59f;
            camera.allowHDR = true;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.requiresDepthTexture = true;
            sun.type = LightType.Directional;
            sun.color = new Color(1f, .9f, .73f);
            sun.intensity = 1.6f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .66f;
            sun.transform.rotation = Quaternion.Euler(35, -41, 0);
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.71f, .80f, .85f);
            RenderSettings.ambientEquatorColor = new Color(.53f, .62f, .64f);
            RenderSettings.ambientGroundColor = new Color(.40f, .34f, .31f);
            sky = new Material(Resources.Load<Shader>("Sea/SeaSky"));
            RenderSettings.skybox = sky;
            var volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = Resources.Load<VolumeProfile>("Sea/Daylight");

            sea = new Material(Resources.Load<Shader>("Sea/OpenSea"));
            seaMesh = OceanGrid(2100f);
            ocean = CreateMesh("Open sea", seaMesh, sea);
            ShotMaterial = Lit(new Color(.15f, .14f, .12f));
            HookMaterial = Lit(new Color(.44f, .48f, .48f));
            HookMaterial.SetFloat("_Metallic", .62f);
            RopeMaterial = Lit(new Color(.58f, .39f, .18f));
            rock = Lit(new Color(.29f, .38f, .36f));
            islands = new GameObject("Islands").transform;
            islands.SetParent(transform, false);
            MakeIsland(new Vector3(130, -4, 240), 32, 17, 6);
            MakeIsland(new Vector3(-175, -4, 120), 48, 14, 24);
            MakeIsland(new Vector3(80, -4, -250), 42, 19, 61);
        }

        internal void SetFleetSea(bool fleet)
        {
            if (fleet && !fleetSeaMesh) fleetSeaMesh = OceanGrid(4400f);
            ocean.GetComponent<MeshFilter>().sharedMesh = fleet ? fleetSeaMesh : seaMesh;
            islands.localScale = fleet ? new Vector3(2.6f, 1f, 2.6f) : Vector3.one;
            foreach (var shore in shores) shore.RefreshShoreline();
            Physics.SyncTransforms();
            viewer.farClipPlane = fleet ? 5000f : 2500f;
        }

        void LateUpdate()
        {
            if (Ships == null || Ships.Count == 0)
            {
                ocean.transform.position = Vector3.zero;
                sea.SetInt("_HullCount", 0);
                return;
            }
            Vector3 middle = viewer.transform.position;
            ocean.transform.position = new Vector3(Mathf.Floor(middle.x / 30) * 30, 0, Mathf.Floor(middle.z / 30) * 30);
            int count = 0;
            for (int i = 0; i < Ships.Count; i++)
            {
                var ship = Ships[i];
                if (ship.Flooding.IsSunk) continue;
                bool small = ship.Definition.Type == ShipType.Sloop;
                sea.SetTexture(small ? "_SloopWidths" : "_BrigWidths", ship.Rig.SectionTexture);
                shipFrames[count] = ship.transform.worldToLocalMatrix;
                shipBounds[count] = ship.Definition.SectionBounds;
                shipState[count++] = new Vector4(small ? 0f : 1f, DeckFlood(ship), 0f, 0f);
            }
            sea.SetInt("_HullCount", count);
            sea.SetMatrixArray("_ShipFrames", shipFrames);
            sea.SetVectorArray("_HullBounds", shipBounds);
            sea.SetVectorArray("_HullState", shipState);
        }

        static float DeckFlood(NavalShip ship) => Mathf.InverseLerp(
            ship.Rig.Definition.Data.upperDeck, ship.Rig.Definition.SinkingHeight, ship.Flooding.WaterHeight);

        // The swimmer rides the same two swells and flood shelter as OpenSea.shader.
        internal float SurfaceHeight(Vector3 position)
        {
            float t = Time.time;
            float wave = .12f * Mathf.Sin(position.x * .12f + position.z * .19f - t * .8f)
                       + .048f * Mathf.Sin(-position.x * .34f + position.z * .17f + t * 1.12f);
            float sheltered = 0f;
            if (Ships != null)
                for (int i = 0; i < Ships.Count; i++)
                    if (!Ships[i].Flooding.IsSunk)
                        sheltered = Mathf.Max(sheltered, Shelter(Ships[i], position));
            return wave * (1f - sheltered);
        }

        static float Shelter(NavalShip vessel, Vector3 position)
        {
            if (!vessel) return 0f;
            float flooded = DeckFlood(vessel);
            if (flooded <= 0f) return 0f;
            var local = vessel.transform.InverseTransformPoint(position);
            float halfLength = vessel.Definition.PivotZ;
            float x = Mathf.Max(0f, Mathf.Abs(local.x) - vessel.Definition.SectionBounds.z);
            float z = Mathf.Max(0f, Mathf.Abs(local.z - halfLength) - halfLength);
            float t = Mathf.InverseLerp(6f, 14f, Mathf.Sqrt(x*x + z*z));
            return flooded * (1f - Mathf.SmoothStep(0f, 1f, t));
        }

        public static Material Lit(Color color)
        {
            var mat = new Material(Resources.Load<Material>("Sea/ShipFittings"));
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", .26f);
            return mat;
        }

        GameObject CreateMesh(string label, Mesh mesh, Material material)
        {
            var item = new GameObject(label, typeof(MeshFilter), typeof(MeshRenderer));
            item.transform.SetParent(transform, false);
            item.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = item.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return item;
        }

        static Mesh OceanGrid(float horizon)
        {
            const int count = 97;
            var vertices = new Vector3[count * count];
            var triangles = new int[(count - 1) * (count - 1) * 6];
            int k = 0;
            for (int z = 0; z < count; z++)
            for (int x = 0; x < count; x++)
            {
                int n = z * count + x;
                vertices[n] = new Vector3(Spacing(x), 0, Spacing(z));
                if (x + 1 == count || z + 1 == count) continue;
                triangles[k++] = n; triangles[k++] = n + count; triangles[k++] = n + 1;
                triangles[k++] = n + 1; triangles[k++] = n + count; triangles[k++] = n + count + 1;
            }
            var mesh = new Mesh {name="Sea surface", vertices=vertices, triangles=triangles};
            float span = 2f * (128f + horizon);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(span, 4, span));
            return mesh;

            float Spacing(int i)
            {
                float t = (i - 48) / 48f;
                return t * 128f + t * Mathf.Pow(Mathf.Abs(t), 6) * horizon;
            }
        }

        void MakeIsland(Vector3 position, float radius, float height, int seed)
        {
            const int segments = 19;
            const int rings = 5;
            var random = new System.Random(seed);
            var vertices = new Vector3[segments * rings + 1];
            var triangles = new System.Collections.Generic.List<int>();
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                float r = radius * (.72f + (float)random.NextDouble() * .28f);
                for (int j = 0; j < rings; j++)
                {
                    float t = j / (float)rings;
                    float jitter = (float)random.NextDouble() * .13f;
                    vertices[j * segments + i] = new Vector3(Mathf.Cos(a) * r * (1 - t), height * (t + jitter), Mathf.Sin(a) * r * .58f * (1 - t));
                    int l = j * segments + i, next = j * segments + (i + 1) % segments;
                    if (j + 1 < rings)
                        triangles.AddRange(new[] {l, l + segments, next, next, l + segments, next + segments});
                    else triangles.AddRange(new[] {l, vertices.Length - 1, next});
                }
            }
            vertices[vertices.Length - 1] = Vector3.up * height;
            var mesh = new Mesh {name="Rocky islet", vertices=vertices, triangles=triangles.ToArray()};
            mesh.RecalculateNormals();
            var island = CreateMesh("Islet", mesh, rock).transform;
            island.SetParent(islands, false);
            island.localPosition = position;
            var shore = island.gameObject.AddComponent<NavalIsland>();
            shore.Initialize(mesh);
            shores.Add(shore);
        }

        void OnDestroy()
        {
            if (RenderSettings.skybox == sky) RenderSettings.skybox = null;
            if (sea) Destroy(sea);
            if (sky) Destroy(sky);
            if (rock) Destroy(rock);
            if (ShotMaterial) Destroy(ShotMaterial);
            if (HookMaterial) Destroy(HookMaterial);
            if (RopeMaterial) Destroy(RopeMaterial);
            if (seaMesh) Destroy(seaMesh);
            if (fleetSeaMesh) Destroy(fleetSeaMesh);
        }
    }
}
