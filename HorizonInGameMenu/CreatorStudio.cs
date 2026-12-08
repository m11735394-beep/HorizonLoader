using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using UnityEngine;

namespace HorizonInGameMenu;

public sealed partial class HorizonOverlayBehaviour
{
    private bool _creatorVerified;
    private bool _creatorTestMode;
    private bool _creatorFreecam;
    private bool _creatorHideHud;
    private float _creatorFlightSpeed=8f;
    private float _creatorFov=70f;
    private float _creatorTargetTimeScale=1f;
    private float _creatorBaseFixedDeltaTime=0.02f;
    private float _creatorTimeOfDay=12f;
    private float _creatorAppliedTimeOfDay=float.NaN;
    private float _creatorConfigRefreshAt;
    private readonly Dictionary<Canvas,bool> _creatorCanvasStates=new();
    private readonly List<Behaviour> _creatorPlayerControlStates=new();
    private Transform? _creatorCameraOriginalParent;
    private Vector3 _creatorCameraOriginalLocalPosition;
    private Quaternion _creatorCameraOriginalLocalRotation;
    private Vector3 _creatorCameraOriginalPosition;
    private Quaternion _creatorCameraOriginalRotation;
    private Camera? _creatorCamera;
    private Light? _creatorSun;
    private Quaternion _creatorOriginalSunRotation;
    private float _creatorOriginalSunIntensity;
    private Color _creatorOriginalSunColor=Color.white;
    private bool _creatorSunSnapshotTaken;
    private Transform? _creatorPlayer;
    private Transform? _creatorVehicle;
    private Vector3 _creatorCheckpointPlayerPosition;
    private Quaternion _creatorCheckpointPlayerRotation;
    private Vector3 _creatorCheckpointVehiclePosition;
    private Quaternion _creatorCheckpointVehicleRotation;
    private bool _creatorCheckpointSaved;
    private bool _creatorHudStateCaptured;
    private GUIStyle? _creatorSectionStyle;

    private static readonly string CreatorConfigPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HorizonLoader","config.json");

    [DataContract]
    private sealed class CreatorConfigSnapshot
    {
        [DataMember(Name="IsCreatorVerified")] public bool IsCreatorVerified{get;set;}
        [DataMember(Name="CreatorTestMode")] public bool CreatorTestMode{get;set;}
    }

    private void InitializeCreatorStudio()
    {
        LoadCreatorConfiguration();
        _creatorCamera=Camera.main;
        _creatorBaseFixedDeltaTime=Mathf.Max(Time.fixedDeltaTime,0.0001f);
        if(_creatorVerified||_creatorTestMode)_tab=OverlayTab.CreatorStudio;
        EnsureCreatorStyles();
    }

