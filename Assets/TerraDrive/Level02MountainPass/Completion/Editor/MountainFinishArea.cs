using System;
using System.Linq;
using TerraDrive.Environment;
using TerraDrive.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    public static class MountainFinishArea
    {
        private const string ScenePath = "Assets/Scenes/Level02_MountainPass.unity";
        private const string ParentName = "FinishArea - line 1200 - runout to 1245";
        private const string RootName = "Mountain finish - rocky clearing";
        private const string Nature = "Assets/Polyeler/EssentialNaturePack/Prefabs/";
        private const string Vegetation = "Assets/TerraDrive/Level02MountainPass/Completion/Vegetation/";

        private readonly struct Rock
        {
            public readonly float side, after, yaw;
            public readonly Vector3 size;
            public readonly char model;

            public Rock(float side, float after, float width, float height, float length, float yaw, char model)
            {
                this.side = side;
                this.after = after;
                this.yaw = yaw;
                this.model = model;
                size = new Vector3(width, height, length);
            }
        }

        // Metres from the existing finish line. The middle of the old runout is
        // reserved for braking, with the rockfall set back at the end of the road.
        private static readonly Rock[] Rockfall =
        {
            new(-6.9f, 6.2f, 3.8f, 1.85f, 8.1f, -13, 'D'),
            new(-7.8f, 13.3f, 5.1f, 2.7f, 8.9f, 12, 'C'),
            new(-7.0f, 20.5f, 3.8f, 1.92f, 8.7f, -11, 'A'),
            new(-8.0f, 27.7f, 5.4f, 2.85f, 9.8f, 20, 'C'),
            new(-7.5f, 35.3f, 4.8f, 2.24f, 9.0f, -9, 'D'),
            new(6.6f, 7.5f, 3.4f, 1.67f, 6.9f, 19, 'C'),
            new(7.15f, 14.3f, 4.4f, 2.42f, 8.8f, -18, 'D'),
            new(7.35f, 22.5f, 4.9f, 1.69f, 9.1f, 9, 'A'),
            new(7.9f, 30.4f, 5.5f, 2.69f, 10.1f, -21, 'C'),
            new(6.95f, 38.2f, 4.6f, 2.94f, 8.6f, 10, 'D'),
            new(-5.25f, 42.9f, 6.3f, 3.31f, 6.6f, 27, 'C'),
            new(-.95f, 44.6f, 6.9f, 3.75f, 6.3f, -27, 'A'),
            new(3.55f, 43.8f, 5.5f, 2.95f, 5.1f, 21, 'D'),
            new(-11.7f, 43.6f, 9.5f, 6.8f, 11.6f, 29, 'C'),
            new(-19.2f, 44.9f, 11.4f, 7.6f, 12.8f, -17, 'D'),
            new(-26.7f, 48.3f, 10.9f, 7.8f, 12.2f, 32, 'C'),
            new(10.7f, 46.5f, 9.4f, 5.85f, 9.6f, -23, 'A'),
            new(17.5f, 42.9f, 9.8f, 6.3f, 10.2f, 27, 'C'),
            new(24.1f, 47.7f, 10.35f, 7.1f, 11.8f, -20, 'D'),
            new(-3.8f, 49.7f, 11.3f, 7.4f, 10.2f, 33, 'C'),
            new(4.5f, 50.8f, 9.9f, 5.8f, 9.9f, -31, 'A'),
            new(-10.1f, 39.65f, 3.9f, 1.17f, 4.9f, -33, 'A'),
            new(9.4f, 37.0f, 3.25f, 1.38f, 3.7f, 31, 'D')
        };

        private static readonly Vector3[] Trees =
        {
            new(-9.6f, .72f, 4.2f), new(-12.2f, .78f, 10.5f), new(-10.1f, .70f, 18.1f),
            new(-12.5f, .86f, 21.8f), new(-11.6f, .67f, 30.9f), new(-14.8f, .78f, 35.9f),
            new(9.85f, .71f, 4.2f), new(11.2f, .65f, 11.6f), new(10.45f, .82f, 23.55f),
            new(10.6f, .70f, 28.9f), new(13.2f, .76f, 39.4f), new(20.5f, .78f, 51.5f),
            new(-19.1f, .72f, 52.1f), new(-14.4f, .92f, 52.8f), new(-9.5f, .80f, 55.1f),
            new(-4.2f, 1.04f, 56.5f), new(.5f, .88f, 56.1f), new(5.3f, .83f, 55.5f),
            new(-6.4f, .48f, 39.65f), new(5.5f, .51f, 39.15f), new(1.28f, .62f, 48.4f)
        };

        [MenuItem("Terra Drive/Level02/Place rocky finish clearing")]
        private static void PlaceFromMenu() => Debug.Log(Place());

        public static string Place()
        {
            var scene = SceneManager.GetActiveScene();
            var finish = Object.FindFirstObjectByType<RouteFinish>();
            var terrain = Terrain.activeTerrain;
            var parent = GameObject.Find(ParentName)?.transform;
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != ScenePath ||
                finish == null || finish.gameObject.scene != scene || terrain == null || parent == null)
                throw new InvalidOperationException("Open Mountain Pass outside Play Mode.");
            if (parent.Find(RootName) != null) return "Rocky finish clearing already placed.";

            var models = "ACD".ToDictionary(id => id, id => LoadPrefab("Rock_" + id).GetComponentInChildren<MeshFilter>());
            var trees = new[] { LoadPrefab("Pine"), LoadPrefab("JapaneseCedar"), LoadPrefab("JapaneseCypress") };
            var existing = Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None);
            var origin = finish.transform.position;
            var direction = Vector3.ProjectOnPlane(finish.transform.forward, Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, direction);
            var rotation = Quaternion.LookRotation(direction);

            var root = CompletionRoads.Group(RootName, parent);
            Undo.RegisterCreatedObjectUndo(root.gameObject, "Place the Mountain Pass finish clearing");
            var stones = CompletionRoads.Group("Rockslide and stony verges", root);
            var forest = CompletionRoads.Group("Conifers at the end of the pass", root);
            foreach (var rock in Rockfall)
            {
                var model = models[rock.model];
                var mesh = model.sharedMesh;
                var rockRotation = rotation * Quaternion.Euler(0, rock.yaw, 0);
                var position = At(rock.side, rock.after);
                float foot = Ground(position);
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * Mathf.PI * .25f;
                    var footEdge = rockRotation * new Vector3(rock.size.x * .33f * Mathf.Cos(angle), 0,
                        rock.size.z * .33f * Mathf.Sin(angle));
                    foot = Mathf.Min(foot, Ground(position + footEdge));
                }
                position.y = foot - .1f;
                var scale = new Vector3(rock.size.x / mesh.bounds.size.x, rock.size.y / mesh.bounds.size.y,
                    rock.size.z / mesh.bounds.size.z);
                var baseCenter = new Vector3(mesh.bounds.center.x, mesh.bounds.min.y, mesh.bounds.center.z);
                var stone = CompletionRoads.Group($"Embedded rock {stones.childCount + 1:00}", stones);
                stone.SetPositionAndRotation(position - rockRotation * Vector3.Scale(baseCenter, scale), rockRotation);
                stone.localScale = scale;
                stone.gameObject.isStatic = true;
                stone.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                stone.gameObject.AddComponent<MeshRenderer>().sharedMaterials = model.GetComponent<MeshRenderer>().sharedMaterials;
                stone.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh;
            }

            Physics.SyncTransforms();
            var rockColliders = stones.GetComponentsInChildren<MeshCollider>();
            for (int i = 0; i < Trees.Length; i++)
            {
                var spec = Trees[i];
                var position = At(spec.x, spec.z);
                position.y = Ground(position) - .06f;
                if (existing.Any(lod => Vector3.ProjectOnPlane(lod.transform.position - position, Vector3.up).sqrMagnitude < 5.3f))
                    continue;
                var ray = new Ray(position + Vector3.up * 10f, Vector3.down);
                if (rockColliders.Any(rock => rock.Raycast(ray, out var hit, 9.7f) && hit.point.y > position.y + .3f))
                    continue;

                var tree = (GameObject)PrefabUtility.InstantiatePrefab(trees[i % trees.Length], scene);
                tree.transform.SetParent(forest, false);
                tree.transform.SetPositionAndRotation(position, rotation * Quaternion.Euler(0, i * 137.51f, 0));
                tree.transform.localScale = spec.y * new Vector3(1, .9f + i % 5 * .057f, 1);
                tree.name = $"{tree.name} - finish {i + 1:00}";
                tree.isStatic = true;
                foreach (var renderer in tree.GetComponentsInChildren<MeshRenderer>(true))
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(material =>
                        AssetDatabase.LoadAssetAtPath<Material>(Vegetation + material.name + " instanced.mat") ?? material).ToArray();
                foreach (var meshCollider in tree.GetComponentsInChildren<MeshCollider>())
                    Object.DestroyImmediate(meshCollider);
                if (tree.GetComponentInChildren<Collider>() == null)
                {
                    var trunk = tree.AddComponent<CapsuleCollider>();
                    trunk.radius = .23f;
                    trunk.height = 5.5f;
                    trunk.center = Vector3.up * (trunk.height * .5f);
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            return $"Placed {stones.childCount} rocks and {forest.childCount} conifers around the original finish runout.";

            Vector3 At(float side, float after) => origin + right * side + direction * after;
            float Ground(Vector3 p)
            {
                float height = terrain.SampleHeight(p) + terrain.transform.position.y;
                foreach (var hit in Physics.RaycastAll(new Vector3(p.x, origin.y + 12f, p.z), Vector3.down,
                             30f, ~0, QueryTriggerInteraction.Ignore))
                    if (hit.collider.TryGetComponent<RoadSurfaceSection>(out _))
                        height = Mathf.Max(height, hit.point.y);
                return height;
            }
        }

        private static GameObject LoadPrefab(string name) =>
            AssetDatabase.LoadAssetAtPath<GameObject>(Nature + name + ".prefab")
            ?? throw new InvalidOperationException($"Missing finish scenery prefab {name}.");
    }
}
