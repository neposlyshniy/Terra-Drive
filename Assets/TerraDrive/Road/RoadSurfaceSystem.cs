using MotionCore.Vehicle.Core;
using UnityEngine;

namespace TerraDrive.Environment
{
    public sealed class RoadSurfaceSystem : MonoBehaviour
    {
        private RoadSurfacePatch[] patches;
        private RoadPuddle[] puddles;
        public bool hydrodynamicWater;
        public RoadMudField mudField;
        public Collider mudFieldGround;
        public SurfaceType mudFieldResponse;
        public struct Sample
        {
            public float loose, wet, mud, water;
            public float customWeight, customForward, customSideways, customRolling;
            public float mudDragAtTen;
            public bool hydrodynamicWater;
            public bool customWheelSpray;
            public RoadCover Dominant => water > .15f ? RoadCover.ShallowWater : mud > .33f ? RoadCover.Mud : wet > .30f ? RoadCover.WetDirt : loose > .45f ? RoadCover.LooseDirt : RoadCover.DryDirt;

            public SurfaceProperties Grip
            {
                get
                {
                    float forward = Mathf.Lerp(Mathf.Lerp(1f, .88f, wet), .71f, mud);
                    float sideways = Mathf.Lerp(Mathf.Lerp(1f, .91f, wet), .79f, mud);
                    forward = Mathf.Lerp(forward, customForward, customWeight);
                    sideways = Mathf.Lerp(sideways, customSideways, customWeight);
                    return new SurfaceProperties
                    {
                        forwardGripMultiplier = Mathf.Min(forward, Mathf.Lerp(1f, .82f, water)),
                        sidewaysGripMultiplier = Mathf.Min(sideways, Mathf.Lerp(1f, .86f, water)),
                        rollingResistance = Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(0f, .006f, wet), .045f, mud), customRolling,
                            customWeight) + (hydrodynamicWater ? 0 : .019f * water)
                    };
                }
            }
        }

        private void OnEnable() => CollectPatches();
        public void CollectPatches()
        {
            patches = GetComponentsInChildren<RoadSurfacePatch>(true);
            puddles = GetComponentsInChildren<RoadPuddle>(true);
        }

        public Sample At(Vector3 position, bool includeWater = true, Collider ground = null)
        {
            Sample sample = default;
            sample.hydrodynamicWater = hydrodynamicWater;
            if (mudField != null && mudFieldResponse != null && ground != null && ground == mudFieldGround)
            {
                float weight = mudField.Weight(position);
                sample.mud = sample.customWeight = weight;
                sample.customForward = mudFieldResponse.forwardGrip;
                sample.customSideways = mudFieldResponse.sidewaysGrip;
                sample.customRolling = mudFieldResponse.rollingResistance;
                sample.mudDragAtTen = weight * mudFieldResponse.mudDragAtTen;
            }

            foreach (RoadSurfacePatch patch in patches)
            {
                if (patch == null || !patch.isActiveAndEnabled)
                {
                    continue;
                }
                if (patch.roadRoot != null && (ground == null || !ground.transform.IsChildOf(patch.roadRoot)))
                {
                    continue;
                }

                float weight = patch.Weight(position);
                if (patch.cover == RoadCover.Mud && patch.response != null)
                {
                    sample.mudDragAtTen = Mathf.Max(sample.mudDragAtTen, weight * patch.response.mudDragAtTen);
                }
                if (patch.response != null && weight > sample.customWeight)
                {
                    sample.customWeight = weight;
                    sample.customForward = patch.response.forwardGrip;
                    sample.customSideways = patch.response.sidewaysGrip;
                    sample.customRolling = patch.response.rollingResistance;
                }

                switch (patch.cover)
                {
                    case RoadCover.LooseDirt:
                        sample.loose = Mathf.Max(sample.loose, weight);
                        break;
                    case RoadCover.WetDirt:
                        sample.wet = Mathf.Max(sample.wet, weight);
                        break;
                    case RoadCover.Mud:
                        sample.mud = Mathf.Max(sample.mud, weight);
                        break;
                }
            }
            if (includeWater)
            {
                float depth = SampleWaterDepth(position, out sample.customWheelSpray);
                sample.water = Mathf.SmoothStep(0f, 1f, depth / .014f);
            }
            return sample;
        }

        public float WaterDepthAt(Vector3 position) => SampleWaterDepth(position, out _);
        private float SampleWaterDepth(Vector3 position, out bool customSpray)
        {
            customSpray = false;
            float maximum = 0f;
            foreach (RoadPuddle puddle in puddles)
            {
                if (puddle == null || !puddle.isActiveAndEnabled)
                {
                    continue;
                }

                float depth = puddle.DepthAt(position);
                maximum = Mathf.Max(maximum, depth);
                if (depth > .006f && puddle.customWheelSpray)
                {
                    customSpray = true;
                }
            }
            return maximum;
        }
    }
}
