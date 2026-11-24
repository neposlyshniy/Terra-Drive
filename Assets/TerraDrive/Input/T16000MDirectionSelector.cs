using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Hardware;
using ThrustmasterT16000M;
using UnityEngine;
namespace TerraDrive.Input
{
    public sealed class SequentialDirectionGesture
    {
        public bool Armed {get;private set;}
        public void Reset()=>Armed=false;
        public int Sample(float axis,float center,float engage)
        {
            if(!float.IsFinite(axis)){Reset();return 0;}
            if(Mathf.Abs(axis)<=center){Armed=true;return 0;}
            if(!Armed||Mathf.Abs(axis)<engage)return 0;
            Armed=false;return axis>0?1:-1;
        }
        public static DriveDirection Next(DriveDirection current,int sign)=>(DriveDirection)Mathf.Clamp((int)current+sign,-1,1);
    }
    [DisallowMultipleComponent,RequireComponent(typeof(VehicleInput)),DefaultExecutionOrder(-150)]
    public sealed class T16000MDirectionSelector:MonoBehaviour,IVehicleDirectionGuard
    {
        // Old serialized scene data is retained for migration only, never consumed as controls.
        [SerializeField,HideInInspector] int forwardButton,neutralButton,reverseButton;
        VehicleInput input;BasicCarController car;
        readonly SequentialDirectionGesture gesture=new();
        public float RawAxis=>T16000MInput.LongitudinalRaw;
        public float Axis=>RawAxis*(SimulatorControls.Current.invertLongitudinal?-1:1);
        public bool Armed=>gesture.Armed;
        public bool CanShift => car!=null && SimulatorControls.Current.Valid(out _) && Permitted(car.SpeedKph,car.CurrentInput.Throttle,car.CurrentInput.Brake,SimulatorControls.Current);
        public string Status {get;private set;}="Centre required";
        void OnEnable()
        {
            input=GetComponent<VehicleInput>();car=GetComponent<BasicCarController>();gesture.Reset();
            T16000MInput.OnConnected+=Disarm;T16000MInput.OnDisconnected+=Disarm;
        }
        void OnDisable(){T16000MInput.OnConnected-=Disarm;T16000MInput.OnDisconnected-=Disarm;Disarm();}
        void OnApplicationFocus(bool focused){if(!focused)Disarm();}
        void Disarm(){gesture.Reset();Status="Centre required";}
        public static bool Permitted(float speed,float throttle,float brake,SimulatorControls s)=>
            float.IsFinite(speed)&&float.IsFinite(throttle)&&float.IsFinite(brake)&&speed<=s.stoppedKph&&throttle<=s.releasedThrottle&&brake>=s.requiredBrake;
        void Update()
        {
            if(!T16000MInput.IsConnected||!Application.isFocused||car==null||!input.isActiveAndEnabled||!input.AllowsHardwareDriving||input.ControlsLocked||Time.timeScale<=0)
            {Disarm();return;}
            var s=SimulatorControls.Current;
            if(!s.Valid(out var error)){Disarm();Status=error;return;}
            int step=gesture.Sample(Axis,s.axisCenter,s.axisEngage);
            if(step==0)return;
            // Consume before validating, so a rejected attempt can never become a deferred shift.
            if(!Permitted(car.SpeedKph,car.CurrentInput.Throttle,car.CurrentInput.Brake,s))
            {Status="Rejected: stop, release throttle, press service brake; centre to retry";return;}
            Status=input.TrySelectDirection(SequentialDirectionGesture.Next(car.Direction,step))?
                "Selected "+car.Direction+"; centre required":"Transmission rejected; centre required";
        }
    }
}
