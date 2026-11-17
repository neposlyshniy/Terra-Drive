using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using ThrustmasterT16000M;

namespace TerraDrive.Hardware.Editor
{
    /// <summary>Editor-only passive diagnostics. No SDK initialization or platform writes.</summary>
    public sealed class HardwareDiagnosticsWindow : EditorWindow
    {
        private Vector2 scroll;
        private readonly SortedSet<int> seen=new();
        private double repaintAt,rateAt;
        private long sequence;
        private double physicsHz;
        [MenuItem("Tools/Terra Drive/Hardware/Readiness and diagnostics")]
        public static void Open()=>GetWindow<HardwareDiagnosticsWindow>("Terra Drive — оборудование");
        private void OnEnable(){minSize=new Vector2(660,640);EditorApplication.update+=Observe;}
        private void OnDisable()=>EditorApplication.update-=Observe;
        private void Observe()
        {
            double now=EditorApplication.timeSinceStartup;if(now<repaintAt)return;repaintAt=now+.1;
            if(EditorApplication.isPlaying)
            {
                for(int i=1;i<=16;i++)if(T16000MInput.GetButton(i)||T16000MInput.GetButtonDown(i))seen.Add(i);
                var t=Object.FindFirstObjectByType<VehicleMotionTelemetry>();
                if(t!=null&&now-rateAt>=1)
                {long next=t.Snapshot.Sequence;physicsHz=next>=sequence?(next-sequence)/(now-rateAt):0;sequence=next;rateAt=now;}
            }
            else{physicsHz=0;sequence=0;rateAt=now;}
            Repaint();
        }
        private void OnGUI()
        {
            using var view=new EditorGUILayout.ScrollViewScope(scroll);scroll=view.scrollPosition;
            EditorGUILayout.HelpBox("Пассивная диагностика: окно не запускает SDK, X-DOF или движение платформы. Программные имитаторы не подтверждают подключение оборудования.",MessageType.Info);
            var source=Object.FindFirstObjectByType<MozaDrivingInput>();
            EditorGUILayout.LabelField("MOZA R5 / ES / SR-P Lite",EditorStyles.boldLabel);
            if(source!=null)
            {
                EditorGUILayout.LabelField("Ввод",source.Mode+" / "+source.backend+" / "+source.Selected);
                EditorGUILayout.LabelField("Состояние",source.DeviceState+" — "+source.SdkStatus);
                EditorGUILayout.LabelField("Руль",source.SteeringStatus);
                EditorGUILayout.LabelField("Оси до калибровки",$"Steer {source.Raw.Steering:F3}   Gas {source.Raw.Throttle:F3}   Brake {source.Raw.Brake:F3}");
                if(source.TryGetButtons(out var buttons))EditorGUILayout.LabelField("Кнопки SDK",string.Join(", ",Enumerable.Range(1,127).Where(buttons.Held)));
                if(!string.IsNullOrEmpty(source.Error))EditorGUILayout.HelpBox(source.Error,MessageType.Warning);
                if(GUILayout.Button("Открыть существующую диагностику MOZA"))TerraDrive.Input.Moza.Editor.MozaDiagnosticsWindow.Open();
            }
            else EditorGUILayout.LabelField("Источник автомобиля отсутствует в этой сцене.");

            EditorGUILayout.Space();EditorGUILayout.LabelField("Thrustmaster T.16000M — только F/N/R",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Устройство",!EditorApplication.isPlaying?"Опрос доступен в Play Mode":T16000MInput.IsConnected?T16000MInput.DeviceName:"Не обнаружено");
            EditorGUILayout.LabelField("Удерживаются",string.Join(", ",Enumerable.Range(1,16).Where(T16000MInput.GetButton)));
            EditorGUILayout.LabelField("Замечены за сеанс",string.Join(", ",seen));
            if(GUILayout.Button("Очистить только историю диагностики"))seen.Clear();
            var selector=Object.FindFirstObjectByType<TerraDrive.Input.T16000MDirectionSelector>();
            if(selector!=null)
            {
                EditorGUILayout.LabelField("Продольная ось",$"Raw {selector.RawAxis:F3} → {selector.Axis:F3}; Armed {selector.Armed}");
                EditorGUILayout.LabelField("Селектор",selector.Status);
                if(GUILayout.Button("Общие назначения MOZA и параметры оси"))SimulatorControlsWindow.Open();
                if(GUILayout.Button("Показать селектор F/N/R в Inspector")){Selection.activeObject=selector;EditorGUIUtility.PingObject(selector);}
            }
            foreach(var d in InputSystem.devices.Where(d=>(d.description.product??"").IndexOf("16000",System.StringComparison.OrdinalIgnoreCase)>=0))
                EditorGUILayout.TextArea(d.displayName+" / "+d.layout+"\n"+string.Join("  ",d.allControls.Where(c=>c is UnityEngine.InputSystem.Controls.ButtonControl).Select(c=>c.path)));

            EditorGUILayout.Space();EditorGUILayout.LabelField("4DOF / X-DOF",EditorStyles.boldLabel);
            var motion=Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            var adapter=Object.FindFirstObjectByType<XDOFTelemetryAdapter>();
            EditorGUILayout.LabelField("Адаптер",adapter!=null?adapter.Status:"Не добавлен");
            EditorGUILayout.LabelField("Канал",adapter?.Channel??"Не открыт");
            EditorGUILayout.LabelField("Подключение X-DOF","Не определяется: импортированный протокол не имеет подтверждения от читателя");
            EditorGUILayout.LabelField("Протокол плагина","48 байт: Pitch/Roll/Yaw/Surge/Sway/Heave, double, период 20 мс");
            if(motion!=null)
            {
                EditorGUILayout.LabelField("Источник",motion.mode+" / "+motion.State+" / "+physicsHz.ToString("F1")+" физических кадров/с");
                var frame=motion.Snapshot;
                for(int i=0;i<6;i++)EditorGUILayout.LabelField(new[]{"Pitch °","Roll °","Yaw °/s","Surge m/s²","Sway m/s²","Heave m/s²"}[i],$"{frame.Raw[i]:F3} → {frame.Filtered[i]:F3}");
                if(!string.IsNullOrEmpty(motion.Error))EditorGUILayout.HelpBox(motion.Error,MessageType.Warning);
            }
            if(GUILayout.Button("Открыть существующую диагностику телеметрии"))TerraDrive.Motion.Editor.MotionTelemetryWindow.Open();
            EditorGUILayout.HelpBox("TEST IPC имеет собственный формат и не является X-DOF. Шильдик 12–15° не задаёт коэффициенты каналов или аппаратные ограничения игры.",MessageType.Info);
            var xr=Object.FindFirstObjectByType<TerraDrive.VR.VehicleXRMode>();
            EditorGUILayout.Space();EditorGUILayout.LabelField("Quest 2 / Quest 3 — PC VR",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("XR",xr==null?"Нет XR-владельца автомобиля":xr.ActiveMode+" / "+xr.Status);
            EditorGUILayout.LabelField("Сборка",EditorUserBuildSettings.activeBuildTarget.ToString());
        }
    }
}
