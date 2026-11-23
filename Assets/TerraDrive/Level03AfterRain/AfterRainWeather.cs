using TerraDrive.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerraDrive.Level03
{
    [DisallowMultipleComponent, DefaultExecutionOrder(350)]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class AfterRainWeather : MonoBehaviour
    {
        [SerializeField] private VehicleXRMode view;
        [SerializeField] private Transform vehicle;
        [SerializeField] private Renderer puddles;
        [SerializeField, Range(0f, 1f)] private float intensity = .66f;
        [SerializeField] private Vector3 shelterCenter = new(0f, .6f, .05f);
        [SerializeField] private Vector3 shelterHalfSize = new(1.05f, 1.05f, 1.55f);

        private static readonly int EyeCenter = Shader.PropertyToID("_RainCenter");
        private static readonly int WorldToBuggy = Shader.PropertyToID("_WorldToBuggy");
        private static readonly int ShelterCenter = Shader.PropertyToID("_RainShelterCenter");
        private static readonly int ShelterSize = Shader.PropertyToID("_RainShelterSize");
        private static readonly int RainStrength = Shader.PropertyToID("_RainStrength");
        private static readonly int ImpactStrength = Shader.PropertyToID("_RainImpactStrength");
        private MaterialPropertyBlock properties;
        private MeshRenderer rain;
        private Mesh streaks;

        private void Awake()
        {
            properties = new MaterialPropertyBlock();
            rain = GetComponent<MeshRenderer>();
            streaks = BuildStreaks();
            GetComponent<MeshFilter>().sharedMesh = streaks;
            rain.shadowCastingMode = ShadowCastingMode.Off;
            rain.receiveShadows = false;
        }

        private void OnEnable() => SetPuddleRain(intensity);
        private void OnDisable() => SetPuddleRain(0f);
        private void OnDestroy()
        {
            if (streaks != null) Destroy(streaks);
        }

        private void LateUpdate()
        {
            if (view == null || vehicle == null) return;
            var camera = view.ActiveMode == VehicleXRMode.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;
            if (camera == null) return;
            transform.position = camera.transform.position;
            properties.Clear();
            properties.SetVector(EyeCenter, transform.position);
            properties.SetMatrix(WorldToBuggy, vehicle.worldToLocalMatrix);
            properties.SetVector(ShelterCenter, shelterCenter);
            properties.SetVector(ShelterSize, shelterHalfSize);
            properties.SetFloat(RainStrength, intensity);
            rain.SetPropertyBlock(properties);
        }

        private void SetPuddleRain(float amount)
        {
            if (properties == null || puddles == null || puddles.sharedMaterial == null ||
                !puddles.sharedMaterial.HasProperty(ImpactStrength)) return;
            puddles.GetPropertyBlock(properties);
            properties.SetFloat(ImpactStrength, amount);
            puddles.SetPropertyBlock(properties);
        }

        private static Mesh BuildStreaks()
        {
            // Three independently timed drops per world cell, in one stereo-friendly draw.
            const int radius = 8, side = radius * 2 + 1, layers = 3;
            int count = side * side * layers;
            var cells = new Vector3[count * 4];
            var uv = new Vector2[cells.Length];
            var triangles = new int[count * 6];
            for (int z = -radius, drop = 0; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            for (int layer = 0; layer < layers; layer++, drop++)
            {
                int i = drop * 4;
                cells[i] = cells[i + 1] = cells[i + 2] = cells[i + 3] = new Vector3(x, layer, z);
                uv[i] = Vector2.zero;
                uv[i + 1] = Vector2.right;
                uv[i + 2] = Vector2.up;
                uv[i + 3] = Vector2.one;
                int j = drop * 6;
                triangles[j] = i;
                triangles[j + 1] = i + 2;
                triangles[j + 2] = i + 1;
                triangles[j + 3] = i + 1;
                triangles[j + 4] = i + 2;
                triangles[j + 5] = i + 3;
            }
            var mesh = new Mesh { name = "After Rain · pooled streaks" };
            mesh.vertices = cells;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(42, 24, 42));
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
