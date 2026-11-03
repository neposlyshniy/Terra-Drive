using System;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    public static class CockpitPresenceSetup
    {
        public static void FixRigAdjustmentParent()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
            var xr = Object.FindFirstObjectByType<VehicleXRMode>();
            var seat = xr.GetComponent<DriverSeatAdjustment>();
            var sceneContainer = seat.adjustmentSpace;
            if (xr.motionCompensationSpace.parent == sceneContainer && sceneContainer.name == "Driver seat adjustment - translation metres") return;
            var prefab = PrefabUtility.LoadPrefabContents(TerraDriveXRSetup.RigPath);
            try
            {
                var mode = prefab.GetComponent<VehicleXRMode>();
                var anchor = mode.seatAnchor.transform;
                var space = anchor.Find("Driver seat adjustment - translation metres");
                if (space == null)
                {
                    space = new GameObject("Driver seat adjustment - translation metres").transform;
                    space.SetParent(anchor, false);
                    mode.motionCompensationSpace.SetParent(space, false);
                }
                PrefabUtility.SaveAsPrefabAsset(prefab, TerraDriveXRSetup.RigPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(prefab); }
            AssetDatabase.ImportAsset(TerraDriveXRSetup.RigPath, ImportAssetOptions.ForceSynchronousImport);
            var actual = xr.seatAnchor.transform.Find("Driver seat adjustment - translation metres");
            if (actual == null || xr.motionCompensationSpace.parent != actual) throw new InvalidOperationException("XR prefab parent update not applied.");
            sceneContainer.name = "Driver cockpit UI and body mount";
            Undo.SetTransformParent(sceneContainer, actual, "Attach cockpit additions to real adjustment node");
            sceneContainer.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            seat.adjustmentSpace = actual;
            Object.FindFirstObjectByType<DriverSteeringGripTargets>().driverSpace = actual;
            EditorUtility.SetDirty(seat); EditorUtility.SetDirty(Object.FindFirstObjectByType<DriverSteeringGripTargets>());
            EditorSceneManager.MarkSceneDirty(xr.gameObject.scene); EditorSceneManager.SaveScene(xr.gameObject.scene);
        }
        public static void Install()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != "Assets/Scenes/Level01_ForestValley.unity")
                throw new InvalidOperationException("Open saved Forest Valley outside Play.");
            if (Object.FindFirstObjectByType<DriverSeatAdjustment>() != null) throw new InvalidOperationException("Seat adjustment already installed.");
            var xr = Object.FindFirstObjectByType<VehicleXRMode>();
            var car = Object.FindFirstObjectByType<BasicCarController>();
            if (xr == null || car == null || xr.motionCompensationSpace.parent.name != "Driver seat adjustment - translation metres") throw new InvalidOperationException("Use the updated seated XR prefab with its identity adjustment node.");
            var component = Undo.AddComponent<DriverSeatAdjustment>(xr.gameObject);
            var space = xr.motionCompensationSpace.parent;
            component.xrMode = xr; component.adjustmentSpace = space; component.vehicle = car;
            component.vehicleInput = car.GetComponent<VehicleInput>(); component.body = car.GetComponent<Rigidbody>();
            var canvasObject = new GameObject("Seat adjustment - world space menu", typeof(RectTransform), typeof(Canvas));
            Undo.RegisterCreatedObjectUndo(canvasObject, "Add seat menu"); canvasObject.transform.SetParent(space, false);
            var rect = canvasObject.GetComponent<RectTransform>(); rect.sizeDelta = new Vector2(800, 330); rect.localScale = Vector3.one * 0.0007f;
            component.menu = canvasObject.GetComponent<Canvas>(); component.menu.renderMode = RenderMode.WorldSpace;
            var back = new GameObject("Background", typeof(RectTransform), typeof(Image)); back.transform.SetParent(rect, false);
            Stretch(back.GetComponent<RectTransform>()); var image = back.GetComponent<Image>(); image.color = new Color(0.025f, 0.04f, 0.045f, 0.96f); image.raycastTarget = false;
            var text = new GameObject("Controls and offset", typeof(RectTransform), typeof(Text)); text.transform.SetParent(rect, false);
            var textRect = text.GetComponent<RectTransform>(); Stretch(textRect); textRect.offsetMin = new Vector2(22, 16); textRect.offsetMax = new Vector2(-22, -16);
            component.menuText = text.GetComponent<Text>(); component.menuText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            component.menuText.fontSize = 28; component.menuText.lineSpacing = 1.05f; component.menuText.color = Color.white;
            component.menuText.alignment = TextAnchor.MiddleLeft; component.menuText.raycastTarget = false;
            component.menuText.horizontalOverflow = HorizontalWrapMode.Wrap; component.menuText.verticalOverflow = VerticalWrapMode.Overflow;
            canvasObject.SetActive(false);
            var buttons = Undo.AddComponent<MozaSeatButtons>(xr.gameObject); buttons.source = Object.FindFirstObjectByType<MozaDrivingInput>(); buttons.seat = component;

            var driver = Child(space, "Driver arms mount - awaiting proper hand model");
            var grip = Undo.AddComponent<DriverSteeringGripTargets>(driver.gameObject);
            var rig = car.GetComponent<BuggyRigVisuals>(); grip.steeringBone = rig.steeringWheel; grip.driverSpace = space;
            // Actual measured rim centre/radius from baked steering skin, not the long column bounds.
            var center = rig.steeringWheel.TransformPoint(new Vector3(-0.024222631f, 0, -0.001706362f));
            var axis = rig.steeringWheel.TransformDirection(Vector3.right).normalized;
            var right = Vector3.ProjectOnPlane(car.transform.right, axis).normalized;
            var up = Vector3.Cross(axis, right).normalized;
            if (Vector3.Dot(up, car.transform.up) < 0) up = -up;
            grip.leftGrip = Child(rig.steeringWheel, "Driver grip LEFT - measured rim");
            grip.rightGrip = Child(rig.steeringWheel, "Driver grip RIGHT - measured rim");
            grip.leftGrip.SetPositionAndRotation(center - right * 0.19f, Quaternion.LookRotation(axis, up));
            grip.rightGrip.SetPositionAndRotation(center + right * 0.19f, Quaternion.LookRotation(axis, up));
            grip.leftElbowHint = Child(driver, "Left elbow hint"); grip.leftElbowHint.localPosition = new Vector3(-0.3f, -0.4f, -0.05f);
            grip.rightElbowHint = Child(driver, "Right elbow hint"); grip.rightElbowHint.localPosition = new Vector3(0.3f, -0.4f, -0.05f);
            foreach (var o in new Object[] { component, buttons, grip }) EditorUtility.SetDirty(o);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); Selection.activeGameObject = xr.gameObject;
        }
        private static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name); Undo.RegisterCreatedObjectUndo(go, "Add cockpit presence object"); go.transform.SetParent(parent, false); return go.transform;
        }
        private static void Stretch(RectTransform rect) { rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero; }
    }
}
