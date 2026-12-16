using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace CharacterStudio
{
    internal sealed class AccessoryRuntime
    {
        public string Name;
        public Transform Transform;
        public Vector3 Position, Scale;
        public bool Active, PreviewMoved;
        public Quaternion BeforePreview;
    }

    internal sealed class CharacterSettings
    {
        public bool AutoFit = true;
        public float GlassesLift;
        public float Brightness = 1f, HeadsetLift, GlassesDepth;
        public bool AutoLift = true;
        public float FitScale = 1, HandFollow = 1, HeadTrim = 1;
        public Vector3 FitOffset, HeadOffset;
        public float Scale = 1;
        public Vector3 PositionOffset, RotationOffset, LeftHand, RightHand;
        public readonly System.Collections.Generic.Dictionary<string, AccessorySettings> Accessories = new System.Collections.Generic.Dictionary<string, AccessorySettings>(StringComparer.OrdinalIgnoreCase);
    }
    internal sealed class AccessorySettings
    {
        public bool Hidden;
        public float Scale = 1;
        public Vector3 Offset;
    }

    public sealed partial class CharacterStudioPlugin
    {
        private bool _showConfig;
        private bool _showModelPicker;
        private bool _showConfiguration;
        private string _selectedVrmPath;
        private CharacterSettings _activeSettings = new CharacterSettings();
        private AccessoryRuntime[] _accessories = Array.Empty<AccessoryRuntime>();
        private Transform _leftHand, _rightHand;
        private Vector3 _leftHandRest, _rightHandRest;
        private GUIStyle _panelStyle, _titleStyle, _sectionStyle, _buttonStyle, _labelStyle, _visibleButtonStyle, _hiddenButtonStyle;
        private Vector2 _configScroll;
        private Vector2 _modelListScroll;
        private bool _iniDirty;
        private int _activeTab;
        private GUIStyle _scrollbarStyle, _scrollViewStyle, _cardStyle;
        private string _uiMessage;
        private string _queuedAnimationTrigger;
        private readonly Dictionary<string,string> _numberInputs = new Dictionary<string,string>();
        private Rect _windowRect;
        private bool _windowInitialized;
        private GUIStyle _muted, _track, _knob;
        private GUIStyle _closeStyle, _compactModelStyle;

        private void UpdateConfigUi()
        {
            RestorePreviewAccessories();
            if (Input.GetKeyDown(_toggleUiKey.Value)) _showConfig = !_showConfig;
            if (Input.GetKeyDown(_toggleModelKey.Value)) ToggleModel();
        }

        private void OnGUI()
        {
            if (!_showConfig) return;
            if(!_windowInitialized)
            {
                _windowRect=new Rect(24,40,520,Mathf.Min(Screen.height-80,760));
                _windowInitialized=true;
            }
            var previousSkin = GUI.skin;
            try
            {
                InitStyles();
                GUI.skin = _studioSkin;
                _windowRect=GUI.Window(26041,_windowRect,DrawConfigWindow,GUIContent.none,_panelStyle);
            }
            finally { GUI.skin = previousSkin; }
            _windowRect.x=Mathf.Clamp(_windowRect.x,0,Mathf.Max(0,Screen.width-_windowRect.width));
            _windowRect.y=Mathf.Clamp(_windowRect.y,0,Mathf.Max(0,Screen.height-50));
        }

        private void DrawConfigWindow(int windowId)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("CHARACTER STUDIO", _titleStyle);
            GUILayout.Label("v" + Info.Metadata.Version, _muted, GUILayout.Height(32));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", _closeStyle, GUILayout.Width(40), GUILayout.Height(34))) _showConfig=false;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Load last avatar at startup", _muted, GUILayout.Height(32));
            if (GUILayout.Button(_autoLoad.Value ? "ON" : "OFF", _autoLoad.Value ? _visibleButtonStyle : _hiddenButtonStyle, GUILayout.Width(95)))
            {
                _autoLoad.Value = !_autoLoad.Value;
                _startupPath = null;
            }
            GUILayout.EndHorizontal();
            string dir = Path.Combine(Paths.PluginPath, "CustomCharacters");
            Directory.CreateDirectory(dir);
            var modelFiles = Directory.GetFiles(dir, "*.vrm").OrderBy(Path.GetFileName).ToArray();
            GUILayout.Space(8);
            if (!string.IsNullOrEmpty(_selectedVrmPath))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("MODEL: " + Path.GetFileName(_selectedVrmPath), _labelStyle);
                if (GUILayout.Button(_showConfiguration ? "Hide settings" : "Configure", _buttonStyle, GUILayout.Width(120)))
                    _showConfiguration = !_showConfiguration;
                if (GUILayout.Button(_showModelPicker ? "Close list" : "Change", _buttonStyle, GUILayout.Width(90)))
                {
                    _showModelPicker = !_showModelPicker;
                    if (_showModelPicker) _showConfiguration = false;
                }
                GUILayout.EndHorizontal();
            }
            if (string.IsNullOrEmpty(_selectedVrmPath) || _showModelPicker)
            {
                GUILayout.BeginVertical(_cardStyle, GUILayout.ExpandWidth(true));
                GUILayout.Label(modelFiles.Length == 0 ? "Put VRM files in CustomCharacters." : "CHOOSE A MODEL", _sectionStyle);
                if (modelFiles.Length > 0)
                {
                    float listHeight = Mathf.Min(180f, Mathf.Max(72f, modelFiles.Length * 38f));
                    _modelListScroll = GUILayout.BeginScrollView(_modelListScroll, false, true,
                        GUIStyle.none, _scrollbarStyle, _scrollViewStyle, GUILayout.Height(listHeight));
                    foreach (var file in modelFiles)
                    {
                        string fileName = Path.GetFileName(file);
                        string label = file == _selectedVrmPath ? "[Selected] " + fileName : fileName;
                        if (GUILayout.Button(label, _buttonStyle, GUILayout.Height(34)))
                        {
                            _startupPath = null;
                            if (_model || _loading) RestoreModel();
                            _selectedVrmPath = file;
                            _activeSettings = ReadSettings(file);
                            SaveSettingsIfMissing();
                            _showModelPicker = false;
                            _showConfiguration = false;
                            _configScroll = Vector2.zero;
                        }
                    }
                    GUILayout.EndScrollView();
                }
                GUILayout.EndVertical();
            }
            if (!string.IsNullOrEmpty(_selectedVrmPath) && _showConfiguration)
            {
                var card = GUILayoutUtility.GetRect(1, 96, GUILayout.ExpandWidth(true));
                GUI.Box(card, GUIContent.none, _cardStyle);
                float textWidth = card.width - (_portrait ? 112 : 32);
                GUI.Label(new Rect(card.x+16,card.y+6,textWidth,30),"SELECTED MODEL",_sectionStyle);
                GUI.Label(new Rect(card.x+16,card.y+36,textWidth,26),Path.GetFileName(_selectedVrmPath),_compactModelStyle);
                GUI.Label(new Rect(card.x+16,card.y+62,textWidth,24),_model ? "Loaded in game" : "Ready to load",_muted);
                if (_portrait)
                {
                    var photo = new Rect(card.xMax-84,card.center.y-36,72,72);
                    GUI.DrawTexture(photo,_portrait,ScaleMode.ScaleAndCrop,true,0,Color.white,0,14);
                }
                GUILayout.Space(6);
                GUILayout.BeginVertical();
                if (GUILayout.Button("MODEL & HANDS", _buttonStyle, GUILayout.Height(36))) _activeTab=0;
                if (GUILayout.Button("ACCESSORIES  ·  "+_accessories.Length, _buttonStyle, GUILayout.Height(36))) _activeTab=1;
                if (GUILayout.Button("ANIMATIONS", _buttonStyle, GUILayout.Height(36))) _activeTab=2;
                GUILayout.EndVertical();
                GUILayout.BeginVertical(_cardStyle, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                _configScroll = GUILayout.BeginScrollView(_configScroll, false, true, GUIStyle.none, _scrollbarStyle, _scrollViewStyle);
                if (_activeTab == 0)
                {
                GUILayout.Label("MODEL FIT", _sectionStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(_activeSettings.AutoFit ? "AUTO FIT   ON" : "AUTO FIT   OFF",
                    _activeSettings.AutoFit ? _visibleButtonStyle : _hiddenButtonStyle, GUILayout.Height(36)))
                    Change(ref _activeSettings.AutoFit, !_activeSettings.AutoFit);
                if (GUILayout.Button("Reset fit only", _buttonStyle, GUILayout.Height(36)))
                {
                    ResetFit();
                    SaveCurrentSettings();
                }
                GUILayout.EndHorizontal();
                if (_activeSettings.AutoFit)
                {
                    if (_alignment != null)
                        GUILayout.Label($"Anchor: {(_alignment.UseEyes ? "Eyes" : "Head")}    Body: {_alignment.Scale * _activeSettings.FitScale:F3}x    Head: {_alignment.HeadFactor:F2}x relative", _labelStyle);
                    Change(ref _activeSettings.FitScale, SliderAndInput("Scale trim", _activeSettings.FitScale, .5f, 3f, .01f));
                    Change(ref _activeSettings.HeadTrim, SliderAndInput("Head size", _activeSettings.HeadTrim, .7f, 2f, .01f));
                    Change(ref _activeSettings.HeadOffset, VectorSlider("Head position (m)", _activeSettings.HeadOffset, .05f));
                    Change(ref _activeSettings.FitOffset, VectorSlider("Whole model offset (m)", _activeSettings.FitOffset, .15f));
                    Change(ref _activeSettings.HandFollow, SliderAndInput("Hand follow", _activeSettings.HandFollow, 0f, 1f, .01f));
                }
                else
                {
                Change(ref _activeSettings.Scale, SliderAndInput("Model scale", _activeSettings.Scale, .5f, 3f, .01f));
                Change(ref _activeSettings.PositionOffset, VectorSlider("Position (m)", _activeSettings.PositionOffset, .5f));
                }
                Change(ref _activeSettings.Brightness, SliderAndInput("Brightness", _activeSettings.Brightness, .2f, 1.5f, .01f));
                Change(ref _activeSettings.RotationOffset, VectorSlider("Rotation (°)", _activeSettings.RotationOffset, 180f));
                GUILayout.Label("HAND FIT", _sectionStyle);
                Change(ref _activeSettings.LeftHand, VectorSlider("Left hand (m)", _activeSettings.LeftHand, .08f));
                Change(ref _activeSettings.RightHand, VectorSlider("Right hand (m)", _activeSettings.RightHand, .08f));
                }
                else if (_activeTab == 1 && _accessories.Length == 0) GUILayout.Label("Load the model in RoomScene to detect accessories.", _labelStyle);
                else if (_activeTab == 1)
                {
                if (GUILayout.Button(_activeSettings.AutoLift ? "AUTO LIFT   ON" : "AUTO LIFT   OFF",
                    _activeSettings.AutoLift ? _visibleButtonStyle : _hiddenButtonStyle, GUILayout.Height(36)))
                    Change(ref _activeSettings.AutoLift, !_activeSettings.AutoLift);
                if (_activeSettings.AutoLift && _alignment != null)
                    GUILayout.Label($"Auto (mm)    Glasses {_glassesAuto*1000:F1}    Headset {_headsetAuto*1000:F1}", _muted);
                Change(ref _activeSettings.GlassesLift, SliderAndInput("Glasses lift (m)", _activeSettings.GlassesLift, -.03f, .03f, .001f));
                Change(ref _activeSettings.GlassesDepth, SliderAndInput("Glasses depth (m)", _activeSettings.GlassesDepth, -.05f, .05f, .001f));
                Change(ref _activeSettings.HeadsetLift, SliderAndInput("Headset lift (m)", _activeSettings.HeadsetLift, -.1f, .1f, .001f));
                foreach (var accessory in _accessories)
                {
                    var divider = GUILayoutUtility.GetRect(1, 17, GUILayout.ExpandWidth(true));
                    if (Event.current.type == EventType.Repaint)
                        GUI.DrawTexture(new Rect(divider.x + 4, Mathf.Round(divider.center.y), Mathf.Max(0, divider.width - 8), 1),
                            Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(.26f,.33f,.43f), 0, 0);
                    var setting = GetSetting(accessory.Name);
                    GUILayout.BeginVertical();
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(accessory.Name, _sectionStyle);
                    if (GUILayout.Button(setting.Hidden ? "HIDDEN" : "VISIBLE", setting.Hidden ? _hiddenButtonStyle : _visibleButtonStyle, GUILayout.Width(100)))
                        Change(ref setting.Hidden, !setting.Hidden);
                    GUILayout.EndHorizontal();
                    Change(ref setting.Scale, SliderAndInput("Scale", setting.Scale, .5f, 3f, .01f));
                    Change(ref setting.Offset, VectorSlider("Accessory offset (m)", setting.Offset, .15f));
                    GUILayout.EndVertical();
                }
                }
                else if (_activeTab == 2) DrawAnimationControls();
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
            }
            GUILayout.BeginHorizontal();
            GUI.enabled = !_loading && !string.IsNullOrEmpty(_selectedVrmPath);
            if (GUILayout.Button(_model ? "Loaded" : "Load", _buttonStyle) && !_model) ToggleModel();
            GUI.enabled = _model;
            if (GUILayout.Button("Revert", _buttonStyle)) RestoreModel();
            GUI.enabled = !_loading && !string.IsNullOrEmpty(_selectedVrmPath);
            if (GUILayout.Button("Save", _buttonStyle)) SaveCurrentSettings();
            if (GUILayout.Button("Reset", _buttonStyle)) ResetSettings();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label((_iniDirty ? "Saving changes…" : "Profile saved beside the VRM") + "     |     F8 to close", _muted);
            GUI.DragWindow(new Rect(0,0,_windowRect.width,48));
        }

        private GUISkin _studioSkin;
        private readonly List<Texture2D> _styleTextures = new List<Texture2D>();
        private void ReleaseStyles()
        {
            foreach (var texture in _styleTextures) if (texture) Destroy(texture);
            _styleTextures.Clear();
            if (_studioSkin) Destroy(_studioSkin);
            _studioSkin = null;
            _panelStyle = null;
        }

        private void InitStyles()
        {
            if (_studioSkin && _panelStyle != null && _panelStyle.normal.background &&
                _cardStyle?.normal.background && !_styleTextures.Exists(texture => !texture)) return;
            ReleaseStyles();
            _studioSkin = Instantiate(GUI.skin);
            _studioSkin.hideFlags = HideFlags.HideAndDontSave;
            GUI.skin = _studioSkin;
            Texture2D panel = Rounded(new Color(.055f,.07f,.11f,.98f),38);
            Texture2D button = Rounded(new Color(.14f,.29f,.45f,1),10,32);
            Texture2D buttonHover = Rounded(new Color(.22f,.43f,.64f,1),10,32);
            _panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = panel }, border=new RectOffset(38,38,38,38), padding = new RectOffset(18,18,16,14) };
            _titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 23, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
            _muted = new GUIStyle(GUI.skin.label) { fontSize=14, alignment=TextAnchor.MiddleLeft, normal={textColor=new Color(.64f,.70f,.79f)} };
            _track = new GUIStyle { fixedHeight=22, padding=new RectOffset(0,0,3,3) };
            _knob = new GUIStyle { fixedHeight=16, fixedWidth=16 };
            _compactModelStyle = new GUIStyle(_titleStyle) { fontSize=17, wordWrap=true };
            _closeStyle = new GUIStyle(_buttonStyle) { fontSize=20, fontStyle=FontStyle.Bold, alignment=TextAnchor.MiddleCenter };
            _sectionStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, normal = { textColor = new Color(.35f,.78f,1) }, padding = new RectOffset(0,0,10,3) };
            _labelStyle = new GUIStyle(GUI.skin.label) { fontSize=14, normal = { textColor = new Color(.86f,.89f,.94f) }, wordWrap = true };
            _buttonStyle = new GUIStyle(GUI.skin.button) { fontSize=14, normal = { background = button, textColor = Color.white }, hover = { background = buttonHover, textColor = Color.white }, active = { background = buttonHover, textColor=Color.white }, focused={background=buttonHover,textColor=Color.white}, border=new RectOffset(10,10,10,10), padding = new RectOffset(10,10,7,7) };
            _visibleButtonStyle = new GUIStyle(_buttonStyle) { normal={background=Rounded(new Color(.10f,.42f,.31f,1),8,32)}, hover={background=Rounded(new Color(.14f,.58f,.39f,1),8,32)} };
            _hiddenButtonStyle = new GUIStyle(_buttonStyle) { normal={background=Rounded(new Color(.52f,.20f,.24f,1),8,32)}, hover={background=Rounded(new Color(.69f,.27f,.30f,1),8,32)} };
            Texture2D scrollTrack=Rounded(new Color(.07f,.09f,.13f,1),5,24);
            Texture2D scrollThumb=Rounded(new Color(.22f,.48f,.68f,1),5,24);
            GUI.skin.verticalScrollbarThumb.normal.background=scrollThumb;
            GUI.skin.verticalScrollbarThumb.hover.background=Rounded(new Color(.3f,.62f,.83f,1),5,24);
            GUI.skin.verticalScrollbarThumb.border=new RectOffset(5,5,5,5);
            _scrollbarStyle = new GUIStyle(GUI.skin.verticalScrollbar) { fixedWidth=6, normal={background=scrollTrack}, border=new RectOffset(5,5,5,5), padding = new RectOffset(0,0,2,2) };
            _scrollViewStyle = new GUIStyle(GUIStyle.none);
            _cardStyle = new GUIStyle(GUI.skin.box) { normal={background=Rounded(new Color(.10f,.13f,.19f,1),30)}, border=new RectOffset(30,30,30,30), padding=new RectOffset(12,12,8,8), margin=new RectOffset(0,0,5,5) };
        }
        private Texture2D Rounded(Color c,int r,int n=128)
        {
            const int samples=4; var t=new Texture2D(n,n,TextureFormat.RGBA32,false);
            t.hideFlags = HideFlags.HideAndDontSave;
            _styleTextures.Add(t);
            for(int y=0;y<n;y++) for(int x=0;x<n;x++)
            { float alpha=0; for(int sy=0;sy<samples;sy++) for(int sx=0;sx<samples;sx++)
                { float px=x+(sx+.5f)/samples,py=y+(sy+.5f)/samples; float cx=px<r?r:px>=n-r?n-r:px,cy=py<r?r:py>=n-r?n-r:py; if((px-cx)*(px-cx)+(py-cy)*(py-cy)<=r*r) alpha+=1f/(samples*samples); }
              var pixel=c; pixel.a*=alpha; t.SetPixel(x,y,pixel); }
            t.Apply(); t.wrapMode=TextureWrapMode.Clamp; return t;
        }
        private float StudioSlider(float value, float min, float max)
        {
            var area = GUILayoutUtility.GetRect(40f, 22f, GUILayout.ExpandWidth(true));
            value = GUI.HorizontalSlider(area, value, min, max, _track, _knob);
            if (Event.current.type == EventType.Repaint)
            {
                float width = Mathf.Max(0, area.width - 16);
                float filled = width * Mathf.InverseLerp(min, max, value);
                float x = area.x + 8, y = area.center.y;
                var accent = new Color(.27f,.76f,.98f);
                void Paint(Rect rect, Color color, float radius) =>
                    GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, radius);
                Paint(new Rect(x,y-2.5f,width,5), new Color(.21f,.27f,.36f), 2.5f);
                if (filled > 0) Paint(new Rect(x,y-2.5f,filled,5), accent, 2.5f);
                Paint(new Rect(x+filled-8,y-8,16,16), accent, 8);
                Paint(new Rect(x+filled-5,y-5,10,10), area.Contains(Event.current.mousePosition) ? Color.white : new Color(.83f,.95f,1), 5);
            }
            return value;
        }

        private float SliderAndInput(string label, float value, float min, float max, float step)
        {
            GUILayout.BeginHorizontal(); GUILayout.Label(label, _labelStyle, GUILayout.Width(130));
            value = StudioSlider(value, min, max);
            value=NumberInput(label,value,min,max,step);
            GUILayout.EndHorizontal(); return value;
        }
        private Vector3 VectorSlider(string label, Vector3 v, float range)
        {
            GUILayout.Label(label, _labelStyle);
            GUILayout.BeginHorizontal();
            v.x = AxisSlider(label+"X",v.x,range); v.y = AxisSlider(label+"Y",v.y,range); v.z = AxisSlider(label+"Z",v.z,range);
            GUILayout.EndHorizontal(); return v;
        }
        private float AxisSlider(string axis,float value,float range)
        {
            GUILayout.BeginVertical(GUILayout.Width(134)); GUILayout.Label(axis.Substring(axis.Length-1),_labelStyle);
            value=StudioSlider(value,-range,range);
            value=NumberInput(axis,value,-range,range,.001f);
            GUILayout.EndVertical(); return value;
        }
        private float NumberInput(string key,float value,float min,float max,float step)
        {
            if(!_numberInputs.TryGetValue(key,out var text) || GUI.GetNameOfFocusedControl()!=key)
                text=value.ToString("F3",CultureInfo.InvariantCulture);
            GUI.SetNextControlName(key);
            string edited=GUILayout.TextField(text,GUILayout.Width(66));
            _numberInputs[key]=edited;
            if(float.TryParse(edited,NumberStyles.Float,CultureInfo.InvariantCulture,out var parsed))
            {
                value=Mathf.Clamp(Mathf.Round(parsed/step)*step,min,max);
                _numberInputs[key]=value.ToString("F3",CultureInfo.InvariantCulture);
            }
            return value;
        }
        private void Change(ref float oldValue,float newValue) { if (Math.Abs(oldValue-newValue)>.0001f) { oldValue=newValue; MarkDirty(); } }
        private void Change(ref Vector3 oldValue,Vector3 newValue) { if ((oldValue-newValue).sqrMagnitude>.0000001f) { oldValue=newValue; MarkDirty(); } }
        private void Change(ref bool oldValue,bool newValue) { if (oldValue!=newValue) { oldValue=newValue; MarkDirty(); } }
        private void MarkDirty() { _iniDirty=true; SaveCurrentSettings(); }
        private void SaveCurrentSettings()
        {
            if (string.IsNullOrEmpty(_selectedVrmPath)) return;
            WriteSettings(_selectedVrmPath,_activeSettings); _iniDirty=false;
        }
        private void SaveSettingsIfMissing()
        {
            if (!string.IsNullOrEmpty(_selectedVrmPath) && !File.Exists(ConfigPath(_selectedVrmPath))) SaveCurrentSettings();
        }
        private void ResetFit()
        {
            _activeSettings.HeadTrim=1; _activeSettings.HeadOffset=Vector3.zero;
            _activeSettings.FitScale=1; _activeSettings.HandFollow=1; _activeSettings.FitOffset=Vector3.zero;
            _activeSettings.Scale=1; _activeSettings.PositionOffset=Vector3.zero; _activeSettings.RotationOffset=Vector3.zero;
            _activeSettings.LeftHand=Vector3.zero; _activeSettings.RightHand=Vector3.zero;
            _numberInputs.Clear();
            GUI.FocusControl(null);
        }
        private void ResetSettings()
        {
            ResetFit();
            _activeSettings.Brightness=1f; _activeSettings.HeadsetLift=0f;
            _activeSettings.GlassesLift=0f; _activeSettings.GlassesDepth=0f;
            foreach(var a in _activeSettings.Accessories.Values) { a.Hidden=false; a.Scale=1; a.Offset=Vector3.zero; }
            SaveCurrentSettings();
        }
        private void DrawAnimationControls()
        {
            var animator = _source;
            if (!animator)
            {
                var scene=UnityEngine.SceneManagement.SceneManager.GetSceneByName("RoomScene");
                if(scene.isLoaded)
                    animator=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<Animator>(true))
                        .FirstOrDefault(a=>a && a.isHuman && a.GetComponents<Component>().Any(c=>c && c.GetType().FullName=="Bulbul.HeroineService"));
            }
            GUILayout.Label("ANIMATIONS FROM THE GAME CONTROLLER",_sectionStyle);
            if(!animator) { GUILayout.Label("Enter RoomScene first.",_labelStyle); return; }
            if (_model && DrawClipBrowser()) return;
            DrawRoomActions(animator);
            if (!GUILayout.Toggle(_showTriggers,"Advanced / raw triggers")) { _showTriggers=false; return; }
            _showTriggers=true;
            GUILayout.Label("Raw triggers require a matching state.", _muted);
            foreach(var parameter in animator.parameters.Where(p=>p.type==AnimatorControllerParameterType.Trigger))
            {
                string label=parameter.name.Replace('_',' ').Replace("  "," ");
                if(GUILayout.Button(label,_buttonStyle,GUILayout.Height(32)))
                {
                    _queuedAnimationTrigger=parameter.name;
                    _uiMessage="Queued "+parameter.name;
                }
            }
            if(!string.IsNullOrEmpty(_uiMessage)) GUILayout.Label(_uiMessage,_labelStyle);
        }
        private void ProcessQueuedAnimation()
        {
            if (_roomRequest != null) ProcessRoomAction();
            if(string.IsNullOrEmpty(_queuedAnimationTrigger)) return;
            var animator=_source;
            if(!animator)
            {
                var scene=UnityEngine.SceneManagement.SceneManager.GetSceneByName("RoomScene");
                if(scene.isLoaded) animator=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<Animator>(true))
                    .FirstOrDefault(a=>a && a.isHuman && a.GetComponents<Component>().Any(c=>c && c.GetType().FullName=="Bulbul.HeroineService"));
            }
            if(animator)
            {
                string trigger=_queuedAnimationTrigger;
                animator.ResetTrigger(trigger);
                animator.SetTrigger(trigger);
                _log.LogInfo("Requested heroine Animator trigger: "+trigger);
            }
            _queuedAnimationTrigger=null;
        }

        private float Row(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(110));
            value = StudioSlider(value, min, max); GUILayout.Label(value.ToString("F2"), GUILayout.Width(45));
            GUILayout.EndHorizontal(); return value;
        }
        private static Vector3 VectorField(string label, Vector3 v)
        {
            GUILayout.Label(label); GUILayout.BeginHorizontal();
            v.x = FloatField("X", v.x); v.y = FloatField("Y", v.y); v.z = FloatField("Z", v.z);
            GUILayout.EndHorizontal(); return v;
        }
        private static float FloatField(string label, float value)
        {
            GUILayout.BeginVertical(); GUILayout.Label(label);
            string s = GUILayout.TextField(value.ToString("F2"), GUILayout.Width(70));
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) value = n;
            GUILayout.EndVertical(); return value;
        }
        private static string ConfigPath(string model) => Path.Combine(Path.GetDirectoryName(model), Path.GetFileNameWithoutExtension(model) + "-config.ini");
        private static CharacterSettings ReadSettings(string model)
        {
            var c = new CharacterSettings();
            if (!File.Exists(ConfigPath(model))) return c;
            foreach (var line in File.ReadAllLines(ConfigPath(model)))
            {
                var p = line.Split(new[] { '=' }, 2); if (p.Length != 2) continue;
                if (p[0] == "Scale") float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out c.Scale);
                if (p[0] == "Position") c.PositionOffset = ParseVector(p[1]);
                if (p[0] == "AutoFit" && bool.TryParse(p[1], out var autoFit)) c.AutoFit = autoFit;
                if (p[0] == "AutoLift" && bool.TryParse(p[1], out var autoLift)) c.AutoLift = autoLift;
                if (p[0] == "HeadOffset") c.HeadOffset = Vector3.ClampMagnitude(ParseVector(p[1]), .087f);
                if (p[0] == "Brightness" && float.TryParse(p[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var brightness))
                    c.Brightness=Mathf.Clamp(brightness,.2f,1.5f);
                if (p[0] == "HeadsetLift" && float.TryParse(p[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var headset))
                    c.HeadsetLift=Mathf.Clamp(headset,-.1f,.1f);
                if (p[0] == "GlassesLift" && float.TryParse(p[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var lift))
                    c.GlassesLift=Mathf.Clamp(lift,-.03f,.03f);
                if (p[0] == "GlassesDepth" && float.TryParse(p[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var depth))
                    c.GlassesDepth=Mathf.Clamp(depth,-.05f,.05f);
                if (p[0] == "FitOffset") c.FitOffset = ParseVector(p[1]);
                if (p[0] == "HeadTrim" && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var headTrim))
                    c.HeadTrim = Mathf.Clamp(headTrim, .7f, 2f);
                if (p[0] == "FitScale" && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var fitScale))
                    c.FitScale = Mathf.Clamp(fitScale, .5f, 3f);
                if (p[0] == "HandFollow" && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var follow))
                    c.HandFollow = Mathf.Clamp01(follow);
                if (p[0] == "Rotation") c.RotationOffset = ParseVector(p[1]);
                if (p[0] == "LeftHand") c.LeftHand = ParseVector(p[1]);
                if (p[0] == "RightHand") c.RightHand = ParseVector(p[1]);
                if (p[0].StartsWith("Accessory.", StringComparison.OrdinalIgnoreCase))
                {
                    var fields=p[0].Split('.'); if(fields.Length==3)
                    {
                        var a=GetSetting(c,fields[1]);
                        if(fields[2]=="Hidden") bool.TryParse(p[1],out a.Hidden);
                        if(fields[2]=="Scale") float.TryParse(p[1],NumberStyles.Float,CultureInfo.InvariantCulture,out a.Scale);
                        if(fields[2]=="Offset") a.Offset=ParseVector(p[1]);
                    }
                }
            }
            if (c.Scale <= 0) c.Scale = 1; return c;
        }
        private static Vector3 ParseVector(string s)
        {
            var p = s.Split(','); float x=0,y=0,z=0;
            if (p.Length > 0) float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x);
            if (p.Length > 1) float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
            if (p.Length > 2) float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
            return new Vector3(x,y,z);
        }
        private static void WriteSettings(string model, CharacterSettings c) => File.WriteAllLines(ConfigPath(model), new[] {
            "Scale="+c.Scale.ToString("R",CultureInfo.InvariantCulture), "Position="+Format(c.PositionOffset),
            "Brightness="+c.Brightness.ToString("R",CultureInfo.InvariantCulture),
            "HeadsetLift="+c.HeadsetLift.ToString("R",CultureInfo.InvariantCulture),
            "Rotation="+Format(c.RotationOffset),
            "LeftHand="+Format(c.LeftHand), "RightHand="+Format(c.RightHand),
            "AutoFit="+c.AutoFit, "FitOffset="+Format(c.FitOffset),
            "AutoLift="+c.AutoLift,
            "GlassesDepth="+c.GlassesDepth.ToString("R",CultureInfo.InvariantCulture),
            "FitScale="+c.FitScale.ToString("R",CultureInfo.InvariantCulture),
            "HandFollow="+c.HandFollow.ToString("R",CultureInfo.InvariantCulture),
            "HeadTrim="+c.HeadTrim.ToString("R",CultureInfo.InvariantCulture),
            "HeadOffset="+Format(c.HeadOffset), "GlassesLift="+c.GlassesLift.ToString("R",CultureInfo.InvariantCulture), "ProfileVersion=9" }
            .Concat(c.Accessories.SelectMany(p=>new[]{"Accessory."+p.Key+".Hidden="+p.Value.Hidden,"Accessory."+p.Key+".Scale="+p.Value.Scale.ToString("R",CultureInfo.InvariantCulture),"Accessory."+p.Key+".Offset="+Format(p.Value.Offset)})).ToArray());
        private static string Format(Vector3 v) => v.x.ToString("R",CultureInfo.InvariantCulture)+","+v.y.ToString("R",CultureInfo.InvariantCulture)+","+v.z.ToString("R",CultureInfo.InvariantCulture);
        private AccessorySettings GetSetting(string name) => GetSetting(_activeSettings,name);
        private static AccessorySettings GetSetting(CharacterSettings s,string name)
        { if(!s.Accessories.TryGetValue(name,out var a)) s.Accessories[name]=a=new AccessorySettings(); return a; }

        private static AccessoryRuntime[] FindGameAccessories(Transform root)
        {
            bool Matches(Transform t) => t.name.IndexOf("headphone",StringComparison.OrdinalIgnoreCase)>=0 ||
                t.name.IndexOf("headset",StringComparison.OrdinalIgnoreCase)>=0 ||
                t.name.IndexOf("glass",StringComparison.OrdinalIgnoreCase)>=0 ||
                t.name.IndexOf("lens",StringComparison.OrdinalIgnoreCase)>=0 ||
                t.name.IndexOf("flame",StringComparison.OrdinalIgnoreCase)>=0;
            var matches=root.GetComponentsInChildren<Transform>(true).Where(Matches)
                .Where(t=>t.GetComponent<Renderer>() || t.GetComponentInChildren<Renderer>(true)).ToArray();
            // A parent accessory often contains child objects named Lens/Flame. Keep one
            // control at the topmost matching object so one physical item is not listed repeatedly.
            return matches.Where(t=>!matches.Any(other=>other!=t && t.IsChildOf(other)))
                .Select(t=>new AccessoryRuntime { Name=t.name, Transform=t, Position=t.localPosition,
                    Scale=t.localScale, Active=t.gameObject.activeSelf }).ToArray();
        }

        private float _glassesAuto, _headsetAuto;
        private void ApplyAccessorySettings()
        {
            if (!_source || _accessories.Length == 0) return;
            var head = _source.GetBoneTransform(HumanBodyBones.Head);
            var neck = _source.GetBoneTransform(HumanBodyBones.Neck);
            var up = head && neck ? (head.position-neck.position).normalized : _source.transform.up;
            bool auto = _activeSettings.AutoLift && _alignment != null;
            _glassesAuto = auto ? _alignment.AccessoryLift(false,up,_activeSettings.AutoFit) : 0f;
            _headsetAuto = auto ? _alignment.AccessoryLift(true,up,_activeSettings.AutoFit) : 0f;
            var forward = head ? head.forward : _source.transform.forward;
            foreach (var a in _accessories) if (a.Transform)
            {
                var setting=GetSetting(a.Name);
                a.Transform.gameObject.SetActive(a.Active && !setting.Hidden);
                a.Transform.localPosition = a.Position + setting.Offset;
                bool headset = a.Name.IndexOf("headphone",StringComparison.OrdinalIgnoreCase)>=0 || a.Name.IndexOf("headset",StringComparison.OrdinalIgnoreCase)>=0;
                a.Transform.position += up * (headset ? _headsetAuto + _activeSettings.HeadsetLift
                    : _glassesAuto + _activeSettings.GlassesLift) +
                    (!headset ? forward * _activeSettings.GlassesDepth : Vector3.zero);
                a.Transform.localScale = a.Scale * setting.Scale;
            }
        }
        private void RestoreAccessories()
        {
            foreach (var a in _accessories) if (a.Transform)
            { a.Transform.gameObject.SetActive(a.Active); a.Transform.localPosition=a.Position; a.Transform.localScale=a.Scale; }
        }
        private void ApplyHandOffsets()
        {
            // Apply after each transferred pose so the animation is preserved.
            if (_leftHand) _leftHand.localPosition += _activeSettings.LeftHand;
            if (_rightHand) _rightHand.localPosition += _activeSettings.RightHand;
        }
        private void ApplyArmOffsets() => ApplyHandOffsets();
        private static CharacterSettings LoadCharacterSettings(string path) => ReadSettings(path);
    }
}
