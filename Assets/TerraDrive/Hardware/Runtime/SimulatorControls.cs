using System;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using UnityEngine;

namespace TerraDrive.Hardware
{
    [CreateAssetMenu(menuName="Terra Drive/Shared simulator controls")]
    public sealed class SimulatorControls : ScriptableObject
    {
        // Imported MOZA API names; physical ES labels still need a real rim check.
        public int[] menu={(int)MOZA.MozaButton.DpadUp,(int)MOZA.MozaButton.DpadDown,(int)MOZA.MozaButton.DpadLeft,(int)MOZA.MozaButton.DpadRight,(int)MOZA.MozaButton.A,(int)MOZA.MozaButton.B};
        [Range(0,127)] public int ignition=(int)MOZA.MozaButton.Start,pause=(int)MOZA.MozaButton.Menu;
        [Tooltip("Zero until identified on the real wheel. No invented spare button.")]
        [Range(0,127)] public int seatToggle,seatUp,seatDown,seatReset,recenter;
        public bool physicalLabelsConfirmed;
        [Tooltip("Shared across scenes; SoftwareSimulator never initializes the native SDK.")]
        public MozaBackend backend=MozaBackend.WindowsSdk;
        public MozaCalibration calibration=new();
        [Range(.05f,.45f)] public float axisCenter=.15f;
        [Range(.46f,.95f)] public float axisEngage=.65f;
        public bool invertLongitudinal;
        [Tooltip("Numerical rest tolerance (km/h), not a moving shift allowance.")]
        [Range(.01f,.1f)] public float stoppedKph=.08f;
        [Range(.001f,.02f)] public float releasedThrottle=.02f;
        [Range(.1f,1)] public float requiredBrake=.2f;
        public int Revision {get;private set;}
        public static bool Capturing {get;set;}
        static SimulatorControls current;
        static string profile;
        static string Key=>"TerraDrive.SimulatorControls.v1."+GameSave.ActiveProfile;
        public static SimulatorControls Current
        {
            get
            {
                if(current!=null&&profile==GameSave.ActiveProfile)return current;
                var template=Resources.Load<SimulatorControls>("Simulator Controls");
                current=template!=null?Instantiate(template):CreateInstance<SimulatorControls>();
                current.name="Shared controls — "+GameSave.ActiveProfile;profile=GameSave.ActiveProfile;
                try {var json=PlayerPrefs.GetString(Key,"");if(!string.IsNullOrEmpty(json))JsonUtility.FromJsonOverwrite(json,current);}
                catch(ArgumentException) { }
                if(!current.Valid(out _))
                {
                    if(template!=null&&template.Valid(out _))JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(template),current);
                    else { Destroy(current); current=CreateInstance<SimulatorControls>(); }
                }
                UniversityStation.ApplyCalibration(current);
                return current;
            }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSession(){current=null;profile=null;Capturing=false;}
        public int[] AllButtons()=>new[]{menu[0],menu[1],menu[2],menu[3],menu[4],menu[5],ignition,pause,seatToggle,seatUp,seatDown,seatReset,recenter};
        public bool Valid(out string error)
        {
            error="Invalid shared controls: distinct SDK actions, finite calibration and centre < engage required.";
            if(backend<MozaBackend.WindowsSdk||backend>MozaBackend.SoftwareSimulator||menu==null||menu.Length!=6||calibration==null||!calibration.Validate(out _))return false;
            var used=new System.Collections.Generic.HashSet<int>();
            foreach(var n in AllButtons())if(n<0||n>127||n!=0&&!used.Add(n))return false;
            if(!float.IsFinite(axisCenter)||!float.IsFinite(axisEngage)||axisCenter<.05f||axisCenter>.45f||axisEngage<.46f||axisEngage>.95f||
                !float.IsFinite(stoppedKph)||stoppedKph<.01f||stoppedKph>.1f||!float.IsFinite(releasedThrottle)||releasedThrottle<.001f||releasedThrottle>.02f||
                !float.IsFinite(requiredBrake)||requiredBrake<.1f||requiredBrake>1)return false;
            error=null;return true;
        }
        public bool Save(out string error)
        {
            if(!Valid(out error))return false;
            PlayerPrefs.SetString(Key,JsonUtility.ToJson(this));PlayerPrefs.Save();Revision++;return true;
        }
        public bool SetMenu(int[] values)
        {
            if(values==null||values.Length!=6)return false;
            var old=menu;menu=(int[])values.Clone();
            if(!Save(out _)){menu=old;return false;}return true;
        }
    }
}
