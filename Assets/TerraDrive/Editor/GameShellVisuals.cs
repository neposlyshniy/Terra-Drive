using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TerraDrive.Game;

namespace TerraDrive.Editor
{
    public static class GameShellVisuals
    {
        public const string Content="Assets/TerraDrive/Game/Content";
        private static MenuTheme theme;
        public static GameObject BuildPrefab()
        {
            theme=LoadTheme();
            var path=Content+"/World Menu.prefab";
            bool exists=AssetDatabase.LoadAssetAtPath<GameObject>(path)!=null;
            var go=exists?PrefabUtility.LoadPrefabContents(path):new GameObject("Terra Drive - world menu",typeof(RectTransform),typeof(Canvas),typeof(CanvasGroup),typeof(MenuPanel));
            if(!exists)go.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            Populate(go.GetComponent<MenuPanel>());
            var saved=PrefabUtility.SaveAsPrefabAsset(go,path);
            if(exists)PrefabUtility.UnloadPrefabContents(go);else Object.DestroyImmediate(go);
            return saved;
        }
        public static MenuTheme LoadTheme()
        {
            var path=Content+"/Offroad Menu Theme.asset";
            var t=AssetDatabase.LoadAssetAtPath<MenuTheme>(path);
            if(t==null){t=ScriptableObject.CreateInstance<MenuTheme>();AssetDatabase.CreateAsset(t,path);}
            t.displayFont=AssetDatabase.LoadAssetAtPath<Font>(Content+"/Fonts/Roboto-BlackItalic.ttf");
            t.bodyFont=AssetDatabase.LoadAssetAtPath<Font>(Content+"/Fonts/Roboto-Medium.ttf");
            t.stackedLogo=ImportSprite(Content+"/TerraDrive Logo.png");
            t.horizontalLogo=ImportSprite(Content+"/TerraDrive Logo Horizontal.png");
            t.sliderKnob=LoadKnob();
            t.solidSprite=LoadSolid();
            EditorUtility.SetDirty(t);return t;
        }
        private static Sprite LoadSolid()
        {
            string path=Content+"/UI White.asset";
            foreach(var asset in AssetDatabase.LoadAllAssetsAtPath(path))if(asset is Sprite sprite)return sprite;
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){name="UI white"};texture.SetPixels(new[]{Color.white,Color.white,Color.white,Color.white});texture.Apply();AssetDatabase.CreateAsset(texture,path);
            var solid=Sprite.Create(texture,new Rect(0,0,2,2),Vector2.one*.5f);solid.name="UI solid";AssetDatabase.AddObjectToAsset(solid,texture);return solid;
        }
        private static Sprite LoadKnob()
        {
            string path=Content+"/Slider Handle.asset";
            var saved=AssetDatabase.LoadAllAssetsAtPath(path);
            foreach(var asset in saved)if(asset is Sprite sprite)return sprite;
            var texture=new Texture2D(48,48,TextureFormat.RGBA32,false){name="White slider handle"};
            for(int y=0;y<48;y++)for(int x=0;x<48;x++)texture.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(23.5f-Vector2.Distance(new Vector2(x,y),new Vector2(23.5f,23.5f)))));
            texture.Apply();AssetDatabase.CreateAsset(texture,path);
            var knob=Sprite.Create(texture,new Rect(0,0,48,48),Vector2.one*.5f);knob.name="Slider handle";AssetDatabase.AddObjectToAsset(knob,texture);return knob;
        }
        private static Sprite ImportSprite(string path)
        {
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            if(importer.textureType!=TextureImporterType.Sprite||importer.mipmapEnabled)
            {
                importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;
                importer.mipmapEnabled=false;importer.alphaIsTransparency=true;importer.textureCompression=TextureImporterCompression.Uncompressed;
                importer.maxTextureSize=2048;importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
        private static void Populate(MenuPanel panel)
        {
            for(int i=panel.transform.childCount-1;i>=0;i--)Object.DestroyImmediate(panel.transform.GetChild(i).gameObject);
            var root=(RectTransform)panel.transform;root.sizeDelta=new Vector2(1600,1000);root.localScale=Vector3.one*theme.worldScale;
            panel.theme=theme;panel.canvas=panel.GetComponent<Canvas>();panel.canvas.renderMode=RenderMode.WorldSpace;panel.canvas.sortingOrder=30;
            panel.group=panel.GetComponent<CanvasGroup>();panel.group.alpha=0;
            panel.cockpitMaterial=AssetDatabase.LoadAssetAtPath<Material>(Content+"/Cockpit Menu.mat");
            panel.settingsSurface=Plate("Settings surface",root,Vector2.zero,new Vector2(1570,650));
            panel.settingsSurface.Paint(new Color(.035f,.038f,.04f,.94f),new Color(.015f,.017f,.02f,.94f),new Color(.23f,.25f,.26f,.6f),1);
            panel.dialogSurface=Plate("Confirmation surface",root,new Vector2(0,10),new Vector2(1460,720));
            panel.dialogSurface.Paint(new Color(.055f,.057f,.06f,.97f),new Color(.018f,.02f,.022f,.97f),theme.orange,2.5f);
            panel.logo=Image("Terra Drive logo",root,Vector2.zero,new Vector2(1080,470),Color.white);panel.logo.sprite=theme.stackedLogo;panel.logo.preserveAspect=true;
            panel.rule=Image("Orange header rule",root,new Vector2(0,350),new Vector2(1510,3),theme.orange);
            panel.eyebrow=Text("Eyebrow",root,Vector2.zero,new Vector2(1,1),20,false);panel.eyebrow.gameObject.SetActive(false);
            panel.heading=Text("Heading",root,new Vector2(0,420),new Vector2(1500,110),72,true);
            var headingEdge=panel.heading.gameObject.AddComponent<Outline>();headingEdge.effectColor=new Color(0,0,0,.9f);headingEdge.effectDistance=new Vector2(1.5f,-1.5f);
            panel.introduction=Text("Introduction",root,new Vector2(0,295),new Vector2(1400,70),31,false);
            panel.introduction.alignment=TextAnchor.MiddleCenter;
            var infoShadow=panel.introduction.gameObject.AddComponent<Shadow>();infoShadow.effectColor=new Color(0,0,0,.8f);infoShadow.effectDistance=new Vector2(1.5f,-1.5f);
            panel.emblem=Symbol("Finish flags",root,new Vector2(0,270),new Vector2(150,145),MenuIcon.Flags);panel.emblem.color=theme.orange;
            panel.loadingTrack=Image("Loading track",root,new Vector2(0,-180),new Vector2(1100,9),theme.graphiteLight);
            panel.loadingValue=Image("Loading progress",root,new Vector2(0,-180),new Vector2(1100,9),theme.orange);
            panel.loadingValue.type=UnityEngine.UI.Image.Type.Filled;panel.loadingValue.fillMethod=UnityEngine.UI.Image.FillMethod.Horizontal;
            panel.buttonsRoot=Rect("Buttons",root,Vector2.zero,new Vector2(1600,1000));
            panel.rows=new MenuPanel.Row[8];
            for(int i=0;i<8;i++)
            {
                var plate=Plate("Menu item "+(i+1),panel.buttonsRoot,new Vector2(0,200-i*130),new Vector2(1060,118));
                var button=plate.gameObject.AddComponent<Button>();button.targetGraphic=plate;button.transition=Selectable.Transition.None;
                var r=plate.rectTransform;
                var track=Image("Slider track",r,new Vector2(-75,-31),new Vector2(690,10),new Color(.26f,.27f,.28f));
                var progress=Image("Slider value",r,new Vector2(-75,-31),new Vector2(690,10),theme.orangeLight);progress.type=UnityEngine.UI.Image.Type.Filled;progress.fillMethod=UnityEngine.UI.Image.FillMethod.Horizontal;
                var knob=Image("Slider handle",r,new Vector2(-75,-31),new Vector2(23,23),theme.white);knob.sprite=theme.sliderKnob;
                var row=new MenuPanel.Row {transform=r,button=button,background=plate,track=track,progress=progress,knob=knob,
                    icon=Symbol("Action icon",r,new Vector2(-425,0),new Vector2(66,66),MenuIcon.None),
                    lockIcon=Symbol("Lock",r,new Vector2(650,0),new Vector2(76,85),MenuIcon.Lock),
                    title=Text("Title",r,new Vector2(65,0),new Vector2(900,88),51,true),
                    caption=Text("Description",r,new Vector2(0,-35),new Vector2(1100,58),29,false),
                    value=Text("State",r,new Vector2(535,0),new Vector2(300,60),29,false),
                    number=Text("Route number",r,new Vector2(-597,0),new Vector2(230,154),122,true),
                    separator=Image("Title separator",r,new Vector2(120,0),new Vector2(1060,2),new Color(.53f,.54f,.55f,.5f))};
                row.number.alignment=TextAnchor.MiddleCenter;row.value.alignment=TextAnchor.MiddleRight;
                panel.rows[i]=row;
            }
            panel.footer=Text("Help",root,new Vector2(0,-430),new Vector2(1420,50),21,false);panel.footer.color=theme.muted;panel.footer.alignment=TextAnchor.MiddleCenter;
            panel.backLabel=Text("Back prompt",root,new Vector2(-565,-482),new Vector2(430,58),28,false);
            panel.backButton=panel.backLabel.gameObject.AddComponent<Button>();panel.backButton.transition=Selectable.Transition.None;
            panel.submitLabel=Text("Confirm prompt",root,new Vector2(515,-482),new Vector2(520,58),28,false);panel.submitLabel.alignment=TextAnchor.MiddleRight;
            panel.Show("TERRA DRIVE","","",new[]{new MenuOption{title="НАЧАТЬ ИГРУ",icon=MenuIcon.Play},new MenuOption{title="НАСТРОЙКИ",icon=MenuIcon.Gear},new MenuOption{title="ВЫХОД",icon=MenuIcon.Power}},"",layout:MenuLayout.Main);
            panel.Hide();
        }
        private static RectTransform Rect(string name,RectTransform parent,Vector2 p,Vector2 size)
        {
            var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();r.SetParent(parent,false);r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;r.anchoredPosition=p;r.sizeDelta=size;return r;
        }
        private static Image Image(string name,RectTransform parent,Vector2 p,Vector2 size,Color color)
        {var r=Rect(name,parent,p,size);var image=r.gameObject.AddComponent<Image>();image.sprite=theme.solidSprite;image.color=color;image.raycastTarget=false;return image;}
        private static MenuPlate Plate(string name,RectTransform parent,Vector2 p,Vector2 size)
        {var r=Rect(name,parent,p,size);var graphic=r.gameObject.AddComponent<MenuPlate>();graphic.raycastTarget=false;return graphic;}
        private static MenuSymbol Symbol(string name,RectTransform parent,Vector2 p,Vector2 size,MenuIcon icon)
        {var r=Rect(name,parent,p,size);var g=r.gameObject.AddComponent<MenuSymbol>();g.icon=icon;g.color=theme.white;g.raycastTarget=false;return g;}
        private static Text Text(string name,RectTransform parent,Vector2 p,Vector2 size,int pointSize,bool display)
        {
            var r=Rect(name,parent,p,size);var text=r.gameObject.AddComponent<Text>();text.font=display?theme.displayFont:theme.bodyFont;
            text.fontSize=pointSize;text.color=theme.white;text.alignment=TextAnchor.MiddleLeft;text.horizontalOverflow=HorizontalWrapMode.Wrap;text.verticalOverflow=display?VerticalWrapMode.Overflow:VerticalWrapMode.Truncate;text.raycastTarget=false;return text;
        }
        [MenuItem("Tools/Terra Drive/Game/Rebuild menu visuals")]
        public static void Rebuild()
        {
            if(EditorApplication.isPlaying)throw new System.InvalidOperationException("Stop Play Mode before rebuilding UI.");
            BuildPrefab();
            foreach(var flow in Object.FindObjectsByType<GameFlow>(FindObjectsSortMode.None))
            {
                Undo.RegisterFullObjectHierarchyUndo(flow.panel.gameObject,"Refresh Terra Drive menu visuals");
                PrefabUtility.RevertPrefabInstance(flow.panel.gameObject,InteractionMode.AutomatedAction);
                flow.panel.ConfigureScene(flow.mainMenu,flow.view.desktopCamera.transform);
                if(flow.mainMenu)flow.ShowMain();else flow.panel.Hide();
                EditorSceneManager.MarkSceneDirty(flow.gameObject.scene);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
