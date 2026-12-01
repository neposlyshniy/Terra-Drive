using System;
using System.Collections;
using TerraDrive.Hardware;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    public enum MenuLayout { Main, Routes, Buttons, Settings, Finish, Dialog, Loading, Bindings }
    public sealed class MenuOption
    {
        public string title, caption, value, number;
        public bool enabled = true, locked, section, activeSection;
        public MenuIcon icon;
        public float progress = -1f;
        public Action click;
        public Action<int> adjust;
        public Action<float> setProgress;
    }

    public sealed class MenuPanel : MonoBehaviour
    {
        [Serializable] public sealed class Row
        {
            public RectTransform transform;
            public Button button;
            public MenuPlate background;
            public Image progress, track, knob, separator;
            public MenuSymbol icon, lockIcon;
            public Text title, caption, value, number;
        }
        public MenuTheme theme;
        public Canvas canvas;
        public CanvasGroup group;
        public Material cockpitMaterial;
        public Text heading, eyebrow, introduction, footer;
        public Image logo, rule, loadingTrack, loadingValue;
        public MenuPlate settingsSurface, dialogSurface;
        public MenuSymbol emblem;
        public RectTransform buttonsRoot;
        public Button backButton;
        public Text backLabel, submitLabel;
        public Row[] rows;
        [Header("Finish screen only")]
        [Range(.75f, 1.4f)] public float finishDistance = .95f;
        [Range(.0005f, .0012f)] public float finishScale = .0008f;
        [Header("Loading screen in cockpit")]
        [Range(.75f, 1.4f)] public float loadingDistance = .95f;
        public bool Visible { get; private set; }
        public int Selected { get; private set; }
        public bool SettingsEditing { get; private set; }
        public MenuLayout Layout { get; private set; }
        public MenuOption[] Options { get; private set; } = Array.Empty<MenuOption>();
        public event Action<int> SelectedChanged;
        public event Action BackRequested;
        public event Action SettingsEditEnded;
        private Vector2 previousPointer;
        private bool mainScene, manuallyPlaced;
        private Transform menuView;
        private bool ready;
        private MenuPlate finishSurface;
        private Text finishChooseHint;
        private Button finishBackHint;
        private bool finishPoseActive;
        private Vector3 beforeFinishPosition, beforeFinishScale;
        private Quaternion beforeFinishRotation;
        private MenuFeedback feedback;
        private MainMenuControlGuide controlsGuide;
        private int selectionBeforeInput = -1;
        private const int SettingsPageSize = 7;
        private int settingsFirstRow, draggedSetting = -1;
        private MenuPlate settingsScrollTrack, settingsScrollThumb;
        private Transform beforeFinishParent;
        private Camera finishCamera;
        private bool finishTracked;

        internal void ConfigureFeedback(Transform owner) => feedback = new MenuFeedback(owner);
        internal void ApplyFeedbackVolume() => feedback?.ApplyVolume();

        internal void PlayConfirmation()
        {
            selectionBeforeInput = -1;
            feedback?.Confirm();
        }

        public void ConfigureScene(bool isMain, Transform fixedView)
        {
            mainScene = isMain; menuView = fixedView;
            if (!isMain) UseCockpitMaterial();
        }
        public void MarkManualPlacement() => manuallyPlaced = true;
        public void UseCockpitMaterial()
        {
            if (cockpitMaterial == null) return;
            foreach (var graphic in GetComponentsInChildren<Graphic>(true)) graphic.material = cockpitMaterial;
        }
        private void Awake() => BindButtons();
        private void BindButtons()
        {
            if (ready) return;
            for(int i=0;i<rows.Length;i++){int index=i;rows[i].button.onClick.AddListener(()=>ActivateWithPointer(index));}
            backButton.onClick.AddListener(()=>BackRequested?.Invoke());ready=true;
        }
        private void EnsureRows(int count)
        {
            int existing = rows.Length;
            if (existing >= count) return;
            var template = rows[existing - 1];
            Array.Resize(ref rows, count);
            for (int i = existing; i < count; i++)
            {
                var root = Instantiate(template.transform, buttonsRoot, false);
                root.name = "Menu item " + (i + 1);
                var row = new Row
                {
                    transform = root, button = root.GetComponent<Button>(), background = root.GetComponent<MenuPlate>(),
                    track = Child(template.track), progress = Child(template.progress), knob = Child(template.knob),
                    separator = Child(template.separator), icon = Child(template.icon), lockIcon = Child(template.lockIcon),
                    title = Child(template.title), caption = Child(template.caption), value = Child(template.value), number = Child(template.number)
                };
                rows[i] = row;
                int index = i;
                row.button.onClick.AddListener(() => ActivateWithPointer(index));

                T Child<T>(T element) where T : Component =>
                    root.GetChild(element.transform.GetSiblingIndex()).GetComponent<T>();
            }
        }
        public void Show(string title,string subtitle,string info,MenuOption[] options,string help,int selected=0,MenuLayout layout=MenuLayout.Buttons,
            bool centerButtonStack=false)
        {
            selectionBeforeInput = -1;
            EnsureRows(options.Length);
            bool sameSettings = layout == MenuLayout.Settings && Layout == layout &&
                Array.FindIndex(Options, o => o.activeSection) == Array.FindIndex(options, o => o.activeSection);
            if (!sameSettings)
            {
                SettingsEditing = false;
                settingsFirstRow = 0;
                draggedSetting = -1;
            }
            if (layout != MenuLayout.Finish) RestoreFinishPose();
            if (finishSurface != null) finishSurface.gameObject.SetActive(layout == MenuLayout.Finish);
            if (finishChooseHint != null) finishChooseHint.gameObject.SetActive(false);
            if (finishBackHint != null) finishBackHint.gameObject.SetActive(false);
            Visible=true;gameObject.SetActive(true);group.alpha=1;group.interactable=true;
            Options=options;Layout=layout;Selected=Mathf.Clamp(selected,0,Mathf.Max(0,options.Length-1));
            heading.text=title.ToUpperInvariant();introduction.text=info;footer.text=help;
            eyebrow.gameObject.SetActive(false);
            bool main=layout==MenuLayout.Main,routes=layout==MenuLayout.Routes,settings=layout==MenuLayout.Settings;
            bool finish=layout==MenuLayout.Finish,dialog=layout==MenuLayout.Dialog,loading=layout==MenuLayout.Loading;
            bool compactSettings = settings && options.Length - SettingsTabs > 3;
            var controls = SimulatorControls.Current;
            if (main && Application.isPlaying)
            {
                controlsGuide ??= new MainMenuControlGuide(transform, theme);
                controlsGuide.Refresh(controls);
            }
            if (controlsGuide != null) controlsGuide.Root.gameObject.SetActive(main);
            logo.gameObject.SetActive(true);logo.sprite=main||routes?theme.stackedLogo:theme.horizontalLogo;
            Set(logo.rectTransform,main?new Vector2(0,275):new Vector2(-545,422),main?new Vector2(1080,470):new Vector2(460,160));
            heading.gameObject.SetActive(!main);
            Set(heading.rectTransform,new Vector2(195,420),new Vector2(1120,110));heading.fontSize=theme.headingSize;heading.alignment=TextAnchor.MiddleRight;
            Set(rule.rectTransform,new Vector2(0,350),new Vector2(1510,3));rule.gameObject.SetActive(!main&&!finish);
            if(routes){Set(logo.rectTransform,new Vector2(-570,420),new Vector2(400,240));Set(rule.rectTransform,new Vector2(210,350),new Vector2(1060,3));}
            introduction.gameObject.SetActive(!main&&!routes&&!settings&&!dialog&&layout!=MenuLayout.Bindings);
            Set(introduction.rectTransform,new Vector2(0,292),new Vector2(1460,58));introduction.alignment=TextAnchor.MiddleCenter;
            introduction.fontSize=30;
            settingsSurface.gameObject.SetActive(settings);dialogSurface.gameObject.SetActive(dialog);
            loadingTrack.gameObject.SetActive(loading);loadingValue.gameObject.SetActive(loading);
            if(loading)loadingValue.fillAmount=0f;
            emblem.gameObject.SetActive(finish);
            if(finish)
            {
                EnsureFinishElements();
                finishSurface.gameObject.SetActive(true);
                logo.gameObject.SetActive(false);
                Set(emblem.rectTransform,new Vector2(0,332),new Vector2(86,86));emblem.icon=MenuIcon.Flags;emblem.color=theme.orange;
                Set(heading.rectTransform,new Vector2(0,243),new Vector2(1110,90));heading.fontSize=70;heading.alignment=TextAnchor.MiddleCenter;
                Set(introduction.rectTransform,new Vector2(0,158),new Vector2(1060,76));introduction.fontSize=50;
                rule.gameObject.SetActive(true);
                Set(rule.rectTransform,new Vector2(0,105),new Vector2(1000,2));
            }
            if(dialog)
            {
                Set(heading.rectTransform,new Vector2(0,195),new Vector2(1300,130));heading.alignment=TextAnchor.MiddleCenter;heading.fontSize=76;
                introduction.gameObject.SetActive(true);Set(introduction.rectTransform,new Vector2(0,75),new Vector2(1200,110));introduction.fontSize=31;
                rule.gameObject.SetActive(false);
            }
            if(loading){Set(heading.rectTransform,new Vector2(0,80),new Vector2(1400,180));heading.alignment=TextAnchor.MiddleCenter;heading.fontSize=85;Set(introduction.rectTransform,new Vector2(0,-60),new Vector2(1400,80));}
            backButton.gameObject.SetActive(!main&&!loading);
            string back = HardwareControlLabels.Action(controls.menu[5], "назад");
            string choose = HardwareControlLabels.Action(controls.menu[4], "выбрать");
            backLabel.text=string.IsNullOrEmpty(back) ? "НАЗАД" : back.ToUpperInvariant();
            submitLabel.text=choose.ToUpperInvariant();
            submitLabel.gameObject.SetActive(!main && !loading && !string.IsNullOrEmpty(choose));footer.gameObject.SetActive(!string.IsNullOrWhiteSpace(help));
            Set(footer.rectTransform,new Vector2(0,-430),new Vector2(1420,50));footer.fontSize=21;footer.alignment=TextAnchor.MiddleCenter;
            if (finish)
            {
                // Keep all hints inside the same compact block.
                bool canChoose = options.Length > 0 && options[0].enabled;
                backButton.gameObject.SetActive(false);submitLabel.gameObject.SetActive(false);footer.gameObject.SetActive(false);
                finishChooseHint.text = canChoose ? choose : help;
                finishBackHint.GetComponent<Text>().text = string.IsNullOrEmpty(back) ? "Назад" : back;
                finishChooseHint.gameObject.SetActive(true);finishBackHint.gameObject.SetActive(canChoose);
                Set(finishChooseHint.rectTransform,canChoose?new Vector2(-245,-338):new Vector2(0,-338),canChoose?new Vector2(470,48):new Vector2(1030,48));
            }
            int item=0;
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];row.transform.gameObject.SetActive(i<options.Length);if(i>=options.Length)continue;
                var option=options[i];
                row.title.text=option.title.ToUpperInvariant();row.caption.text=option.caption??"";row.value.text=option.value??"";row.number.text=option.number??"";
                row.button.interactable=option.enabled;row.icon.icon=option.icon;row.icon.SetVerticesDirty();
                row.icon.gameObject.SetActive(option.icon!=MenuIcon.None);row.lockIcon.gameObject.SetActive(option.locked);
                row.number.gameObject.SetActive(routes);row.separator.gameObject.SetActive(routes);
                row.caption.gameObject.SetActive(routes||layout==MenuLayout.Bindings||settings&&!option.section&&option.progress<0);
                row.value.gameObject.SetActive(!string.IsNullOrEmpty(option.value));
                row.progress.gameObject.SetActive(option.progress>=0);row.track.gameObject.SetActive(option.progress>=0);row.knob.gameObject.SetActive(option.progress>=0);
                row.progress.fillAmount=Mathf.Clamp01(option.progress);row.background.gameObject.SetActive(true);
                row.title.color=option.enabled&&!option.locked?theme.white:theme.muted;row.caption.color=theme.muted;row.value.color=theme.white;
                row.title.fontSize=main?theme.mainButtonSize:finish?51:theme.buttonSize;row.title.alignment=TextAnchor.MiddleLeft;
                row.background.slant=25;row.background.raycastTarget=false;
                row.title.rectTransform.localScale=new Vector3(.88f,1,1);
                row.title.resizeTextForBestFit = false;
                row.value.resizeTextForBestFit = false;
                Set(row.caption.rectTransform,new Vector2(0,-27),new Vector2(1100,48));row.caption.fontSize=27;
                Set(row.icon.rectTransform,new Vector2(-425,0),new Vector2(66,66));
                Set(row.title.rectTransform,new Vector2(65,0),new Vector2(900,88));
                Set(row.value.rectTransform,new Vector2(535,0),new Vector2(300,60));row.value.fontSize=29;row.value.alignment=TextAnchor.MiddleRight;
                if(main||finish||layout==MenuLayout.Buttons)
                {
                    float y=main?-70f:finish?-65f:200f;float spacing=main?151f:134f;
                    Set(row.transform,new Vector2(0,y-i*spacing),new Vector2(1060,118));
                    if(layout==MenuLayout.Buttons&&!centerButtonStack)Set(row.transform,new Vector2(-180,y-i*spacing),new Vector2(1060,118));
                    if(finish)
                    {
                        Set(row.transform,new Vector2(0,36-i*125),new Vector2(1000,106));row.title.fontSize=48;
                        Set(row.icon.rectTransform,new Vector2(-400,0),new Vector2(57,57));
                        Set(row.title.rectTransform,new Vector2(65,0),new Vector2(850,82));
                    }
                }
                else if(routes)
                {
                    Set(row.transform,new Vector2(0,190-i*226),new Vector2(1510,196));
                    Set(row.number.rectTransform,new Vector2(-597,0),new Vector2(230,154));row.number.fontSize=122;row.number.color=theme.muted;
                    Set(row.title.rectTransform,new Vector2(175,43),new Vector2(1260,85));row.title.fontSize=theme.routeTitleSize;
                    Set(row.caption.rectTransform,new Vector2(150,-48),new Vector2(1130,66));row.caption.fontSize=theme.routeDescriptionSize;
                    Set(row.separator.rectTransform,new Vector2(120,-1),new Vector2(1060,2));
                    Set(row.lockIcon.rectTransform,new Vector2(645,0),new Vector2(76,85));
                    Set(row.value.rectTransform,new Vector2(570,-73),new Vector2(280,30));row.value.fontSize=20;
                }
                else if(settings)
                {
                    if(option.section)
                    {
                        Set(row.transform,new Vector2(-570,211-i*118),new Vector2(365,100));
                        Set(row.icon.rectTransform,new Vector2(-120,0),new Vector2(50,50));
                        Set(row.title.rectTransform,new Vector2(55,0),new Vector2(265,70));row.title.fontSize=34;
                    }
                    else
                    {
                        Set(row.transform,new Vector2(260,compactSettings?250-item*84:180-item*145),
                            new Vector2(920,compactSettings?76:123));item++;
                        bool textValue = option.progress < 0 && !string.IsNullOrEmpty(option.value);
                        Set(row.title.rectTransform,new Vector2(textValue?-152:-30,compactSettings?(option.progress>=0?16:5):option.progress>=0?30:15),
                            new Vector2(textValue?626:870,compactSettings?41:68));row.title.fontSize=compactSettings?34:37;
                        row.title.resizeTextForBestFit = true;row.title.resizeTextMinSize=24;row.title.resizeTextMaxSize=row.title.fontSize;
                        Set(row.caption.rectTransform,new Vector2(-10,-29),new Vector2(870,compactSettings?25:54));row.caption.fontSize=compactSettings?20:23;
                        float sliderY = compactSettings ? -20 : -31;
                        Set(row.value.rectTransform,new Vector2(textValue?285:365,option.progress>=0?sliderY:10),new Vector2(textValue?310:150,48));row.value.fontSize=31;
                        row.value.resizeTextForBestFit = true;row.value.resizeTextMinSize=20;row.value.resizeTextMaxSize=31;
                        Set(row.track.rectTransform,new Vector2(-75,sliderY),new Vector2(690,10));
                        Set(row.progress.rectTransform,new Vector2(-75,sliderY),new Vector2(690,10));
                        Set(row.knob.rectTransform,new Vector2(-420+690*Mathf.Clamp01(option.progress),sliderY),new Vector2(23,23));
                    }
                }
                else if(dialog)
                {
                    Set(row.transform,new Vector2(0,-75-i*132),new Vector2(720,106));
                    Set(row.icon.rectTransform,new Vector2(-265,0),new Vector2(55,55));Set(row.title.rectTransform,new Vector2(85,0),new Vector2(600,75));
                }
                else if(layout==MenuLayout.Bindings)
                {
                    Set(row.transform,new Vector2(0,235-i*88),new Vector2(1450,78));row.title.fontSize=34;
                    Set(row.title.rectTransform,new Vector2(-270,9),new Vector2(750,55));
                    Set(row.caption.rectTransform,new Vector2(-270,-23),new Vector2(750,32));row.caption.fontSize=20;
                    Set(row.value.rectTransform,new Vector2(485,0),new Vector2(380,60));row.value.fontSize=30;
                }
                Paint(row,option,i==Selected,true);
            }
            if(options.Length>0&&!options[Selected].enabled)Move(1, false);
            UpdateSettingsWindow(true);
            UpdateSettingsHints();
            if(mainScene&&menuView!=null&&!manuallyPlaced)
            {
                float distance=main?theme.mainDistance:routes?theme.routeDistance:theme.wideDistance;
                Vector3 forward=Vector3.ProjectOnPlane(menuView.forward,Vector3.up).normalized;
                transform.SetPositionAndRotation(menuView.position+forward*distance+(main?menuView.right*theme.mainOffset.x:Vector3.zero)+Vector3.up*(main?theme.mainOffset.y:.04f),Quaternion.LookRotation(forward));
                transform.localScale=Vector3.one*(main?theme.mainScale:routes?theme.routeScale:theme.wideScale);
            }
            else if (finish && finishPoseActive) FitFinish();
            else transform.localScale=Vector3.one*(finish?finishScale:theme.worldScale);
        }
        private void EnsureFinishElements()
        {
            if (finishSurface != null) return;
            var surface = new GameObject("Finish composition", typeof(RectTransform), typeof(CanvasRenderer), typeof(MenuPlate));
            surface.transform.SetParent(transform, false);surface.transform.SetAsFirstSibling();
            finishSurface = surface.GetComponent<MenuPlate>();finishSurface.raycastTarget = false;
            Set(finishSurface.rectTransform,Vector2.zero,new Vector2(1150,790));
            Color top=theme.graphiteLight,bottom=theme.graphite;top.a=bottom.a=.985f;
            finishSurface.Paint(top,bottom,theme.outline,2f);
            finishSurface.material=cockpitMaterial;
            finishChooseHint = FinishHint("Finish choose hint",new Vector2(-245,-338));
            var back = FinishHint("Finish back hint",new Vector2(245,-338));
            finishBackHint=back.gameObject.AddComponent<Button>();finishBackHint.transition=Selectable.Transition.None;
            finishBackHint.onClick.AddListener(()=>BackRequested?.Invoke());
        }
        private Text FinishHint(string name,Vector2 position)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));go.transform.SetParent(transform,false);
            var label=go.GetComponent<Text>();label.font=theme.bodyFont;label.fontSize=29;label.color=theme.white;
            label.alignment=TextAnchor.MiddleCenter;label.raycastTarget=false;label.material=cockpitMaterial;
            Set(label.rectTransform,position,new Vector2(470,48));return label;
        }
        public void PlaceFinishAtView(Camera view, bool trackedView)
        {
            if (Layout != MenuLayout.Finish || view == null) return;
            if (!finishPoseActive)
            {
                beforeFinishParent = transform.parent;
                beforeFinishPosition = transform.localPosition;
                beforeFinishRotation = transform.localRotation;
                beforeFinishScale = Vector3.one * theme.worldScale;
                finishPoseActive = true;
            }
            if (view == finishCamera && trackedView == finishTracked) return;
            finishCamera = view;
            finishTracked = trackedView;
            transform.SetParent(trackedView ? beforeFinishParent : view.transform, true);
            float distance = Mathf.Max(finishDistance, view.nearClipPlane + .05f);
            transform.SetPositionAndRotation(view.transform.position + view.transform.forward * distance, view.transform.rotation);
            FitFinish();
        }
        private void FitFinish()
        {
            if (finishCamera == null || finishSurface == null) return;
            float distance = Mathf.Max(finishDistance, finishCamera.nearClipPlane + .05f);
            float height = 2f * distance * Mathf.Tan(finishCamera.fieldOfView * .5f * Mathf.Deg2Rad);
            var size = finishSurface.rectTransform.sizeDelta;
            float fit = Mathf.Min(height / size.y, height * finishCamera.aspect / size.x) * .86f;
            transform.localScale = Vector3.one * Mathf.Min(finishScale, fit);
        }
        public void PlaceLoadingAtView(Camera view)
        {
            if (Layout != MenuLayout.Loading || mainScene || view == null) return;
            // Reuse the approved main-menu loading layout at the same apparent size.
            // Only its distance/orientation changes to fit the cockpit; place once, without head locking.
            float ratio = loadingDistance / Mathf.Max(.01f, theme.wideDistance);
            transform.SetPositionAndRotation(view.transform.position + view.transform.forward * loadingDistance
                + view.transform.up * (.04f * ratio), view.transform.rotation);
            transform.localScale = Vector3.one * (theme.wideScale * ratio);
        }
        private void RestoreFinishPose()
        {
            if (!finishPoseActive) return;
            transform.SetParent(beforeFinishParent, false);
            transform.localPosition=beforeFinishPosition;transform.localRotation=beforeFinishRotation;transform.localScale=beforeFinishScale;
            finishPoseActive=false;
            finishCamera=null;
        }
        private static void Set(RectTransform r,Vector2 p,Vector2 size){r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;r.anchoredPosition=p;r.sizeDelta=size;}
        private void Paint(Row row,MenuOption option,bool selected,bool immediate)
        {
            bool active=selected&&option.enabled,tab=option.section&&option.activeSection;
            bool outline=Layout==MenuLayout.Routes||Layout==MenuLayout.Settings&&!option.section||option.section&&!option.activeSection;
            Color upper=(active||tab)&&!outline?theme.orangeLight:theme.graphiteLight;
            Color bottom=(active||tab)&&!outline?theme.orange:theme.graphite;
            Color edge=active||tab?theme.orange:theme.outline;
            if(Layout==MenuLayout.Settings&&!option.section)
            {
                upper=active?new Color(.12f,.12f,.12f,.35f):Color.clear;
                bottom=active?new Color(.03f,.03f,.03f,.35f):Color.clear;
                edge=active?theme.orange:Color.clear;
                if (active && SettingsEditing)
                {
                    upper = new Color(.44f,.19f,.04f,.95f);
                    bottom = new Color(.18f,.09f,.04f,.95f);
                    edge = theme.orangeLight;
                }
            }
            if(!option.enabled){upper=theme.graphite;bottom=theme.graphite;edge=theme.outline*.6f;}
            float t=immediate?1f:1f-Mathf.Exp(-Time.unscaledDeltaTime*17f);
            row.background.Paint(Color.Lerp(row.background.color,upper,t),Color.Lerp(row.background.lower,bottom,t),Color.Lerp(row.background.border,edge,t),active?3f:1.5f);
            row.icon.color=option.enabled?theme.white:theme.muted;row.lockIcon.color=theme.muted;
            if (Layout == MenuLayout.Settings) row.value.color = active && SettingsEditing ? theme.orangeLight : option.enabled ? theme.white : theme.muted;
            row.caption.color=Layout==MenuLayout.Bindings&&active?new Color(.07f,.07f,.07f):theme.muted;
            if(Layout==MenuLayout.Routes)row.number.color=active?theme.orangeLight:theme.muted;
        }
        public void Hide(){Visible=false;group.alpha=0;group.interactable=false;selectionBeforeInput=-1;SettingsEditing=false;draggedSetting=-1;}
        private int SettingsTabs
        {
            get
            {
                int firstSetting = Array.FindIndex(Options, o => !o.section);
                return firstSetting < 0 ? Options.Length : firstSetting;
            }
        }
        public void Move(int direction, bool playSound = true)
        {
            if(!Visible||Options.Length==0)return;
            if (Layout == MenuLayout.Settings && SettingsEditing) return;
            bool settings = Layout == MenuLayout.Settings;
            int tabs = settings ? SettingsTabs : 0;
            int first = settings && Selected >= tabs ? tabs : 0;
            int count = (settings && Selected < tabs ? tabs : Options.Length) - first;
            int candidate = Selected;
            for (int i = 0; i < count; i++)
            {
                candidate = first + (candidate - first + direction + count) % count;
                if (Options[candidate].enabled) { Select(candidate, playSound); return; }
            }
        }
        private void Select(int index, bool playSound, bool notify = true)
        {
            int previous = Selected;
            Selected = index;
            UpdateSettingsWindow(true);
            if (notify && previous != index) SelectedChanged?.Invoke(index);
            if (playSound) QueueNavigation(previous);
            UpdateSettingsHints();
        }
        public void Activate(int index)
        {
            if (!Visible || index < 0 || index >= Options.Length || !Options[index].enabled) return;
            if (Layout == MenuLayout.Settings)
            {
                if (EndSettingsEdit()) return;
                if (Options[index].section) { FocusSetting(); return; }
                if (Options[index].adjust != null)
                {
                    Select(index, false);
                    SettingsEditing = true;
                    Paint(rows[index], Options[index], true, true);
                    UpdateSettingsHints();
                    PlayConfirmation();
                    return;
                }
            }
            Selected = index;
            PlayConfirmation();
            Options[index].click?.Invoke();
        }
        public bool EndSettingsEdit()
        {
            if (!SettingsEditing) return false;
            SettingsEditing = false;
            Paint(rows[Selected], Options[Selected], true, true);
            UpdateSettingsHints();
            PlayConfirmation();
            SettingsEditEnded?.Invoke();
            return true;
        }
        private void ActivateWithPointer(int index)
        {
            if (Layout != MenuLayout.Settings) { Activate(index); return; }
            if (!Visible || index < 0 || index >= Options.Length || !Options[index].enabled) return;
            EndSettingsEdit();
            Select(index, false, false);
            var option = Options[index];
            PlayConfirmation();
            if (option.adjust != null && option.setProgress == null)
            {
                option.adjust(1);
                SettingsEditEnded?.Invoke();
            }
            else option.click?.Invoke();
        }
        public void Adjust(int direction)
        {
            if (!Visible || Options.Length == 0) return;
            if (Layout != MenuLayout.Settings || SettingsEditing)
            {
                Options[Selected].adjust?.Invoke(direction);
                return;
            }
            if (direction > 0 && Selected < SettingsTabs) FocusSetting();
            if (direction < 0 && Selected >= SettingsTabs)
            {
                int tab = Array.FindIndex(Options, o => o.activeSection);
                if (tab >= 0) Select(tab, true);
            }
        }
        private void FocusSetting()
        {
            if (Selected < SettingsTabs && !Options[Selected].activeSection) SelectedChanged?.Invoke(Selected);
            for (int i = SettingsTabs; i < Options.Length; i++)
                if (Options[i].enabled) { Select(i, true); return; }
        }
        private void UpdateSettingsHints()
        {
            if (Layout != MenuLayout.Settings || Options.Length == 0) return;
            var buttons = SimulatorControls.Current.menu;
            string back = HardwareControlLabels.Action(buttons[5], SettingsEditing ? "сохранить" : "назад");
            string submitAction = SettingsEditing ? "подтвердить" : Options[Selected].adjust != null ? "редактировать" : "выбрать";
            string submit = HardwareControlLabels.Action(buttons[4], submitAction);
            backLabel.text = (string.IsNullOrEmpty(back) ? SettingsEditing ? "Сохранить" : "Назад" : back).ToUpperInvariant();
            submitLabel.text = submit.ToUpperInvariant();
        }
        private void UpdateSettingsWindow(bool ensureSelected)
        {
            bool settings = Layout == MenuLayout.Settings;
            int tabs = settings ? SettingsTabs : 0;
            int count = Options.Length - tabs;
            bool scroll = settings && count > SettingsPageSize;
            if (settingsScrollTrack != null)
            {
                settingsScrollTrack.gameObject.SetActive(scroll);
                settingsScrollThumb.gameObject.SetActive(scroll);
            }
            if (!settings || count <= 3) return;
            if (ensureSelected && Selected >= tabs)
            {
                int item = Selected - tabs;
                if (item < settingsFirstRow) settingsFirstRow = item;
                if (item >= settingsFirstRow + SettingsPageSize) settingsFirstRow = item - SettingsPageSize + 1;
            }
            settingsFirstRow = Mathf.Clamp(settingsFirstRow, 0, Mathf.Max(0, count - SettingsPageSize));
            for (int i = tabs; i < Options.Length; i++)
            {
                int item = i - tabs - settingsFirstRow;
                var row = rows[i].transform;
                row.gameObject.SetActive(item >= 0 && item < SettingsPageSize);
                row.anchoredPosition = new Vector2(260, 250 - item * 84);
            }
            if (!scroll) return;
            settingsScrollTrack ??= ScrollPlate("Settings scroll track",theme.outline);
            settingsScrollThumb ??= ScrollPlate("Settings scroll position",theme.orange);
            const float length = 580f;
            float grip = length * SettingsPageSize / count;
            Set(settingsScrollTrack.rectTransform,new Vector2(733,-2),new Vector2(5,length));
            Set(settingsScrollThumb.rectTransform,
                new Vector2(733,-2+length*.5f-grip*.5f-settingsFirstRow*(length-grip)/(count-SettingsPageSize)),new Vector2(7,grip));
        }
        private MenuPlate ScrollPlate(string label, Color color)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(CanvasRenderer), typeof(MenuPlate));
            go.transform.SetParent(transform,false);
            var plate = go.GetComponent<MenuPlate>();
            plate.material = mainScene ? null : cockpitMaterial;
            plate.raycastTarget = false;
            plate.slant = 0;
            plate.Paint(color,color,color,0);
            return plate;
        }
        public void SetHelp(string value){footer.text=value;footer.gameObject.SetActive(!string.IsNullOrWhiteSpace(value));}
        public void SetLoadingProgress(float value)
        {
            loadingValue.fillAmount=Mathf.Clamp01(value);
            SetHelp(Mathf.RoundToInt(value*100f)+"%");
        }
        public IEnumerator Fade(float target,float seconds)
        {
            float from=group.alpha;for(float t=0;t<seconds;t+=Time.unscaledDeltaTime){group.alpha=Mathf.Lerp(from,target,Mathf.SmoothStep(0,1,t/seconds));yield return null;}group.alpha=target;
        }
        private void QueueNavigation(int previous)
        {
            if (previous != Selected && selectionBeforeInput < 0) selectionBeforeInput = previous;
        }

        private void LateUpdate()
        {
            if (Visible && selectionBeforeInput >= 0 && selectionBeforeInput != Selected) feedback?.Navigate();
            selectionBeforeInput = -1;
        }

        private void Update()
        {
            if(!Visible)return;
            if (Layout == MenuLayout.Finish && !finishTracked) FitFinish();
            for(int i=0;i<Options.Length;i++)Paint(rows[i],Options[i],i==Selected,false);
            var mouse=Mouse.current;var view=Camera.main;if(mouse==null||view==null||UnityEngine.XR.XRSettings.isDeviceActive)return;
            Vector2 p=mouse.position.ReadValue();bool moved=(p-previousPointer).sqrMagnitude>.1f;previousPointer=p;
            if (Layout == MenuLayout.Settings && HandleSettingsPointer(mouse,view,p)) return;
            for(int i=0;i<Options.Length;i++)
            {
                if(!Options[i].enabled||!rows[i].transform.gameObject.activeSelf||
                   !RectTransformUtility.RectangleContainsScreenPoint(rows[i].transform,p,view))continue;
                if (moved && !SettingsEditing) Select(i, true, false);
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    if (Layout == MenuLayout.Settings && Options[i].setProgress != null)
                    {
                        EndSettingsEdit();
                        Select(i, false, false);
                        draggedSetting = i;
                        PlayConfirmation();
                        SetProgressFromPointer(view,p);
                    }
                    else rows[i].button.onClick.Invoke();
                }
                return;
            }
            var back=Layout==MenuLayout.Finish?finishBackHint:backButton;
            if(back!=null&&back.gameObject.activeSelf&&mouse.leftButton.wasPressedThisFrame&&RectTransformUtility.RectangleContainsScreenPoint((RectTransform)back.transform,p,view))back.onClick.Invoke();
        }
        private bool HandleSettingsPointer(Mouse mouse, Camera view, Vector2 position)
        {
            if (draggedSetting >= 0)
            {
                if (mouse.leftButton.isPressed) SetProgressFromPointer(view,position);
                else
                {
                    draggedSetting = -1;
                    SettingsEditEnded?.Invoke();
                }
                return true;
            }
            float wheel = mouse.scroll.ReadValue().y;
            if (SettingsEditing || Mathf.Abs(wheel) < .1f || Options.Length - SettingsTabs <= SettingsPageSize ||
                !RectTransformUtility.RectangleContainsScreenPoint(settingsSurface.rectTransform, position, view)) return false;
            settingsFirstRow += wheel > 0 ? -1 : 1;
            UpdateSettingsWindow(false);
            return true;
        }
        private void SetProgressFromPointer(Camera view, Vector2 position)
        {
            var option = Options[draggedSetting];
            var track = rows[draggedSetting].track.rectTransform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(track,position,view,out var point)) return;
            float value = Mathf.Round(20f * Mathf.InverseLerp(track.rect.xMin,track.rect.xMax,point.x)) * .05f;
            if (!Mathf.Approximately(value, option.progress)) option.setProgress?.Invoke(value);
        }
    }
}
