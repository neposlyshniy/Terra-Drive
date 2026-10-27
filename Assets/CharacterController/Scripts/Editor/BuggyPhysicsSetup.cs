using System.Linq;
using MotionCore.Vehicle.Camera;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerraDrive.Editor
{
    /// <summary>Assembles the existing FBX instance. Never modifies either original asset.</summary>
    public static class BuggyPhysicsSetup
    {
        [MenuItem("Tools/Terra Drive/Configure Buggy Physics")]
        public static void Configure()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.path != "Assets/Scenes/SampleScene.unity")
                throw new System.InvalidOperationException("Open SampleScene before configuring the buggy.");
            if (GameObject.Find("Buggy Vehicle") != null)
                throw new System.InvalidOperationException("Buggy Vehicle is already configured; refusing to duplicate it.");
            var model = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Buggy");
            if (model == null) throw new System.InvalidOperationException("Original Buggy instance was not found.");

            Undo.SetCurrentGroupName("Configure Terra Drive buggy");
            var root = new GameObject("Buggy Vehicle");
            Undo.RegisterCreatedObjectUndo(root, "Create vehicle root");
            root.transform.position = model.transform.position + Vector3.up * 0.18f;
            Undo.SetTransformParent(model.transform, root.transform, "Preserve original model under vehicle");
            Undo.RecordObject(model.transform, "Normalize visual model");
            model.transform.localPosition = new Vector3(0f, 0f, -0.13043f);
            model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            model.transform.localScale = Vector3.one * 0.45f;

            var rb = Undo.AddComponent<Rigidbody>(root);
            rb.mass = 720f;
            rb.linearDamping = 0.015f;
            rb.angularDamping = 0.12f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.solverIterations = 12;
            rb.solverVelocityIterations = 4;
            var controller = Undo.AddComponent<BasicCarController>(root);
            Undo.AddComponent<VehicleInput>(root);
            var rig = Undo.AddComponent<BuggyRigVisuals>(root);
            var com = Child(root.transform, "Center Of Mass", new Vector3(0f, 0.65f, -0.08f));
            rb.centerOfMass = com.localPosition;
            AddBox(root, new Vector3(0f, 0.63f, 0f), new Vector3(1.25f, 0.45f, 2.7f));
            AddBox(root, new Vector3(0f, 1.08f, -0.2f), new Vector3(1.15f, 0.7f, 1.55f));

            var transforms = model.GetComponentsInChildren<Transform>(true);
            var bindings = new BuggyRigVisuals.WheelBinding[4];
            var wheels = new WheelCollider[4];
            string[] ids = { "FL", "FR", "RL", "RR" };
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                var tire = transforms.First(t => t.name == "wheel_tire_" + id);
                var visual = transforms.First(t => t.name == "VisWheel_" + id);
                Vector3 restCenter = root.transform.InverseTransformPoint(tire.position);
                const float travel = 0.38f;
                var mount = Child(root.transform, id + " Wheel Collider", restCenter + Vector3.up * travel * 0.5f);
                var wheel = Undo.AddComponent<WheelCollider>(mount.gameObject);
                wheels[i] = wheel;
                // Measured from the baked imported mesh, before applying visual scale.
                wheel.radius = (i < 2 ? 1.010078f : 1.056912f) * 0.45f;
                wheel.mass = 18f;
                wheel.suspensionDistance = travel;
                wheel.suspensionSpring = new JointSpring { spring = 23000f, damper = 2400f, targetPosition = 0.5f };
                wheel.wheelDampingRate = 0.25f;
                wheel.forceAppPointDistance = 0.18f;
                var forward = wheel.forwardFriction;
                forward.extremumSlip = 0.35f; forward.extremumValue = 1f;
                forward.asymptoteSlip = 0.8f; forward.asymptoteValue = 0.65f; forward.stiffness = 1.15f;
                wheel.forwardFriction = forward;
                var sideways = wheel.sidewaysFriction;
                sideways.extremumSlip = 0.22f; sideways.extremumValue = 1f;
                sideways.asymptoteSlip = 0.55f; sideways.asymptoteValue = 0.7f; sideways.stiffness = 1.1f;
                wheel.sidewaysFriction = sideways;
                var hub = transforms.First(t => t.name == "Hub_lower_" + id);
                var spring = transforms.First(t => t.name == "Suspension_root_" + id);
                var springTip = transforms.First(t => t.name == "Suspension_hub_" + id);
                bindings[i] = new BuggyRigVisuals.WheelBinding {
                    wheel = wheel, visual = visual,
                    positionOffset = root.transform.InverseTransformVector(visual.position - tire.position),
                    rotationOffset = Quaternion.Inverse(root.transform.rotation) * visual.rotation,
                    hub = hub, hubRestLocal = hub.localPosition, restWheelLocal = restCenter,
                    spring = spring, springRestScale = spring.localScale,
                    springRestLength = Vector3.Distance(spring.position, springTip.position),
                    lowerArm = BindArm(transforms.First(t => t.name == "ArmLower_root_" + id),
                        transforms.First(t => t.name == "ArmLower_hub_" + id), tire, root.transform),
                    upperArm = BindArm(transforms.First(t => t.name == "ArmUpper_root_" + id),
                        transforms.First(t => t.name == "ArmUpper_hub_" + id), tire, root.transform)
                };
            }
            rig.wheels = bindings;
            rig.steeringWheel = transforms.First(t => t.name == "Bone_steering_wheel");
            rig.steeringRestRotation = rig.steeringWheel.localRotation;
            EditorUtility.SetDirty(rig);

            var so = new SerializedObject(controller);
            so.FindProperty("centerOfMass").objectReferenceValue = com;
            Set(so, "bodyMass", 720f);
            so.FindProperty("drivetrain").enumValueIndex = (int)DrivetrainLayout.RearWheelDrive;
            Set(so, "maxMotorTorque", 1600f); Set(so, "maxBrakeTorque", 1000f);
            Set(so, "handbrakeTorque", 1800f); Set(so, "idleBrakeTorque", 10f);
            Set(so, "maxSpeedKph", 95f); Set(so, "maxReverseSpeedKph", 18f);
            Set(so, "steerAngleAtZeroSpeed", 32f); Set(so, "steerAngleAtTopSpeed", 6f);
            Set(so, "steerInputRateDegPerSec", 65f); Set(so, "steerReturnRateDegPerSec", 100f);
            Set(so, "handbrakeGripFactor", 0.85f); Set(so, "downforce", 0f);
            var axles = so.FindProperty("axles"); axles.arraySize = 2;
            for (int i = 0; i < 2; i++)
            {
                var axle = axles.GetArrayElementAtIndex(i);
                axle.FindPropertyRelative("leftWheel").objectReferenceValue = wheels[i * 2];
                axle.FindPropertyRelative("rightWheel").objectReferenceValue = wheels[i * 2 + 1];
                // The imported rig adapter owns visual poses, avoiding two writers.
                axle.FindPropertyRelative("leftVisual").objectReferenceValue = null;
                axle.FindPropertyRelative("rightVisual").objectReferenceValue = null;
                axle.FindPropertyRelative("steering").boolValue = i == 0;
                axle.FindPropertyRelative("handbrake").boolValue = i == 1;
                axle.FindPropertyRelative("antiRollForce").floatValue = i == 0 ? 1400f : 1000f;
            }
            so.ApplyModifiedProperties();

            foreach (var importedCamera in model.GetComponentsInChildren<UnityEngine.Camera>(true))
            {
                Undo.RecordObject(importedCamera, "Disable imported editor camera");
                importedCamera.enabled = false;
            }
            var camera = UnityEngine.Camera.main;
            var chase = Undo.AddComponent<VehicleChaseCamera>(camera.gameObject);
            var cameraSO = new SerializedObject(chase);
            cameraSO.FindProperty("target").objectReferenceValue = controller;
            Set(cameraSO, "driftLookSide", 0f); Set(cameraSO, "speedFovBoost", 6f);
            var views = cameraSO.FindProperty("views");
            views.GetArrayElementAtIndex(0).FindPropertyRelative("followOffset").vector3Value = new Vector3(0f, 2.7f, -6f);
            views.GetArrayElementAtIndex(0).FindPropertyRelative("lookAhead").floatValue = 3.5f;
            cameraSO.ApplyModifiedProperties();
            Undo.RecordObject(camera.transform, "Position chase camera");
            camera.transform.position = root.transform.TransformPoint(new Vector3(0f, 3f, -7f));
            camera.transform.LookAt(root.transform.position + Vector3.up * 0.8f);
            var ground = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Plane");
            if (ground != null)
            {
                Undo.RecordObject(ground.transform, "Extend driving surface");
                ground.transform.localScale = new Vector3(50f, 1f, 50f);
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }

        public static BuggyRigVisuals.ArmBinding BindArm(Transform pivot, Transform tip, Transform tire, Transform vehicle)
        {
            return new BuggyRigVisuals.ArmBinding {
                pivot = pivot, restRotation = pivot.localRotation,
                restDirection = pivot.parent.InverseTransformDirection(tip.position - pivot.position),
                targetOffset = vehicle.InverseTransformVector(tip.position - tire.position)
            };
        }

        private static Transform Child(Transform parent, string name, Vector3 position)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create vehicle part");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            return go.transform;
        }

        private static void AddBox(GameObject root, Vector3 center, Vector3 size)
        {
            var box = Undo.AddComponent<BoxCollider>(root);
            box.center = center; box.size = size;
        }

        private static void Set(SerializedObject so, string name, float value) => so.FindProperty(name).floatValue = value;
    }
}
