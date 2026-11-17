using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using TerraDrive.Input.Moza;
using TerraDrive.Game;
using TerraDrive.Motion;
namespace TerraDrive.Hardware.Editor
{
    public sealed class SimulatorControlsWindow:EditorWindow
    {
        Vector2 scroll;int capture=-1;long sequence;MozaButtonFrame previous;bool waitRelease;
        static readonly string[] labels={"Меню вверх","Меню вниз","Меню влево","Меню вправо","A / подтвердить","B / отмена",
            "START / двигатель","MENU / пауза","Вход в регулировку посадки","Посадка вверх","Посадка вниз","Сброс посадки","Центрирование взгляда"};
        [MenuItem("Tools/Terra Drive/Hardware/Shared simulator controls")]
        public static void Open()=>GetWindow<SimulatorControlsWindow>("Общее управление Terra Drive");
        void OnEnable()=>EditorApplication.update+=PollCapture;
        void OnDisable(){EditorApplication.update-=PollCapture;SimulatorControls.Capturing=false;}
        void PollCapture()
        {
            if(capture<0||!EditorApplication.isPlaying)return;
            var source=UnityEngine.Object.FindFirstObjectByType<MozaDrivingInput>();
            if(source==null||!source.TryGetButtons(out var f)){waitRelease=true;return;}
            if(waitRelease){previous=f;if(f.Low==0&&f.High==0)waitRelease=false;return;}
            if(sequence==f.Sequence)return;sequence=f.Sequence;
            for(int i=1;i<128;i++)if(f.Pressed(i)||f.Held(i)&&!previous.Held(i))
            {
                var s=SimulatorControls.Current;var json=JsonUtility.ToJson(s);SetButton(s,capture,i);
                if(!s.Save(out var error)){JsonUtility.FromJsonOverwrite(json,s);ShowNotification(new GUIContent(error));}
                else {UnityEngine.Object.FindFirstObjectByType<MenuInput>()?.Configure(null);capture=-1;SimulatorControls.Capturing=false;}
                break;
            }
            previous=f;Repaint();
        }
        static void SetButton(SimulatorControls s,int n,int value)
        {
            if(n<6)s.menu[n]=value;
            else switch(n){case 6:s.ignition=value;break;case 7:s.pause=value;break;case 8:s.seatToggle=value;break;
                case 9:s.seatUp=value;break;case 10:s.seatDown=value;break;case 11:s.seatReset=value;break;case 12:s.recenter=value;break;}
        }
        void OnGUI()
        {
            using var v=new EditorGUILayout.ScrollViewScope(scroll);scroll=v.scrollPosition;
            var s=SimulatorControls.Current;
            EditorGUILayout.HelpBox("Единый профиль для всех сцен. Значения из импортированного MOZA API ещё нужно сверить с реальным ES. 0 = не назначено. Настройки сохраняются отдельно от прогресса маршрутов.",MessageType.Info);
            EditorGUILayout.LabelField("Профиль",GameSave.ActiveProfile);
            var before=JsonUtility.ToJson(s);var values=s.AllButtons();
            for(int i=0;i<labels.Length;i++)
            {
                using var row=new EditorGUILayout.HorizontalScope();
                SetButton(s,i,EditorGUILayout.IntField(labels[i],values[i]));
                if(EditorApplication.isPlaying&&GUILayout.Button(capture==i?"Жду кнопку…":"Определить",GUILayout.Width(115)))
                {capture=i;SimulatorControls.Capturing=true;waitRelease=true;sequence=0;}
            }
            if(capture>=0){EditorGUILayout.HelpBox("Отпустите кнопки, затем нажмите требуемую на реальном руле. Нужно выбрать Auto/MOZA; окно само SDK не запускает.",MessageType.Info);if(GUILayout.Button("Отменить определение")){capture=-1;SimulatorControls.Capturing=false;}}
            s.physicalLabelsConfirmed=EditorGUILayout.Toggle("Подписи проверены на ES",s.physicalLabelsConfirmed);
            var so=new SerializedObject(s);so.Update();
            foreach(string name in new[]{"backend","calibration","axisCenter","axisEngage","invertLongitudinal","stoppedKph","releasedThrottle","requiredBrake"})
                EditorGUILayout.PropertyField(so.FindProperty(name),true);
            so.ApplyModifiedPropertiesWithoutUndo();
            if(before!=JsonUtility.ToJson(s))EditorUtility.SetDirty(s);
            if(GUILayout.Button("Сохранить общий профиль"))
            {
                if(s.Save(out var error))
                {
                    var m=UnityEngine.Object.FindFirstObjectByType<MenuInput>();if(m!=null)m.Configure(null);
                    var r=UnityEngine.Object.FindFirstObjectByType<MozaDrivingInput>();if(r!=null){r.calibration=s.calibration;r.backend=s.backend;}
                    ShowNotification(new GUIContent("Сохранено для всех уровней"));
                }
                else ShowNotification(new GUIContent(error));
            }
            if(!s.Valid(out var e))EditorGUILayout.HelpBox(e,MessageType.Error);
            var selector=UnityEngine.Object.FindFirstObjectByType<TerraDrive.Input.T16000MDirectionSelector>();
            if(selector!=null)EditorGUILayout.LabelField("Продольная ось",$"Raw {selector.RawAxis:F3}, normalized {selector.Axis:F3}, armed {selector.Armed} / {selector.Status}");
        }
    }
    public static class SimulatorControlsSetup
    {
        [MenuItem("Tools/Terra Drive/Hardware/Install shared controls and disabled X-DOF adapter")]
        public static void Install()
        {
            if(EditorApplication.isPlaying||UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)throw new InvalidOperationException("Stop Play and save pending scene edits.");
            const string folder="Assets/TerraDrive/Hardware/Resources";
            if(!AssetDatabase.IsValidFolder(folder))AssetDatabase.CreateFolder("Assets/TerraDrive/Hardware","Resources");
            if(AssetDatabase.LoadAssetAtPath<SimulatorControls>(folder+"/Simulator Controls.asset")==null)
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<SimulatorControls>(),folder+"/Simulator Controls.asset");
            var setup=EditorSceneManager.GetSceneManagerSetup();
            try
            {
                foreach(var path in HardwareReadinessAudit.Scenes)
                {
                    var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
                    var source=UnityEngine.Object.FindFirstObjectByType<VehicleMotionTelemetry>();
                    var adapter=source.GetComponent<XDOFTelemetryAdapter>();
                    if(adapter==null)adapter=source.gameObject.AddComponent<XDOFTelemetryAdapter>();
                    adapter.source=source; // Leave every confirmation and hardware enable false.
                    EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
                }
            }
            finally{EditorSceneManager.RestoreSceneManagerSetup(setup);}
            AssetDatabase.SaveAssets();
        }
    }
}