    private void LoadCreatorConfiguration()
    {
        try
        {
            if(!File.Exists(CreatorConfigPath))return;
            using var stream=new FileStream(CreatorConfigPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
            if(new DataContractJsonSerializer(typeof(CreatorConfigSnapshot)).ReadObject(stream) is CreatorConfigSnapshot cfg)
            {
                _creatorVerified=cfg.IsCreatorVerified;
                _creatorTestMode=_creatorTestMode||cfg.CreatorTestMode;
            }
        }
        catch{}
    }

    private void EnsureCreatorStyles()
    {
        if(_creatorSectionStyle!=null)return;
        _creatorSectionStyle=new GUIStyle(_titleStyle){fontSize=17,fontStyle=FontStyle.Bold};
    }

    private bool IsCreatorStudioAvailable=>_creatorVerified||_creatorTestMode;

    private void UpdateCreatorStudioRuntime()
    {
        if(Time.unscaledTime>=_creatorConfigRefreshAt)
        {
            _creatorConfigRefreshAt=Time.unscaledTime+2f;
            LoadCreatorConfiguration();
        }
        if(!IsCreatorStudioAvailable)return;
        if(Input.GetKeyDown(KeyCode.F8))ToggleCreatorFreecam();
        if(Input.GetKeyDown(KeyCode.F9))ToggleCreatorHideHud();
        if(_creatorFreecam)UpdateCreatorFreecam();
        UpdateCreatorTimeScale();
    }

    private void DrawCreatorStudio(float width,float height)
    {
        EnsureStyles();EnsureCreatorStyles();
        if(!IsCreatorStudioAvailable)
        {
            GUILayout.Label("Creator Studio доступна у тестовому режимі. Увімкни його в Налаштуваннях лаунчера.",_mutedStyle!);
            if(GUILayout.Button("Увімкнути тестовий режим",_accentButtonStyle,GUILayout.Height(36f)))_creatorTestMode=true;
            return;
        }

        GUILayout.BeginVertical(GUILayout.Width(width-8f));
        GUILayout.Label("Creator Studio",_titleStyle!);
        GUILayout.Label(_creatorVerified?"★ Creator підтверджено • кінематографічні інструменти активні.":"Базовий тестовий режим • F8 Freecam • F9 Photo Mode.",_mutedStyle!);
        GUILayout.Space(8f);

        GUILayout.BeginHorizontal(_cardStyle!,GUILayout.MinHeight(45f));
        GUILayout.Label("FREECAM / DRONE MODE",_creatorSectionStyle!,GUILayout.ExpandWidth(true));
        var fc=GUILayout.Toggle(_creatorFreecam,"F8",_buttonStyle,GUILayout.Width(70f));if(fc!=_creatorFreecam)ToggleCreatorFreecam();
        GUILayout.EndHorizontal();
        GUILayout.Label("WASD — політ • Space — вгору • Left Ctrl — вниз • Shift — прискорення • миша — огляд.",_mutedStyle!);

        GUILayout.BeginHorizontal(_cardStyle!,GUILayout.MinHeight(70f));GUILayout.BeginVertical();
        GUILayout.Label("Швидкість польоту камери: "+_creatorFlightSpeed.ToString("0.0")+"x",_bodyStyle!);
        _creatorFlightSpeed=GUILayout.HorizontalSlider(_creatorFlightSpeed,1f,40f);
        GUILayout.EndVertical();GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal(_cardStyle!,GUILayout.MinHeight(70f));GUILayout.BeginVertical();
        GUILayout.Label("Кут огляду FOV: "+_creatorFov.ToString("0")+"°",_bodyStyle!);
        var fov=GUILayout.HorizontalSlider(_creatorFov,30f,110f);
        if(Mathf.Abs(fov-_creatorFov)>0.01f){_creatorFov=fov;if(_creatorCamera!=null)_creatorCamera.fieldOfView=fov;}
        GUILayout.EndVertical();GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal(_cardStyle!,GUILayout.MinHeight(45f));
        GUILayout.Label("HIDE HUD / PHOTO MODE",_creatorSectionStyle!,GUILayout.ExpandWidth(true));
        var hh=GUILayout.Toggle(_creatorHideHud,"F9",_buttonStyle,GUILayout.Width(70f));if(hh!=_creatorHideHud)ToggleCreatorHideHud();
        GUILayout.EndHorizontal();
        GUILayout.Label("Прибирає знайдені HUD/Crosshair/Hint/Notification Canvas та сповіщення Horizon.",_mutedStyle!);

        GUILayout.Space(10f);GUILayout.Label("DIRECTOR CONTROLS",_creatorSectionStyle!);
        GUILayout.BeginHorizontal();
        DrawCreatorTimeScaleButton("1.0x (Звичайний)",1f);DrawCreatorTimeScaleButton("0.5x",0.5f);DrawCreatorTimeScaleButton("0.25x",0.25f);
        GUILayout.EndHorizontal();
        GUILayout.Label("Time.timeScale і Time.fixedDeltaTime змінюються разом для стабільнішої фізики.",_mutedStyle!);

        GUILayout.Space(8f);GUILayout.Label("TIME OF DAY",_creatorSectionStyle!);GUILayout.BeginHorizontal();
        DrawCreatorTimeButton("Ранок",8f);DrawCreatorTimeButton("День",12f);DrawCreatorTimeButton("Захід сонця",19f);DrawCreatorTimeButton("Ніч",0f);
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);GUILayout.Label("SCENE CHECKPOINT",_creatorSectionStyle!);GUILayout.BeginHorizontal();
        if(GUILayout.Button("Зберегти позицію",_buttonStyle,GUILayout.Height(34f)))SaveCreatorCheckpoint();
        if(GUILayout.Button("Повернути в точку",_accentButtonStyle,GUILayout.Height(34f)))RestoreCreatorCheckpoint();
        GUILayout.EndHorizontal();
        GUILayout.Label(_creatorCheckpointSaved?"Точка збережена: гравець і найближче авто можуть бути повернуті.":"Збережи позицію перед трюком або дублівкою.",_mutedStyle!);

        GUILayout.Space(12f);GUILayout.BeginHorizontal(_cardStyle!,GUILayout.MinHeight(60f));
        GUILayout.Label("Стан: "+(_creatorFreecam?"Freecam ON":"Freecam OFF")+" • "+(_creatorHideHud?"HUD hidden":"HUD visible")+" • TimeScale "+Time.timeScale.ToString("0.00"),_bodyStyle,GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private void DrawCreatorTimeScaleButton(string title,float value)
    {
        var selected=Mathf.Abs(_creatorTargetTimeScale-value)<0.001f;
        if(GUILayout.Button(selected?title+" ✓":title,selected?_tabSelectedStyle:_buttonStyle,GUILayout.Height(34f)))_creatorTargetTimeScale=value;
    }

    private void DrawCreatorTimeButton(string title,float hour)
    {
        var selected=Mathf.Abs(_creatorTimeOfDay-hour)<0.01f;
        if(GUILayout.Button(selected?title+" ✓":title,selected?_tabSelectedStyle:_buttonStyle,GUILayout.Height(34f))){_creatorTimeOfDay=hour;ApplyCreatorTimeOfDay(hour);}
    }

    private void ToggleCreatorFreecam()
    {
        _creatorFreecam=!_creatorFreecam;
        try
        {
            _creatorCamera??=Camera.main;
            if(_creatorCamera==null)return;
            if(_creatorFreecam)
            {
                _creatorCameraOriginalParent=_creatorCamera.transform.parent;
                _creatorCameraOriginalLocalPosition=_creatorCamera.transform.localPosition;
                _creatorCameraOriginalLocalRotation=_creatorCamera.transform.localRotation;
                _creatorCameraOriginalPosition=_creatorCamera.transform.position;
                _creatorCameraOriginalRotation=_creatorCamera.transform.rotation;
                DisableCreatorPlayerControls();
                _creatorCamera.transform.SetParent(null,true);
                _creatorCamera.fieldOfView=Mathf.Clamp(_creatorFov,30f,110f);
                Cursor.visible=false;Cursor.lockState=CursorLockMode.Locked;
                if(_isOpen)SetOverlayVisible(false);
            }
            else
            {
                RestoreCreatorPlayerControls();RestoreCreatorCamera();Cursor.visible=true;Cursor.lockState=CursorLockMode.None;
            }
        }
        catch(Exception ex){_logger?.LogWarning("Creator Studio Freecam failed: "+ex.Message);_creatorFreecam=false;RestoreCreatorPlayerControls();RestoreCreatorCamera();}
    }

    private void UpdateCreatorFreecam()
    {
        _creatorCamera??=Camera.main;if(_creatorCamera==null)return;
        var dir=_creatorCamera.transform.forward;var right=_creatorCamera.transform.right;var move=Vector3.zero;
        if(Input.GetKey(KeyCode.W))move+=dir;if(Input.GetKey(KeyCode.S))move-=dir;if(Input.GetKey(KeyCode.D))move+=right;if(Input.GetKey(KeyCode.A))move-=right;
        if(Input.GetKey(KeyCode.Space))move+=Vector3.up;if(Input.GetKey(KeyCode.LeftControl))move-=Vector3.up;
        var mul=Input.GetKey(KeyCode.LeftShift)?3f:1f;
        if(move.sqrMagnitude>0.001f)_creatorCamera.transform.position+=move.normalized*_creatorFlightSpeed*mul*Time.unscaledDeltaTime;
        var mx=Input.GetAxis("Mouse X");var my=Input.GetAxis("Mouse Y");var e=_creatorCamera.transform.rotation.eulerAngles;
        var pitch=NormalizeCreatorAngle(e.x);var yaw=e.y+mx*3f;pitch=Mathf.Clamp(pitch-my*3f,-89f,89f);
        _creatorCamera.transform.rotation=Quaternion.Euler(pitch,yaw,0f);
        _creatorCamera.fieldOfView=Mathf.Lerp(_creatorCamera.fieldOfView,_creatorFov,1f-Mathf.Exp(-Time.unscaledDeltaTime*8f));
    }

    private static float NormalizeCreatorAngle(float a){while(a>180f)a-=360f;while(a<-180f)a+=360f;return a;}

    private void DisableCreatorPlayerControls()
    {
        _creatorPlayer=FindCreatorPlayer();_creatorPlayerControlStates.Clear();if(_creatorPlayer==null)return;
        foreach(var b in _creatorPlayer.GetComponentsInChildren<Behaviour>(true))
        {
            var n=b.GetType().Name;
            if((n.IndexOf("fpscontroller",StringComparison.OrdinalIgnoreCase)>=0||n.IndexOf("playercontroller",StringComparison.OrdinalIgnoreCase)>=0||n.IndexOf("charactercontroller",StringComparison.OrdinalIgnoreCase)>=0)&&b.enabled){b.enabled=false;_creatorPlayerControlStates.Add(b);}
        }
    }

    private void RestoreCreatorPlayerControls(){foreach(var b in _creatorPlayerControlStates){try{if(b!=null)b.enabled=true;}catch{}}_creatorPlayerControlStates.Clear();}

    private static Transform? FindCreatorPlayer()
    {
        foreach(var t in UnityEngine.Object.FindObjectsOfType<Transform>())
        {
            var n=t.name??string.Empty;
            if(n.IndexOf("fpscontroller",StringComparison.OrdinalIgnoreCase)>=0||string.Equals(n,"Player",StringComparison.OrdinalIgnoreCase)||n.IndexOf("player",StringComparison.OrdinalIgnoreCase)>=0)return t;
        }
        return null;
    }

    private void RestoreCreatorCamera()
    {
        if(_creatorCamera==null)return;
        if(_creatorCameraOriginalParent!=null){_creatorCamera.transform.SetParent(_creatorCameraOriginalParent,false);_creatorCamera.transform.localPosition=_creatorCameraOriginalLocalPosition;_creatorCamera.transform.localRotation=_creatorCameraOriginalLocalRotation;}
        else{_creatorCamera.transform.position=_creatorCameraOriginalPosition;_creatorCamera.transform.rotation=_creatorCameraOriginalRotation;}
        _creatorCamera.fieldOfView=_creatorFov;
    }

    private void ToggleCreatorHideHud(){_creatorHideHud=!_creatorHideHud;ApplyCreatorHudVisibility(_creatorHideHud);}

    private void ApplyCreatorHudVisibility(bool hidden)
    {
        if(hidden)
        {
            _creatorCanvasStates.Clear();
            foreach(var c in UnityEngine.Object.FindObjectsOfType<Canvas>())
            {
                try{if(!IsCreatorHudCanvas(c))continue;_creatorCanvasStates[c]=c.enabled;c.enabled=false;}catch{}
            }
            _creatorHudStateCaptured=true;
        }
        else
        {
            foreach(var p in _creatorCanvasStates.ToArray()){try{if(p.Key!=null)p.Key.enabled=p.Value;}catch{}}
            _creatorCanvasStates.Clear();_creatorHudStateCaptured=false;
        }
    }

    private static bool IsCreatorHudCanvas(Canvas c)
    {
        if(c==null)return false;
        var n=(c.gameObject?.name??string.Empty).ToLowerInvariant();if(n.Contains("horizon"))return false;
        return n.Contains("hud")||n.Contains("crosshair")||n.Contains("reticle")||n.Contains("notification")||n.Contains("tooltip")||n.Contains("hint")||n.Contains("interact");
    }

    private void UpdateCreatorTimeScale()
    {
        var target=Mathf.Clamp(_creatorTargetTimeScale,0.25f,1f);
        if(Mathf.Abs(Time.timeScale-target)<0.001f)return;
        Time.timeScale=Mathf.MoveTowards(Time.timeScale,target,Mathf.Max(0.05f,Time.unscaledDeltaTime*2.5f));
        Time.fixedDeltaTime=_creatorBaseFixedDeltaTime*Mathf.Max(Time.timeScale,0.01f);
    }

    private void ApplyCreatorTimeOfDay(float hour)
    {
        if(!_creatorSunSnapshotTaken)
        {
            _creatorSun=RenderSettings.sun;
            if(_creatorSun==null)_creatorSun=UnityEngine.Object.FindObjectsOfType<Light>().FirstOrDefault(x=>x.type==LightType.Directional);
            if(_creatorSun!=null){_creatorOriginalSunRotation=_creatorSun.transform.rotation;_creatorOriginalSunIntensity=_creatorSun.intensity;_creatorOriginalSunColor=_creatorSun.color;_creatorSunSnapshotTaken=true;}
        }
        if(_creatorSun==null)return;
        var h=Mathf.Repeat(hour,24f);
        var altitude=Mathf.Sin((h-6f)/12f*Mathf.PI)*60f;
        _creatorSun.transform.rotation=Quaternion.Euler(Mathf.Clamp(altitude,-20f,70f),h*15f-90f,0f);
        if(h<5f||h>=21f){_creatorSun.intensity=Mathf.Max(0.05f,_creatorOriginalSunIntensity*0.08f);_creatorSun.color=Color.Lerp(_creatorOriginalSunColor,new Color(0.35f,0.40f,0.60f),0.7f);}
        else if(h<9f||h>=18f){_creatorSun.intensity=_creatorOriginalSunIntensity*0.75f;_creatorSun.color=Color.Lerp(_creatorOriginalSunColor,new Color(1f,0.75f,0.52f),0.28f);}
        else{_creatorSun.intensity=_creatorOriginalSunIntensity;_creatorSun.color=_creatorOriginalSunColor;}
        _creatorAppliedTimeOfDay=h;
    }

    private void SaveCreatorCheckpoint()
    {
        _creatorPlayer??=FindCreatorPlayer();_creatorVehicle=FindNearestCreatorVehicle(_creatorPlayer);
        if(_creatorPlayer==null){_logger?.LogWarning("Creator Studio: player transform not found.");return;}
        _creatorCheckpointPlayerPosition=_creatorPlayer.position;_creatorCheckpointPlayerRotation=_creatorPlayer.rotation;
        if(_creatorVehicle!=null){_creatorCheckpointVehiclePosition=_creatorVehicle.position;_creatorCheckpointVehicleRotation=_creatorVehicle.rotation;}
        _creatorCheckpointSaved=true;
    }

    private void RestoreCreatorCheckpoint()
    {
        if(!_creatorCheckpointSaved)return;_creatorPlayer??=FindCreatorPlayer();
        if(_creatorPlayer!=null){_creatorPlayer.SetPositionAndRotation(_creatorCheckpointPlayerPosition,_creatorCheckpointPlayerRotation);ZeroCreatorRigidbody(_creatorPlayer);}
        if(_creatorVehicle!=null){_creatorVehicle.SetPositionAndRotation(_creatorCheckpointVehiclePosition,_creatorCheckpointVehicleRotation);ZeroCreatorRigidbody(_creatorVehicle);}
    }

    private static Transform? FindNearestCreatorVehicle(Transform? player)
    {
        if(player==null)return null;Transform? best=null;var bestDistance=float.MaxValue;
        foreach(var t in UnityEngine.Object.FindObjectsOfType<Transform>())
        {
            var n=(t.name??string.Empty).ToLowerInvariant();
            if(!(n.Contains("car")||n.Contains("vehicle")||n.Contains("truck")||n.Contains("van")||n.Contains("sedan")))continue;
            if(t.IsChildOf(player))continue;
            var d=Vector3.Distance(player.position,t.position);if(d<bestDistance&&d<=40f){best=t;bestDistance=d;}
        }
        return best;
    }

    private static void ZeroCreatorRigidbody(Transform t){try{var r=t.GetComponent<Rigidbody>();if(r!=null){r.velocity=Vector3.zero;r.angularVelocity=Vector3.zero;}}catch{}}

    private void ResetCreatorStudioRuntimeState()
    {
        try
        {
            _creatorFreecam=false;RestoreCreatorPlayerControls();RestoreCreatorCamera();if(_creatorHideHud)ApplyCreatorHudVisibility(false);
            Time.timeScale=1f;Time.fixedDeltaTime=_creatorBaseFixedDeltaTime;
            if(_creatorSunSnapshotTaken&&_creatorSun!=null){_creatorSun.transform.rotation=_creatorOriginalSunRotation;_creatorSun.intensity=_creatorOriginalSunIntensity;_creatorSun.color=_creatorOriginalSunColor;}
            _creatorSunSnapshotTaken=false;_creatorAppliedTimeOfDay=float.NaN;
        }catch{}
    }
}
