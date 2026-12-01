using System;
using TerraDrive.Input.Moza;
using TerraDrive.Hardware;
using TerraDrive.Game;
using UnityEngine;
namespace TerraDrive.VR
{
    [Serializable]
    public sealed class SeatButtonBindings
    {
        public int toggle,forward,backward,left,right,up,down,confirm,reset,cancel;
        public int[] ToArray()=>new[]{toggle,forward,backward,left,right,up,down,confirm,reset,cancel};
    }
    // Reuses the existing SDK snapshot and existing seat API. No second input/device manager.
    [DefaultExecutionOrder(-350)]
    public sealed class MozaSeatButtons:MonoBehaviour
    {
        public MozaDrivingInput source;
        public DriverSeatAdjustment seat;
        [HideInInspector] public SeatButtonBindings bindings=new(); // legacy scene serialization only
        public string Error {get;private set;}
        public bool ConsumedSeatInput {get;private set;}
        MozaButtonFrame previous;
        bool ready,needsRelease=true;
        int revision=-1;
        GameFlow flow;
        readonly float[] heldSeconds=new float[10];
        static readonly SeatAdjustmentAction[] actions={SeatAdjustmentAction.Toggle,SeatAdjustmentAction.Forward,SeatAdjustmentAction.Backward,
            SeatAdjustmentAction.Left,SeatAdjustmentAction.Right,SeatAdjustmentAction.Up,SeatAdjustmentAction.Down,
            SeatAdjustmentAction.Confirm,SeatAdjustmentAction.Reset,SeatAdjustmentAction.Cancel};
        void Start()=>flow=FindFirstObjectByType<GameFlow>();
        public void Revalidate(){needsRelease=true;ready=false;}
        void OnEnable()=>Revalidate();
        void OnApplicationFocus(bool focused){if(!focused)Revalidate();}
        void Update()
        {
            ConsumedSeatInput=seat!=null&&seat.IsAdjusting;
            if(SimulatorControls.Capturing || flow!=null&&flow.menuInput.Capturing){Revalidate();return;}
            var s=SimulatorControls.Current;
            if(s.Revision!=revision){revision=s.Revision;Revalidate();}
            if(!s.Valid(out var error)){Error=error;Revalidate();return;}
            Error=null;
            if(source==null||seat==null||!Application.isFocused||!source.UseHardwareMenu||!source.TryGetButtons(out var frame))
            {Revalidate();previous=default;return;}
            if(needsRelease)
            {
                foreach(int n in s.AllButtons())if(frame.Held(n)){previous=frame;return;}
                needsRelease=false;ready=false;
            }
            if(!ready){previous=frame;ready=true;Array.Clear(heldSeconds,0,10);return;}
            bool Press(int n)=>frame.Held(n)&&!previous.Held(n)||frame.Sequence!=previous.Sequence&&frame.Pressed(n);
            bool driving=flow!=null&&flow.State==GameFlow.FlowState.Driving;
            if(!ConsumedSeatInput&&driving&&source.vehicleInput!=null&&!source.vehicleInput.ControlsLocked)
            {
                if(Press(s.pause)){ConsumedSeatInput=true;flow.Pause("MOZA MENU ("+s.pause+")");previous=frame;return;}
                if(Press(s.ignition))
                {
                    if(!source.AllowsHardwareDriving) UniversityStation.Note("MOZA START rejected: "+source.CommandGate);
                    else UniversityStation.Note(source.vehicleInput.TryToggleIgnition()?"MOZA START sent to vehicle ignition.":"MOZA START rejected by VehicleInput.");
                }
                if(source.AllowsHardwareDriving&&Press(s.recenter))seat.xrMode.RecenterSeatedView();
            }
            else if(!ConsumedSeatInput&&Press(s.ignition)&&flow!=null&&!flow.mainMenu)
                UniversityStation.Note("MOZA START rejected: "+flow.State+", vehicle control lock="+(source.vehicleInput==null||source.vehicleInput.ControlsLocked));
            else if(!ConsumedSeatInput&&Press(s.pause)&&flow!=null&&!flow.mainMenu)
            {ConsumedSeatInput=true;flow.Handle(MenuAction.Back);previous=frame;return;}
            var numbers=new[]{s.seatToggle,s.menu[0],s.menu[1],s.menu[2],s.menu[3],s.seatUp,s.seatDown,s.menu[4],s.seatReset,s.menu[5]};
            for(int i=0;i<numbers.Length;i++)
            {
                bool held=frame.Held(numbers[i]),pressed=Press(numbers[i]);
                if(pressed&&(ConsumedSeatInput||i==0&&driving&&source.AllowsHardwareDriving))
                {seat.Execute(actions[i]);ConsumedSeatInput|=seat.IsAdjusting;}
                if(!held)heldSeconds[i]=0;
                else
                {
                    heldSeconds[i]+=Mathf.Min(Time.unscaledDeltaTime,.05f);
                    if(!pressed&&heldSeconds[i]>.3f&&i>=1&&i<=6&&seat.IsAdjusting)
                    {
                        var d=i==1?Vector3.forward:i==2?Vector3.back:i==3?Vector3.left:i==4?Vector3.right:i==5?Vector3.up:Vector3.down;
                        seat.Move(d*(Mathf.Min(Time.unscaledDeltaTime,.05f)*.08f));
                    }
                }
            }
            previous=frame;
        }
    }
}
