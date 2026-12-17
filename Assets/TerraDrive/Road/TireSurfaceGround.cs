using System;
using UnityEngine;

namespace TerraDrive.Environment
{
    internal struct TireSurfaceGround
    {
        public float damp, stone, mud, grass;
        public static TireSurfaceGround ForSection(RoadSurfaceSection section, Collider ground)
        {
            if (section == null)
            {
                return new TireSurfaceGround
                {
                    stone = Contains(ground.name, "rock") || Contains(ground.name, "stone") ? 1f : 0f
                };
            }
            return section.surface switch
            {
                GroundSurfaceKind.Gravel or GroundSurfaceKind.Rock => new TireSurfaceGround
                {
                    stone = 1f
                },
                GroundSurfaceKind.WetEarth => new TireSurfaceGround
                {
                    damp = 1f
                },
                GroundSurfaceKind.Mud => new TireSurfaceGround
                {
                    mud = 1f
                },
                _ => default
            };
        }

        private static TireSurfaceGround ForLayer(TerrainLayer layer)
        {
            if (layer == null)
            {
                return default;
            }

            string label = layer.name;
            if (Contains(label, "grass"))
            {
                return new TireSurfaceGround
                {
                    grass = 1f
                };
            }
            if (Contains(label, "mud"))
            {
                return new TireSurfaceGround
                {
                    mud = .78f,
                    damp = .22f
                };
            }
            if (Contains(label, "rock") || Contains(label, "gravel") || Contains(label, "ston"))
            {
                float wet = Contains(label, "wet") ? .28f : 0f;
                return new TireSurfaceGround
                {
                    stone = 1f - wet,
                    damp = wet
                };
            }
            if (Contains(label, "wet") || Contains(label, "damp"))
            {
                return new TireSurfaceGround
                {
                    damp = 1f
                };
            }
            if (Contains(label, "litter"))
            {
                return new TireSurfaceGround
                {
                    grass = .45f
                };
            }
            return default;
        }

        private static bool Contains(string text, string word) => text.IndexOf(word,
            StringComparison.OrdinalIgnoreCase) >= 0;
        internal sealed class TerrainMap
        {
            private readonly TerrainCollider terrain;
            private readonly TerrainData data;
            private readonly TireSurfaceGround[] layers;
            public TerrainMap(TerrainCollider terrain)
            {
                this.terrain = terrain;
                data = terrain.terrainData;
                layers = Array.ConvertAll(data.terrainLayers, ForLayer);
            }

            public TireSurfaceGround At(Vector3 world)
            {
                Vector3 local = terrain.transform.InverseTransformPoint(world);
                int width = data.alphamapWidth, height = data.alphamapHeight;
                if (width < 2 || height < 2 || layers.Length == 0)
                {
                    return default;
                }

                float x = Mathf.Clamp01(local.x / data.size.x) * (width - 1);
                float z = Mathf.Clamp01(local.z / data.size.z) * (height - 1);
                int left = Mathf.Min(Mathf.FloorToInt(x), width - 2);
                int bottom = Mathf.Min(Mathf.FloorToInt(z), height - 2);
                var paint = data.GetAlphamaps(left, bottom, 2, 2);
                var result = new TireSurfaceGround();
                for (int i = 0; i < layers.Length; i++)
                {
                    float a = Mathf.Lerp(paint[0, 0, i], paint[0, 1, i], x - left);
                    float b = Mathf.Lerp(paint[1, 0, i], paint[1, 1, i], x - left);
                    float weight = Mathf.Lerp(a, b, z - bottom);
                    result.damp += layers[i].damp * weight;
                    result.stone += layers[i].stone * weight;
                    result.mud += layers[i].mud * weight;
                    result.grass += layers[i].grass * weight;
                }
                return result;
            }
        }
    }
}
