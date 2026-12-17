using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TerraDrive.Game
{
    [Serializable]
    public sealed class GameGraphicsSettings
    {
        public int preset = -1;
        public int shadows = -1;
        public int shadowDistance = -1;
        public int textures = -1;
        public int antialiasing = -1;
        public int objectDistance = -1;
        public int vegetation = -1;
        public int renderScale = -1;
        public int vsync = -1;
        public int fps = -1;
        internal static readonly int[] ShadowResolution =
        {
            512,
            1024,
            2048,
            4096
        };
        internal static readonly float[] ShadowDistance =
        {
            20f,
            35f,
            50f,
            80f
        };
        internal static readonly int[] TextureLimit =
        {
            2,
            1,
            0
        };
        internal static readonly int[] Samples =
        {
            1,
            2,
            4
        };
        internal static readonly float[] ObjectDistance =
        {
            .55f,
            .8f,
            1f,
            1.25f
        };
        internal static readonly float[] Vegetation =
        {
            .4f,
            .7f,
            1f,
            1.2f
        };
        internal static readonly float[] RenderScale =
        {
            .65f,
            .8f,
            1f,
            1.2f
        };
        internal static readonly int[] FrameRate =
        {
            30,
            60,
            90,
            120,
            144,
            -1
        };
        internal static T Value<T>(int index, T[] values, T fallback) => index >= 0 &&
            index < values.Length ? values[index] : fallback;
        internal void SetPreset(int level, bool stereo)
        {
            preset = level;
            shadows = shadowDistance = objectDistance = vegetation = level;
            textures = Mathf.Min(level, 2);
            if (stereo)
            {
                return;
            }
            antialiasing = Mathf.Clamp(level - 1, 0, 2);
            renderScale = level;
        }

        internal void Validate()
        {
            if (preset < -2 || preset > 3)
            {
                preset = -1;
            }
            shadows = Index(shadows, ShadowResolution.Length);
            shadowDistance = Index(shadowDistance, ShadowDistance.Length);
            textures = Index(textures, TextureLimit.Length);
            antialiasing = Index(antialiasing, Samples.Length);
            objectDistance = Index(objectDistance, ObjectDistance.Length);
            vegetation = Index(vegetation, Vegetation.Length);
            renderScale = Index(renderScale, RenderScale.Length);
            vsync = Index(vsync, 2);
            fps = Index(fps, FrameRate.Length);
        }

        private static int Index(int value, int count) => value >= 0 && value < count ? value : -1;
    }

    internal sealed class GameGraphics
    {
        private UniversalRenderPipelineAsset original, instance;
        private RenderPipelineAsset originalOverride;
        private Camera camera;
        private bool stereo, cameraMsaa, pcvrMenu;
        private float farClip, lodBias;
        private int mipLimit, vSync, frameRate;
        private (Terrain terrain, float density, float details, float trees, float billboards)[] terrains;
        public void Begin(Scene scene, Camera activeCamera, bool useStereo, GameGraphicsSettings settings, bool mainMenu)
        {
            Restore();
            stereo = useStereo;
            pcvrMenu = mainMenu && useStereo && Application.platform == RuntimePlatform.WindowsPlayer;
            originalOverride = QualitySettings.renderPipeline;
            original = originalOverride as UniversalRenderPipelineAsset ?? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (original == null)
            {
                return;
            }
            camera = activeCamera;
            if (camera != null)
            {
                farClip = camera.farClipPlane;
                cameraMsaa = camera.allowMSAA;
            }
            lodBias = QualitySettings.lodBias;
            mipLimit = QualitySettings.globalTextureMipmapLimit;
            vSync = QualitySettings.vSyncCount;
            frameRate = Application.targetFrameRate;
            terrains = Terrain.activeTerrains.Where(t => t.gameObject.scene == scene).Select(t => (t, t.detailObjectDensity,
                t.detailObjectDistance, t.treeDistance, t.treeBillboardDistance)).ToArray();
            instance = UnityEngine.Object.Instantiate(original);
            instance.name = original.name + " (Terra Drive runtime)";
            instance.hideFlags = HideFlags.HideAndDontSave;
            Apply(settings);
            QualitySettings.renderPipeline = instance;
        }

        public void Apply(GameGraphicsSettings settings)
        {
            if (instance == null)
            {
                return;
            }

            instance.mainLightShadowmapResolution = GameGraphicsSettings.Value(settings.shadows,
                GameGraphicsSettings.ShadowResolution, original.mainLightShadowmapResolution);
            instance.additionalLightsShadowmapResolution = GameGraphicsSettings.Value(settings.shadows,
                GameGraphicsSettings.ShadowResolution, original.additionalLightsShadowmapResolution);
            instance.shadowDistance = GameGraphicsSettings.Value(settings.shadowDistance,
                GameGraphicsSettings.ShadowDistance, original.shadowDistance);
            int textures = GameGraphicsSettings.Value(settings.textures, GameGraphicsSettings.TextureLimit, mipLimit);
            if (QualitySettings.globalTextureMipmapLimit != textures)
            {
                QualitySettings.globalTextureMipmapLimit = textures;
            }

            float distance = GameGraphicsSettings.Value(settings.objectDistance, GameGraphicsSettings.ObjectDistance, 1f);
            if (pcvrMenu)
            {
                instance.shadowCascadeCount = 1;
                instance.shadowDistance = Mathf.Min(instance.shadowDistance, 20f);
                instance.mainLightShadowmapResolution = Mathf.Min(instance.mainLightShadowmapResolution, 1024);
            }

            float detail = stereo ? 0.65f : 0.78f;
            float bias = pcvrMenu ? Mathf.Min(lodBias, 1f) : lodBias;
            QualitySettings.lodBias = bias * distance * detail;
            if (camera != null)
            {
                camera.farClipPlane = (pcvrMenu ? Mathf.Min(farClip, 150f) : farClip) * distance;
            }
            float vegetation = GameGraphicsSettings.Value(settings.vegetation, GameGraphicsSettings.Vegetation, 1f);
            float grass = stereo ? 0.69f : 1f;
            SetVegetation(vegetation, grass);
            if (stereo)
            {
                return;
            }

            instance.renderScale = GameGraphicsSettings.Value(settings.renderScale, GameGraphicsSettings.RenderScale,
                original.renderScale);
            instance.msaaSampleCount = GameGraphicsSettings.Value(settings.antialiasing, GameGraphicsSettings.Samples,
                original.msaaSampleCount);
            if (camera != null)
            {
                camera.allowMSAA = settings.antialiasing < 0 ? cameraMsaa : instance.msaaSampleCount > 1;
            }

            QualitySettings.vSyncCount = settings.vsync < 0 ? vSync : settings.vsync;
            Application.targetFrameRate = GameGraphicsSettings.Value(settings.fps, GameGraphicsSettings.FrameRate,
                frameRate);
        }

        private void SetVegetation(float scale, float grass = 1f)
        {
            foreach (var item in terrains)
            {
                if (item.terrain == null)
                {
                    continue;
                }

                item.terrain.detailObjectDensity = Mathf.Min(1f, item.density * scale * grass);
                item.terrain.detailObjectDistance = item.details * scale * grass;
                item.terrain.treeDistance = item.trees * scale;
                item.terrain.treeBillboardDistance = item.billboards * scale;
            }
        }

        public void Restore()
        {
            if (instance == null)
            {
                return;
            }
            if (QualitySettings.renderPipeline == instance)
            {
                QualitySettings.renderPipeline = originalOverride;
            }
            if (camera != null)
            {
                camera.farClipPlane = farClip;
                if (!stereo)
                {
                    camera.allowMSAA = cameraMsaa;
                }
            }

            QualitySettings.lodBias = lodBias;
            if (QualitySettings.globalTextureMipmapLimit != mipLimit)
            {
                QualitySettings.globalTextureMipmapLimit = mipLimit;
            }
            if (!stereo)
            {
                QualitySettings.vSyncCount = vSync;
                Application.targetFrameRate = frameRate;
            }
            SetVegetation(1f);
            UnityEngine.Object.Destroy(instance);
            instance = null;
        }
    }
}
