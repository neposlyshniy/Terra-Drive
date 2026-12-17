using UnityEngine;
using MotionCore.Vehicle.Core;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;

#endif
namespace MotionCore.Vehicle.Camera
{
    public sealed class ChaseView : MonoBehaviour
    {
        [System.Serializable]
        public struct CameraView
        {
            public string name;
            public Vector3 followOffset;
            public float lookAhead;
            public float fieldOfView;
        }

        [SerializeField] private VehicleBase target;
        [SerializeField] private CameraView[] views = new CameraView[]
        {
            new CameraView
            {
                name = "Chase",
                followOffset = new Vector3(0f, 4.5f, -8.5f),
                lookAhead = 7f,
                fieldOfView = 62f
            },
            new CameraView
            {
                name = "Far",
                followOffset = new Vector3(0f, 6f, -12f),
                lookAhead = 9f,
                fieldOfView = 66f
            },
            new CameraView
            {
                name = "Hood",
                followOffset = new Vector3(0f, 1.7f, 0.6f),
                lookAhead = 14f,
                fieldOfView = 72f
            },
        };
        [SerializeField] private float positionSharpness = 9f;
        [SerializeField] private float rotationSharpness = 8f;
        [SerializeField] private float driftLookSide = 2.2f;
        [SerializeField] private float speedFovBoost = 14f;
        [SerializeField] private UnityEngine.Camera targetCamera;
        private int viewIndex;
        private void Awake()
        {
            if (targetCamera == null)
            {
                targetCamera = GetComponent<UnityEngine.Camera>();
            }
        }

        private void Update()
        {
            if (views != null && views.Length > 1 && WasViewSwitchPressed())
            {
                viewIndex = (viewIndex + 1) % views.Length;
            }
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                return;
            }

            CameraView view = CurrentView();
            Transform targetTransform = target.transform;
            Vector3 desiredPosition = targetTransform.TransformPoint(view.followOffset);
            float positionBlend = 1f - Mathf.Exp(-positionSharpness * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, desiredPosition, positionBlend);
            Vector3 driftOffset = target.IsDrifting ? targetTransform.right * (Mathf.Sign(target.ForwardSpeed) * driftLookSide) : Vector3.zero;
            Vector3 lookTarget = targetTransform.position + targetTransform.forward * view.lookAhead + driftOffset;
            Vector3 lookDirection = lookTarget - transform.position;
            if (lookDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion desiredRotation = Quaternion.LookRotation(lookDirection, Vector3.up);
                float rotationBlend = 1f - Mathf.Exp(-rotationSharpness * Time.deltaTime);
                transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, rotationBlend);
            }
            if (targetCamera == null)
            {
                return;
            }

            float desiredFieldOfView = view.fieldOfView + speedFovBoost * target.NormalizedSpeed;
            targetCamera.fieldOfView = Mathf.Lerp(targetCamera.fieldOfView, desiredFieldOfView, positionBlend);
        }

        private CameraView CurrentView()
        {
            if (views == null || views.Length == 0)
            {
                return new CameraView
                {
                    name = "Default",
                    followOffset = new Vector3(0f, 4.5f, -8.5f),
                    lookAhead = 7f,
                    fieldOfView = 62f
                };
            }
            return views[Mathf.Clamp(viewIndex, 0, views.Length - 1)];
        }

        private static bool WasViewSwitchPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame)
            {
                return true;
            }

#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (UnityEngine.Input.GetKeyDown(KeyCode.C))
            {
                return true;
            }
#endif
            return false;
        }
    }
}
