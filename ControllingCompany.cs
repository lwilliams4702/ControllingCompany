using System;
using System.Collections.Generic;
using System.Linq;

using BepInEx;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using HDLight = UnityEngine.Rendering.HighDefinition.HDAdditionalLightData;
using P = GameNetcodeStuff.PlayerControllerB;

namespace ControllingCompany {


[BepInDependency("SpectateEnemy",BepInDependency.DependencyFlags.SoftDependency)]
[BepInPlugin("controllingcompany.hunters","ControllingCompany","0.1.20")]
public sealed partial class Hunters : BaseUnityPlugin {
    enum Role { Bracken, Spider, Coil, Masked, Nutcracker, Thumper, Hawk, Flea }
    static readonly Type[] types = { typeof(FlowermanAI),typeof(SandSpiderAI),typeof(SpringManAI),
        typeof(MaskedPlayerEnemy),typeof(NutcrackerEnemyAI),typeof(CrawlerAI),typeof(BaboonBirdAI),typeof(CentipedeAI) };
    const string Channel="ControllingCompany.live.0119.";
    readonly System.Random dice=new System.Random();
    readonly HashSet<ulong> rolled=new HashSet<ulong>();
    static double Chance(int earlier,double elapsed){
        return earlier==0 ? .8 : .8*(1-Math.Max(0,Math.Min(1,elapsed)));
    }
    static void DeathRecorded(){
        if(instance && Net && Net.IsHost && GameOn) instance.RecordDeaths();
    }
    void RecordDeaths(){
        foreach(var q in Round.allPlayerScripts){
            if(!q || !q.isPlayerDead || q.disconnectedMidGame || !Net.ConnectedClients.ContainsKey(q.actualClientId)) continue;
            var id=q.actualClientId;
            if(!rolled.Add(id)) continue;
            var chance=Chance(rolled.Count-1,TimeOfDay.Instance?TimeOfDay.Instance.normalizedTimeOfDay:1);
            var roll=dice.NextDouble();
            if(roll<chance) waiting[id]=Now;
            else spent.Add(id);
            Logger.LogInfo($"Death #{rolled.Count} client {id} chance {chance:P2} roll {roll:P2} {(roll<chance?"eligible":"spectating")}");
        }
    }
    const string InputName=Channel+"input", StateName=Channel+"state", HitName=Channel+"hit";
    const int Attack=1, Special=2, Sprint=4, Duck=8, Jump=16, Reload=32, Moving=64, Watched=128, Loading=256, Door=1024, Dash=2048, Rest=4096, Charge=8192, OpenDoor=16384, CloseDoor=32768;
    struct InputFrame : INetworkSerializeByMemcpy {
        public float x,z,yaw,pitch;
        public int flags;
        public ulong body;
    }
    struct Frame : INetworkSerializeByMemcpy {
        public ulong owner,body;
        public Vector3 pos;
        public float yaw,hp,stamina,timer;
        public int flags,ammo,eventNo,sound;
    }
    struct Hit : INetworkSerializeByMemcpy { public int amount,reason; public ulong id; }
    class Pawn {
        public float corpseSince,lastStrike;
        public int misses;
        public EnemyAI ai;
        public EnemyType originalType,personalType;
        public P player;
        public Role role;
        public Frame f;
        public InputFrame input;
        public float lastInput,nextAttack,nextAction,reloadUntil,speed,vertical,offset,nextNoise,lastFrame,nextDoor,nextStep,nextHurt,dashEnd,dashReady,coilRun;
        public bool outside,ceiling,tired,crossing;
        public Vector3 linkStart,linkEnd;
        public float linkTime;
        public Vector3 ground,lastDir,dashDir;
        public bool wasCooling, crouched;
        public float jumpAt;
        public Animator pose;
        public readonly List<(Transform source,Transform target)> bones=new List<(Transform,Transform)>();
        public CapsuleCollider bodyCapsule;
        public Vector3 standingCenter;
        public float standingHeight;
        public int heard;
        public void Sound(int kind) { f.sound=kind; f.eventNo++; }
    }
    static readonly Dictionary<ulong,Pawn> pawns=new Dictionary<ulong,Pawn>();
    readonly Dictionary<ulong,float> waiting=new Dictionary<ulong,float>(), ready=new Dictionary<ulong,float>();
    readonly HashSet<ulong> spent=new HashSet<ulong>();
    static NetworkManager Net=>NetworkManager.Singleton;
    static StartOfRound Round=>StartOfRound.Instance;
    static P Me=>GameNetworkManager.Instance?.localPlayerController;
    static float Now=>Time.time;
    static int Walls=>Round.collidersAndRoomMaskAndDefault;
    static bool Alive(P p)=>p && p.isPlayerControlled && !p.isPlayerDead && !p.disconnectedMidGame;
    static bool GameOn=>
        (Round && Round.shipHasLanded && !Round.shipIsLeaving && !Round.inShipPhase && Round.allPlayerScripts.Any(Alive));
    static bool Controlled(EnemyAI e)=>e && pawns.Values.Any(p=>p.ai==e);
    static bool Attached(EnemyAI e)=>e is CentipedeAI c && c.clingingToPlayer;
    static bool Infecting(EnemyAI e)=>e is MaskedPlayerEnemy m && m.inSpecialAnimation && m.inSpecialAnimationWithPlayer;
    static void FinishInfection(MaskedPlayerEnemy __instance,bool __0){
        if(__0 && Net && Net.IsHost && Controlled(__instance) && __instance.inSpecialAnimationWithPlayer)
            infectedIds.Add(__instance.inSpecialAnimationWithPlayer.actualClientId);
    }
    static bool Manual(EnemyAI e)=>Controlled(e) && !e.isEnemyDead && !Attached(e);
    static bool AllowTick(EnemyAI __instance)=>!Manual(__instance);
    static void SetupHealth(Pawn p){
        var ai=p.ai;
        bool mortal=p.role!=Role.Coil;
        if(ai.enemyType.canDie!=mortal){
            // EnemyType is shared with wild enemies. Never change that asset.
            p.originalType=ai.enemyType;
            p.personalType=Instantiate(p.originalType);
            p.personalType.name=p.originalType.name;
            p.personalType.canDie=mortal;
            p.personalType.destroyOnDeath=false;
            ai.enemyType=p.personalType;
        }
    }
    static void ExposeNutcracker(NutcrackerEnemyAI __instance,out bool __state){
        __state=__instance.isInspecting;
        if(Controlled(__instance)) __instance.isInspecting=true;
    }
    static void RestoreNutcracker(NutcrackerEnemyAI __instance,bool __state){
        if(Controlled(__instance)) __instance.isInspecting=__state;
    }
    static bool AllowContact(EnemyAICollisionDetect __instance)=>!Controlled(__instance.mainScript);
    static bool AllowDoor(Collider __0)=>!__0.TryGetComponent<EnemyAICollisionDetect>(out var d) || !Controlled(d.mainScript);

    static bool AllowCycle()=>Local()==null;
    static Pawn Local()=>Me && Me.isPlayerDead && pawns.TryGetValue(Me.actualClientId,out var p) && p.ai && !p.ai.isEnemyDead ? p:null;
    [HarmonyPatch]
    static class GameHooks {
        [HarmonyPrefix, HarmonyPatch(typeof(FlowermanAI),nameof(FlowermanAI.Update))]
        static bool FlowermanAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(FlowermanAI),nameof(FlowermanAI.DoAIInterval))]
        static bool FlowermanAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(SandSpiderAI),nameof(SandSpiderAI.Update))]
        static bool SandSpiderAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(SandSpiderAI),nameof(SandSpiderAI.DoAIInterval))]
        static bool SandSpiderAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(SandSpiderAI),nameof(SandSpiderAI.LateUpdate))]
        static bool SandSpiderAI_LateUpdate(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(SpringManAI),nameof(SpringManAI.Update))]
        static bool SpringManAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(SpringManAI),nameof(SpringManAI.DoAIInterval))]
        static bool SpringManAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(MaskedPlayerEnemy),nameof(MaskedPlayerEnemy.Update))]
        static bool MaskedPlayerEnemy_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(MaskedPlayerEnemy),nameof(MaskedPlayerEnemy.DoAIInterval))]
        static bool MaskedPlayerEnemy_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(NutcrackerEnemyAI),nameof(NutcrackerEnemyAI.Update))]
        static bool NutcrackerEnemyAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(NutcrackerEnemyAI),nameof(NutcrackerEnemyAI.DoAIInterval))]
        static bool NutcrackerEnemyAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(CrawlerAI),nameof(CrawlerAI.Update))]
        static bool CrawlerAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(CrawlerAI),nameof(CrawlerAI.DoAIInterval))]
        static bool CrawlerAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(BaboonBirdAI),nameof(BaboonBirdAI.Update))]
        static bool BaboonBirdAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(BaboonBirdAI),nameof(BaboonBirdAI.DoAIInterval))]
        static bool BaboonBirdAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(CentipedeAI),nameof(CentipedeAI.Update))]
        static bool CentipedeAI_Update(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(CentipedeAI),nameof(CentipedeAI.DoAIInterval))]
        static bool CentipedeAI_DoAIInterval(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(CentipedeAI),nameof(CentipedeAI.LateUpdate))]
        static bool CentipedeAI_LateUpdate(EnemyAI __instance)=>AllowTick(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(NutcrackerEnemyAI),nameof(NutcrackerEnemyAI.HitEnemy))]
        static void BeforeHit(NutcrackerEnemyAI __instance,out bool __state)=>ExposeNutcracker(__instance,out __state);
        [HarmonyPostfix, HarmonyPatch(typeof(NutcrackerEnemyAI),nameof(NutcrackerEnemyAI.HitEnemy))]
        static void AfterHit(NutcrackerEnemyAI __instance,bool __state)=>RestoreNutcracker(__instance,__state);
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAICollisionDetect),nameof(EnemyAICollisionDetect.OnTriggerStay))]
        static bool Contact(EnemyAICollisionDetect __instance)=>AllowContact(__instance);
        [HarmonyPrefix, HarmonyPatch(typeof(DoorLock),nameof(DoorLock.OnTriggerStay))]
        static bool Door(Collider __0)=>AllowDoor(__0);
        [HarmonyPrefix, HarmonyPatch(typeof(P),nameof(P.SpectateNextPlayer))]
        static bool Cycle()=>AllowCycle();
        [HarmonyPrefix, HarmonyPatch(typeof(MaskedPlayerEnemy),nameof(MaskedPlayerEnemy.FinishKillAnimation))]
        static void Infect(MaskedPlayerEnemy __instance,bool __0)=>FinishInfection(__instance,__0);
        [HarmonyPostfix, HarmonyPatch(typeof(HUDManager),nameof(HUDManager.Update))]
        static void Hud(HUDManager __instance)=>HudTick(__instance);
        [HarmonyPostfix, HarmonyPatch(typeof(P),nameof(P.LateUpdate))]
        static void Player(P __instance)=>PlayerTick(__instance);
        [HarmonyPostfix, HarmonyPatch(typeof(MenuManager),nameof(MenuManager.Update))]
        static void Menu()=>MenuTick();
        [HarmonyPostfix, HarmonyPatch(typeof(P),nameof(P.KillPlayer))]
        static void Death()=>DeathRecorded();
        [HarmonyPostfix, HarmonyPatch(typeof(P),nameof(P.KillPlayerClientRpc))]
        static void RemoteDeath()=>DeathRecorded();
    }
    void Awake(){
        var h=new Harmony("controllingcompany.hunters");
        h.PatchAll(typeof(GameHooks));
        foreach(var plugin in BepInEx.Bootstrap.Chainloader.PluginInfos.Values){
            if(!plugin.Instance) continue;
            var library=plugin.Instance.GetType().Assembly;
            if(plugin.Metadata.GUID=="SpectateEnemy" && library.GetType("SpectateEnemy.SpectateEnemies") is Type spectator){
                spectatorType=spectator;
                foreach(string action in new[]{"LateUpdate","OnSwapKeyPressed","OnMenuKeyPressed","OnFlashlightKeyPressed",
                    "OnZoomOutPressed","OnZoomInPressed","SpectateNextEnemy","OnGUI","ToggleSpectatingMode","Toggle"})
                    if(AccessTools.DeclaredMethod(spectator,action) is System.Reflection.MethodInfo target)
                        h.Patch(target,prefix:new HarmonyMethod(typeof(Hunters),nameof(AllowCycle)));
            }

        }
        instance=this;



        Logger.LogInfo("ControllingCompany loaded with HUD and menu hooks");
    }
    CustomMessagingManager bus;
    float nextInput,nextState,nextCheck;
    float yaw,pitch;
    int taps;
    ulong current=ulong.MaxValue;
    void Send<T>(string name,ulong id,T data,bool reliable=true) where T:unmanaged,INetworkSerializeByMemcpy {
        using(var w=new FastBufferWriter(128,Allocator.Temp)){
            w.WriteValueSafe(data);
            bus.SendNamedMessage(name,id,w,reliable?NetworkDelivery.ReliableSequenced:NetworkDelivery.UnreliableSequenced);
        }
    }
    void OnInput(ulong id,FastBufferReader reader){
        if(!Net.IsHost || reader.Length-reader.Position<FastBufferWriter.GetWriteSize<InputFrame>()) return;
        reader.ReadValueSafe(out InputFrame i);
        Receive(id,i);
    }
    void Receive(ulong id,InputFrame i){
        if(!(Mathf.Abs(i.x)<=1 && Mathf.Abs(i.z)<=1 && Mathf.Abs(i.pitch)<=80 && Mathf.Abs(i.yaw)<=360)) return;
        ready[id]=Now;
        if(!pawns.TryGetValue(id,out var p) || i.body!=p.f.body) return;
        i.flags=(i.flags&(63|Door|Dash))|(p.input.flags&(Special|Jump|Reload|Attack|Door|Dash));
        p.input=i; p.lastInput=Now;
    }
    void OnState(ulong id,FastBufferReader reader){
        if(id!=NetworkManager.ServerClientId || Net.IsHost || !Round) return;
        reader.ReadValueSafe(out Frame f);
        if(!Net.SpawnManager.SpawnedObjects.TryGetValue(f.body,out var obj)) return;
        if(!pawns.TryGetValue(f.owner,out var p) || p.f.body!=f.body){
            var ai=obj.GetComponent<EnemyAI>();
            if(!ai || !types.Contains(ai.GetType())) return;
            p=new Pawn{ai=ai,role=(Role)Array.IndexOf(types,ai.GetType()),heard=f.eventNo};
            SetupHealth(p);
            pawns[f.owner]=p;
        }
        p.f=f; p.lastFrame=Now;
    }
    void OnHit(ulong id,FastBufferReader reader){
        if(id!=NetworkManager.ServerClientId) return;
        reader.ReadValueSafe(out Hit h); Apply(h);
    }
    static void Apply(Hit h){
        if(!Alive(Me) || Me.actualClientId!=h.id || !GameOn) return;
        if(h.amount<0) Me.KillPlayer(Vector3.zero,true,(CauseOfDeath)h.reason);
        else Me.DamagePlayer(h.amount,true,true,(CauseOfDeath)h.reason);
    }
    static Hunters instance;
    static int tick=-1, cameraFrame=-1;
    static bool loggedLoop,loggedHud,loggedPaint;
    static readonly HashSet<string> errors=new HashSet<string>();
    static void Fault(string phase,Exception ex){
        if(errors.Add(phase+ex.Message)) instance.Logger.LogError(phase+" failed: "+ex);
    }
    static void HudTick(HUDManager __instance){Pump(true); PersonalBadge.Refresh(__instance);}
    static void MenuTick()=>Pump(false);
    static void PlayerTick(P __instance){if(!__instance.IsOwner) return;
        if(__instance.isPlayerDead) CameraTick();
        foreach(var p in pawns.Values){
            if(p.pose && p.crouched && p.ai && !p.ai.isEnemyDead && !Infecting(p.ai)){
                foreach(var pair in p.bones){
                    if(!pair.source || !pair.target) continue;
                    pair.target.localRotation=pair.source.localRotation;
                    pair.target.localPosition=pair.source.localPosition;
                }
            }
            if(p.ai is SandSpiderAI s && s && !s.isEnemyDead && s.meshContainer && s.agent){
                try{
                    s.meshContainer.SetPositionAndRotation(s.transform.position,s.transform.rotation);
                    s.MoveLegsProcedurally();
                }catch(Exception ex){Fault("Spider legs",ex);}
            }
        }}
    internal static void Pump(bool hud){
        if(instance is null) return;
        if(hud && !loggedHud){loggedHud=true;instance.Logger.LogInfo("HUD update active");}
        if(!hud && !loggedLoop){loggedLoop=true;instance.Logger.LogInfo("Menu update active");}
        if(tick==Time.frameCount) return;
        tick=Time.frameCount;
        try{instance.RunFrame();}catch(Exception ex){Fault("Gameplay",ex);}
        Paint();
    }
    internal static void CameraTick(){
        if(instance is null || cameraFrame==Time.frameCount) return;
        cameraFrame=Time.frameCount;
        try{instance.PositionCamera();}catch(Exception ex){Fault("Camera",ex);}
    }
    internal static void Paint(){
        if(instance is null) return;
        if(!loggedPaint){loggedPaint=true;instance.Logger.LogInfo("Canvas callback active");}
        try{instance.RenderOverlay();}catch(Exception ex){Fault("Overlay",ex);}
    }
    void RunFrame(){

        if(!Net || !Net.IsListening || Net.CustomMessagingManager==null){
            bus=null; ResetRound(false); ready.Clear(); return;
        }
        if(bus!=Net.CustomMessagingManager){
            bus=Net.CustomMessagingManager;
            bus.RegisterNamedMessageHandler(InputName,OnInput);
            bus.RegisterNamedMessageHandler(StateName,OnState);
            bus.RegisterNamedMessageHandler(HitName,OnHit);
            bus.RegisterNamedMessageHandler(Channel+"intro",OnIntro);
            bus.RegisterNamedMessageHandler(Channel+"notice",OnNotice);
        }
        if(!Round || !Me || !GameOn){ ResetRound(Net.IsHost); return; }
        ReadControls();
        if(Net.IsHost && pending.Count>0){
            foreach(var entry in pending.ToArray()){
                if(Now<entry.Value.due) continue;
                var id=entry.Key;
                pending.Remove(id);
                var q=Round.allPlayerScripts.FirstOrDefault(x=>x && x.actualClientId==id && x.isPlayerDead && !x.disconnectedMidGame);
                if(!q || !Net.ConnectedClients.ContainsKey(id) || pawns.ContainsKey(id) ||
                    !RoundManager.Instance || !Round.currentLevel || !Round.currentLevel.spawnEnemiesAndScrap ||
                    Net.ConnectedClientsIds.Any(peer=>!ready.TryGetValue(peer,out var stamp) || Now-stamp>4)) continue;
                if(!TrySpawn(q,false,entry.Value.role)) Logger.LogInfo($"No remaining safe spawn for {id}");
            }
        }
        if(Net.IsHost && Now>=nextCheck){nextCheck=Now+.4f; Assign();}
        bool sync=Now>=nextState;
        if(sync) nextState=Now+.05f;
        foreach(var p in pawns.Values.ToArray()){
            // Never despawn combat deaths. SellBodiesFixed hooks vanilla KillEnemyServerRpc and KillEnemy.
            if(!p.ai || !p.ai.IsSpawned || p.ai.isEnemyDead || (Net.IsHost?
                (!p.player || !p.player.isPlayerDead || p.player.disconnectedMidGame || Now-ready[p.f.owner]>4):
                Now-p.lastFrame>3)){
                Remove(p,Net.IsHost && p.ai && !p.ai.isEnemyDead); continue;
            }
            if(!p.ai.agent || p.ai.skinnedMeshRenderers==null) continue;
            p.ai.openDoorSpeedMultiplier=0;
            if(Net.IsHost){
                Simulate(p);
                if(sync) foreach(var id in Net.ConnectedClientsIds)
                    if(id!=Net.LocalClientId && ready.ContainsKey(id)) Send(StateName,id,p.f,false);
            }
            Present(p);
        }
        if(Net.IsHost) try{CheckEggs();}catch(Exception ex){Fault("Private notices",ex);}
    }
    void Remove(Pawn p,bool despawn){
        if(p.ai && Infecting(p.ai)) ((MaskedPlayerEnemy)p.ai).CancelSpecialAnimationWithPlayer();
        if(p.personalType){
            if(p.ai && p.ai.enemyType==p.personalType) p.ai.enemyType=p.originalType;
            Destroy(p.personalType);
        }
        if(p.pose) Destroy(p.pose.gameObject);
        if(p.bodyCapsule) FitMaskedCapsule(p,false);
        if(despawn && p.ai && !p.ai.isEnemyDead && p.ai.IsSpawned){
            if(p.ai is BaboonBirdAI b && b.heldScrap) b.DropHeldItemAndSync(false);
            if(p.ai is NutcrackerEnemyAI n && n.gun && n.gun.IsSpawned) n.gun.NetworkObject.Despawn();
            if(Attached(p.ai)) ((CentipedeAI)p.ai).StopClingingServerRpc(false);
            p.ai.NetworkObject.Despawn();
        }
        if(Me && Me.actualClientId==p.f.owner) ClearVision();
        pawns.Remove(p.f.owner);
        if(Me && Me.actualClientId==p.f.owner && Me.isPlayerDead && GameOn){
            current=ulong.MaxValue; taps=0;
            SpectatorLock(false);
            if(!Alive(Me.spectatedPlayerScript)) Me.spectatedPlayerScript=Round.allPlayerScripts.FirstOrDefault(Alive);
        }
    }
    void ResetRound(bool host){
        ResetEggs();
        if(pawns.Count>0) foreach(var p in pawns.Values.ToArray()) Remove(p,host);
        doors=null;
        pending.Clear();
        if(showing) EndIntro();
        if(Net && Net.IsListening && Round && Round.shipHasLanded && !Round.inShipPhase && !Round.shipIsLeaving && rolled.Count>0) return;
        rolled.Clear();
        spent.Clear(); waiting.Clear(); infectedIds.Clear(); current=ulong.MaxValue; taps=0;
    }
    void ReadControls(){
        var p=Local();
        var i=new InputFrame();
        if(p!=null){
            if(current!=p.f.body){ current=p.f.body; yaw=p.f.yaw; pitch=8; taps=0; }
            var k=Keyboard.current; var m=Mouse.current;
            if(k!=null && m!=null && !Me.isTypingChat && !Me.inSpecialMenu &&
                !(Me.quickMenuManager && Me.quickMenuManager.isMenuOpen) && Application.isFocused){
                var delta=m.delta.ReadValue();
                yaw=Mathf.Repeat(yaw+delta.x*.13f,360);
                pitch=Mathf.Clamp(pitch-delta.y*.13f,-75,75);
                i.x=(k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0);
                i.z=(k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0);
                if(m.leftButton.wasPressedThisFrame) taps|=Attack;
                if(k.eKey.wasPressedThisFrame){
                    bool ability=p.role==Role.Hawk || p.role==Role.Spider || p.role==Role.Flea;
                    taps|=ability && (p.f.flags&(OpenDoor|CloseDoor))==0 ? Special : Door;
                }
                if((p.role==Role.Masked || p.role==Role.Coil) && k.spaceKey.wasPressedThisFrame) taps|=Jump;
                if(k.rKey.wasPressedThisFrame) taps|=Reload;
                if(p.role==Role.Bracken && k.leftShiftKey.wasPressedThisFrame) taps|=Dash;
                if(k.leftShiftKey.isPressed) i.flags|=Sprint;
                if(k.leftCtrlKey.isPressed) i.flags|=Duck;
                if(m.leftButton.isPressed) i.flags|=Attack;
            } else taps=0;
            i.flags|=taps; i.yaw=yaw; i.pitch=pitch; i.body=current;
        }
        if(p!=null && !Net.IsHost) p.input=i;
        if(Now<nextInput && taps==0) return;
        nextInput=Now+(p==null?.65f:.033f); taps=0;
        if(Net.IsHost) Receive(Net.LocalClientId,i);
        else Send(InputName,NetworkManager.ServerClientId,i,(i.flags&(Attack|Special|Reload|Jump|Door|Dash))!=0);
    }

    static bool Ship(Vector3 v){
        var b=Round.shipBounds.bounds; b.Expand(1.2f); return b.Contains(v);
    }
    static bool Clear(Vector3 a,Vector3 b)=>!Physics.Linecast(a,b,Walls,QueryTriggerInteraction.Ignore);
    static bool Inside(Vector3 v)=>v.y < -80;
    static bool Safe(Vector3 v,bool outside)=>Inside(v)!=outside && !Ship(v) && !Ship(v+Vector3.up);
    static bool ValidSpawn(Vector3 v,bool outside)=>Safe(v,outside) &&
        !Round.allPlayerScripts.Any(q=>Alive(q) && Vector3.Distance(q.transform.position,v)<9) &&
        !pawns.Values.Any(q=>Vector3.Distance(q.f.pos,v)<2);
    static IEnumerable<Vector3> Locations(EnemyType type,Role r,bool outside){
        var rm=RoundManager.Instance;
        if(r==Role.Hawk){
            foreach(var nest in UnityEngine.Object.FindObjectsByType<EnemyAINestSpawnObject>(FindObjectsSortMode.None))
                if(nest && nest.isActiveAndEnabled && nest.enemyType==type) yield return nest.transform.position;
        } else if(outside){
            foreach(var node in GameObject.FindGameObjectsWithTag("OutsideAINode")) yield return node.transform.position;
        } else {
            foreach(var vent in rm.allEnemyVents) if(vent && vent.floorNode) yield return vent.floorNode.position;
            foreach(var node in GameObject.FindGameObjectsWithTag("AINode")) yield return node.transform.position;
        }
    }
    void Assign(){
        if(!RoundManager.Instance || !Round.currentLevel || !Round.currentLevel.spawnEnemiesAndScrap) return;
        RecordDeaths();
        foreach(var id in Net.ConnectedClientsIds) if(!ready.TryGetValue(id,out var stamp) || Now-stamp>4) return;
        foreach(var q in Round.allPlayerScripts){
            if(!q || !q.isPlayerDead || q.disconnectedMidGame || !Net.ConnectedClients.ContainsKey(q.actualClientId)) continue;
            var id=q.actualClientId;
            if(spent.Contains(id)) continue;
            if(!waiting.TryGetValue(id,out var since)){ waiting[id]=Now; continue; }
            if(Now-since<5) continue;
            spent.Add(id);
            if(!TrySpawn(q,true)) Logger.LogInfo($"No safe eligible spawn for {id}");
        }
    }
    bool TrySpawn(P q,bool preview=false,Role? reserved=null){
        var level=Round.currentLevel;
        var choices=new List<(Role role,EnemyType type,bool outside)>();
        void Add(IEnumerable<SpawnableEnemyWithRarity> pool,bool outside){
            if(pool==null) return;
            foreach(var entry in pool){
                var t=entry?.enemyType;
                if(!t || entry.rarity<=0 || t.spawningDisabled || !t.enemyPrefab || !t.enemyPrefab.GetComponent<NetworkObject>()) continue;
                var ai=t.enemyPrefab.GetComponent<EnemyAI>();
                if(!ai || ai.enemyType!=t) continue;
                int idx=Array.IndexOf(types,ai.GetType());
                if(idx<0 || choices.Any(c=>c.role==(Role)idx)) continue;
                if(outside!=((Role)idx==Role.Hawk)) continue;
                choices.Add(((Role)idx,t,outside));
            }
        }
        Add(level.Enemies,false); Add(level.OutsideEnemies,true); Add(level.DaytimeEnemies,true);
        var mimic=UnityEngine.Object.FindObjectsByType<MaskedPlayerEnemy>(FindObjectsSortMode.None)
            .FirstOrDefault(m=>m.mimickingPlayer==q && !m.isEnemyDead && !Controlled(m));
        bool infected=mimic || infectedIds.Contains(q.actualClientId);
        foreach(var c in choices.OrderBy(c=>infected && c.role==Role.Masked ? -1f:UnityEngine.Random.value)){
            if(reserved.HasValue && c.role!=reserved.Value) continue;
            IEnumerable<Vector3> locations=Locations(c.type,c.role,c.outside).OrderBy(_=>UnityEngine.Random.value);
            foreach(var origin in locations){
                if(!NavMesh.SamplePosition(origin,out var h,c.role==Role.Hawk?1.5f:3,NavMesh.AllAreas) || !ValidSpawn(h.position,c.outside)) continue;
                if(preview){Prepare(q,c.role);return true;}
                EnemyAI e;
                if(c.role==Role.Masked && mimic && mimic.IsSpawned && mimic.enemyType==c.type){
                    e=mimic;
                    if(!e.IsOwner) e.NetworkObject.ChangeOwnership(Net.LocalClientId);
                    if(e.agent && e.agent.enabled) e.agent.Warp(h.position);
                    e.transform.position=h.position;
                } else {
                    e=Instantiate(c.type.enemyPrefab,h.position,Quaternion.identity).GetComponent<EnemyAI>();
                    e.removedPowerLevel=true;
                    e.GetComponent<NetworkObject>().Spawn(true);
                }
                var id=q.actualClientId;
                var p=new Pawn{role=c.role,ai=e,player=q,outside=c.outside,ground=h.position,
                    nextAttack=Now+1,nextNoise=Now+3,lastInput=Now,
                    f=new Frame{owner=id,body=e.NetworkObjectId,pos=h.position,hp=100,ammo=2,stamina=1}};
                var nativeHP=c.type.enemyPrefab.GetComponent<EnemyAI>().enemyHP;
                if(c.role!=Role.Coil) e.enemyHP=Math.Max(1,nativeHP);
                SetupHealth(p);
                Logger.LogInfo($"Controlled {c.role} spawned with {e.enemyHP} HP (prefab {nativeHP})");
                pawns.Add(id,p);
                foreach(var peer in Net.ConnectedClientsIds)
                    if(peer!=Net.LocalClientId) Send(StateName,peer,p.f);
                Logger.LogInfo($"Assigned {p.role} to {id} on {level.PlanetName}");
                return true;
            }
        }
        return false;
    }
    static readonly HashSet<ulong> infectedIds=new HashSet<ulong>();
    static bool Seen(Vector3 pos){
        foreach(var q in Round.allPlayerScripts){
            if(!Alive(q) || !q.gameplayCamera) continue;
            var t=q.gameplayCamera.transform;
            var d=pos-t.position;
            if(d.sqrMagnitude<3600 && Vector3.Angle(t.forward,d)<52 && Clear(t.position,pos)) return true;
        }
        return false;
    }
    static float Height(Pawn p)=>p.role==Role.Flea?.32f:p.role==Role.Spider?.82f:
        p.role==Role.Masked && (p.f.flags&Duck)!=0?1.05f:1.6f;
    static Vector3 Eye(Pawn p)=>p.f.pos+Vector3.up*Height(p);
    static Vector3 Aim(Pawn p)=>Quaternion.Euler(p.input.pitch,p.f.yaw,0)*Vector3.forward;
    static float Speed(Pawn p,Vector3 dir,float dt){
        switch(p.role){
            case Role.Bracken:return Now<p.dashEnd?16f:8f;
            case Role.Spider:return p.ai.enemyHP<=1?5.04f:p.ai.enemyHP==2?4.58f:4.4f;
            case Role.Coil:return 14.5f;
            case Role.Masked:
                bool low=(p.input.flags&Duck)!=0 && p.jumpAt==0 && p.offset==0;
                if(p.f.stamina>.25f) p.tired=false;
                bool run=!low && !p.tired && (p.input.flags&Sprint)!=0 && dir.sqrMagnitude>0;
                p.f.stamina=Mathf.Clamp01(p.f.stamina+dt*(run?-.2f:.12f));
                if(p.f.stamina<=0) p.tired=true;
                if(low) p.f.flags|=Duck;
                if(run) p.f.flags|=Sprint;
                float walk=Me.movementSpeed>1?Me.movementSpeed:4.6f;
                return walk*(low?.5f:run?2.25f:1);
            case Role.Nutcracker:return 5.5f;
            case Role.Thumper:
                if(dir==Vector3.zero || Vector3.Dot(dir,p.lastDir)<.8f) p.speed=4;
                p.lastDir=dir;
                return Mathf.Min(16,p.speed+4.25f*dt);
            case Role.Hawk:return 9;
            default:return Mathf.Min(5.2f,p.speed+dt*1.5f);
        }
    }
    void Simulate(Pawn p){
        var e=p.ai;
        float dt=Mathf.Min(Time.deltaTime,.08f);
        if(Infecting(e)){
            p.f.flags=0; p.f.pos=p.ground=e.transform.position;
            p.f.yaw=e.transform.eulerAngles.y;
            p.offset=p.vertical=p.jumpAt=0;
            p.input=new InputFrame{yaw=p.f.yaw};
            p.nextAttack=Now+.6f;
            return;
        }
        if(Attached(e)){
            p.f.pos=e.transform.position; p.ground=p.f.pos; p.offset=0; p.vertical=0; p.ceiling=false;
            p.nextAttack=Now+1; p.input.flags=0; return;
        }
        if(Now-p.lastInput>.32f) p.input=new InputFrame{yaw=p.f.yaw};
        if(e.stunNormalizedTimer>=0) e.stunNormalizedTimer-=dt;
        else if(e.postStunInvincibilityTimer>0) e.postStunInvincibilityTimer-=dt;
        bool stun=e.stunNormalizedTimer>0 || e.stunnedIndefinitely>0 || e.inSpecialAnimation;
        if(stun) p.input=new InputFrame{yaw=p.f.yaw};
        p.f.flags=0;
        bool watched=(p.role==Role.Bracken || p.role==Role.Coil) && Seen(Eye(p));
        if(watched){
            p.f.flags|=Watched;
            if(p.role==Role.Bracken && (p.f.hp-=dt*(100f/6f))<=.001f){
                e.KillEnemyOnOwnerClient(); return;
            }
        }
        var coil=e as SpringManAI;
        if(coil && coil.onCooldownPhase>0){
            coil.onCooldownPhase=Mathf.Max(0,coil.onCooldownPhase-Time.deltaTime);
            if(coil.onCooldownPhase<=0) coil.SetCoilheadOnCooldownClientRpc(false);
            else p.f.flags|=Rest;
        }
        bool frozen=coil && (watched || (p.f.flags&Rest)!=0);
        if(!frozen) p.f.yaw=p.input.yaw;
        var dir=Quaternion.Euler(0,p.f.yaw,0)*Vector3.ClampMagnitude(new Vector3(p.input.x,0,p.input.z),1);
        if(frozen){dir=Vector3.zero; p.input.flags&=~Jump;}
        if(p.role==Role.Bracken){
            if(stun || Now-p.lastInput>.32f) p.dashEnd=0;
            else if((p.input.flags&Dash)!=0 && Now>=p.dashReady){
                p.dashDir=dir.sqrMagnitude>.01f?dir.normalized:Quaternion.Euler(0,p.f.yaw,0)*Vector3.forward;
                p.dashReady=Now+4; p.dashEnd=Now+1.5f;
            }
            if(Now<p.dashEnd){ dir=p.dashDir; p.f.flags|=Dash; }
            p.f.timer=Mathf.Max(0,p.dashReady-Now);
        }
        p.speed=Speed(p,dir,dt);
        bool fullCharge=p.role==Role.Thumper && p.speed>=16 && dir.sqrMagnitude>.9f;
        var start=p.ground;
        Move(p,dir,dt);
        float traveled=Vector3.ProjectOnPlane(p.ground-start,Vector3.up).magnitude;
        if(fullCharge && dt>0 && traveled<14*dt && !tried.Contains((p.f.owner,Egg.Pins)) &&
            Physics.Raycast(start+Vector3.up*.76f,dir,out var impact,16*dt+1.2f,Walls,QueryTriggerInteraction.Ignore) &&
            Mathf.Abs(impact.normal.y)<.45f) Roll(Egg.Pins,p);
        if(p.role==Role.Thumper && dt>0 && p.speed>=12 && traveled>=11.9f*dt) p.f.flags|=Charge;
        if(coil){
            if(!frozen && !stun && (p.f.flags&Moving)!=0)
                p.coilRun+=dt*(traveled>=.5f*dt || p.crossing?1f:.2f);
            if(p.coilRun>=9 && !p.crossing){
                p.coilRun=0; frozen=true;
                coil.onCooldownPhase=11;
                coil.SetCoilheadOnCooldownClientRpc(true);
                p.f.flags=(p.f.flags&~Moving)|Rest;
            }
            p.f.timer=(p.f.flags&Rest)!=0?coil.onCooldownPhase:Mathf.Max(0,9-p.coilRun);
        }
        if(p.reloadUntil>0 && Now>=p.reloadUntil){p.f.ammo=2; p.reloadUntil=0; p.Sound(4);}
        if(p.reloadUntil>0) p.f.flags|=Loading;
        if(!stun && !frozen && !p.crossing && !p.ceiling)
            CheckDoor(p,Now>=p.nextDoor && (p.input.flags&Door)!=0);
        if((p.input.flags&Door)!=0 || (p.f.flags&(OpenDoor|CloseDoor))!=0) p.input.flags&=~Special;
        if(!stun && Now>=p.nextAction && (p.input.flags&(Special|Reload))!=0) Ability(p);
        if(!stun && !frozen && Now>=p.nextAttack && (p.input.flags&Attack)!=0) Strike(p);
        p.input.flags&=Sprint|Duck;
        if(!coil && Now>p.nextNoise && (p.f.flags&Moving)!=0){p.nextNoise=Now+UnityEngine.Random.Range(6f,14f); p.Sound(5);}
    }
    // Ask the level's navigation agent for an active crossing, never accept a client endpoint.
    static bool BeginCrossing(Pawn p,NavMeshAgent a){
        var f=p.ai.transform.forward;
        a.autoTraverseOffMeshLink=false;
        var path=new NavMeshPath();
        for(int i=2;i<=8;i+=2){
            if(!NavMesh.SamplePosition(p.ground+f*i,out var goal,1.25f,a.areaMask) ||
                !Safe(goal.position,p.outside) || !a.CalculatePath(goal.position,path) ||
                path.status!=NavMeshPathStatus.PathComplete || !a.SetPath(path)) continue;
            var link=a.nextOffMeshLinkData;
            a.ResetPath();
            if(!link.valid || !link.activated) continue;
            var d=link.endPos-p.ground;
            if(Vector3.Distance(link.startPos,p.ground)>1.5f || d.magnitude>9 || Vector3.Dot(d.normalized,f)<.65f ||
                !NavMesh.SamplePosition(link.endPos,out var dest,.65f,a.areaMask) || !Safe(dest.position,p.outside)) continue;
            if(BlockedByDoor(p.ground,dest.position) || !Clear(p.ground+Vector3.up*.6f,dest.position+Vector3.up*.6f) ||
                !Clear(Eye(p),dest.position+Vector3.up*Height(p))) continue;
            p.linkStart=p.ground; p.linkEnd=dest.position; p.linkTime=0; p.crossing=true;
            return true;
        }
        return false;
    }
    static bool CrossGap(Pawn p,NavMeshAgent a,float dt){
        if(p.role!=Role.Coil) return false;
        if(!p.crossing && ((p.input.flags&Jump)==0 || !BeginCrossing(p,a))) return false;
        bool stop=(p.f.flags&(Watched|Rest))!=0 || p.ai.stunNormalizedTimer>0 || p.ai.stunnedIndefinitely>0;
        float t=Mathf.Min(1,p.linkTime+dt/.5f);
        var next=Vector3.Lerp(p.linkStart,p.linkEnd,t)+Vector3.up*(2.4f*t*(1-t));
        if(stop || !Safe(next,p.outside) || !Clear(Eye(p),next+Vector3.up*Height(p)) ||
            !Clear(p.f.pos+Vector3.up*.45f,next+Vector3.up*.45f)){
            next=p.linkTime<.5f?p.linkStart:p.linkEnd;
            t=1;
        }
        p.linkTime=t;
        if(t>=1){
            if(!a.Warp(next)) next=p.linkStart;
            p.ground=next; p.crossing=false;
        }
        p.f.pos=next;
        if(!stop) p.f.flags|=Moving;
        p.ai.transform.SetPositionAndRotation(next,Quaternion.Euler(0,p.f.yaw,0));
        return true;
    }
    static DoorLock[] doors;
    static float scanDoors;
    static IEnumerable<DoorLock> NearbyDoors(Vector3 pos){
        if(doors==null || Now>=scanDoors){
            doors=UnityEngine.Object.FindObjectsByType<DoorLock>(FindObjectsSortMode.None);
            scanDoors=Now+3;
        }
        foreach(var door in doors)
            if(door && door.isActiveAndEnabled && (door.transform.position-pos).sqrMagnitude<25) yield return door;
    }
    static bool BlockedByDoor(Vector3 from,Vector3 to){
        if(!Inside(from)) return false;
        foreach(var door in NearbyDoors(from)){
            if(!door.TryGetComponent<NavMeshObstacle>(out var obstacle) || !obstacle.enabled) continue;
            var t=obstacle.transform;
            var box=new Bounds(obstacle.center,obstacle.size);
            box.Expand(new Vector3(.18f,0,.18f));
            var a=t.InverseTransformPoint(from+Vector3.up);
            var b=t.InverseTransformPoint(to+Vector3.up);
            if(box.Contains(a)){
                if((b-box.center).sqrMagnitude<(a-box.center).sqrMagnitude) return true;
            } else if(box.IntersectRay(new Ray(a,b-a),out var distance) && distance<=(b-a).magnitude) return true;
        }
        return false;
    }
    static void CheckDoor(Pawn p,bool use){
        if(p.outside || !Inside(p.ground) || Ship(p.ground)) return;
        if(use) p.nextDoor=Now+.25f;
        Vector3 origin=p.ground+Vector3.up;
        foreach(var d in NearbyDoors(origin).OrderBy(x=>(x.transform.position-origin).sqrMagnitude)){
            if(!d.IsSpawned || !d.doorTrigger || !d.TryGetComponent<NavMeshObstacle>(out var obstacle) ||
                !d.TryGetComponent<AnimatedObjectTrigger>(out var anim) || !anim.isBool || !anim.triggerAnimator ||
                d.GetComponentInParent<EntranceTeleport>() || d.GetComponentInParent<TerminalAccessibleObject>()) continue;
            Vector3 target=obstacle.transform.TransformPoint(obstacle.center);
            target.y=origin.y;
            var delta=target-origin;
            // The Thumper's navigation radius can stop its root short of the door pivot.
            // Measure reach to the actual panel, keeping the facing check on its center.
            var reach=target;
            if(p.role==Role.Thumper){
                var box=new Bounds(obstacle.center,obstacle.size);
                reach=obstacle.transform.TransformPoint(box.ClosestPoint(obstacle.transform.InverseTransformPoint(origin)));
                reach.y=origin.y;
            }
            if(!Inside(target) || Ship(target) || Vector3.Distance(origin,reach)>2.9f ||
                Mathf.Abs(d.transform.position.y-origin.y)>2.6f ||
                (delta.magnitude>.85f && Vector3.Angle(delta,Quaternion.Euler(0,p.f.yaw,0)*Vector3.forward)>75)) continue;
            if(d.isLocked || d.isPickingLock || (d.twinDoor && d.twinDoor.isLocked)) continue;
            if(p.role==Role.Thumper){
                bool blocked=false;
                foreach(var contact in Physics.RaycastAll(origin,delta.normalized,delta.magnitude,Walls,QueryTriggerInteraction.Ignore)){
                    if(contact.collider.GetComponentInParent<EnemyAI>()==p.ai ||
                        contact.collider.GetComponentInParent<DoorLock>()==d ||
                        contact.collider.transform.IsChildOf(anim.triggerAnimator.transform)) continue;
                    if(Vector3.Distance(contact.point,target)>.32f){blocked=true;break;}
                }
                if(blocked) continue;
            } else if(Physics.Linecast(origin,target,out var hit,Walls,QueryTriggerInteraction.Ignore) &&
                hit.collider.GetComponentInParent<DoorLock>()!=d && !hit.collider.transform.IsChildOf(anim.triggerAnimator.transform) &&
                Vector3.Distance(hit.point,target)>.32f) continue;
            p.f.flags|=anim.boolValue?CloseDoor:OpenDoor;
            if(!use) return;
            bool before=anim.boolValue;
            anim.TriggerAnimationNonPlayer(false,false,false);
            if(before==anim.boolValue) return;
            if(anim.boolValue) d.OpenDoorAsEnemyServerRpc();
            else d.CloseDoorNonPlayerServerRpc();
            p.f.flags=(p.f.flags&~(OpenDoor|CloseDoor))|(anim.boolValue?CloseDoor:OpenDoor);
            p.nextDoor=Now+.85f;
            return;
        }
    }
    // Sweep horizontally at body height. Check the landing separately so the
    // diagonal from the lip to the landing cannot collide with the cliff itself.
    static bool HawkStep(Pawn p, Vector3 step, out Vector3 normal){
        normal=Vector3.zero;
        Vector3 from=p.ground+Vector3.up*p.offset, probe=from+step;
        if(!Physics.Raycast(probe+Vector3.up*.48f,Vector3.down,out var ground,Mathf.Max(.5f,probe.y+80),
            Round.walkableSurfacesMask | Walls,QueryTriggerInteraction.Ignore)) return false;
        var end=ground.point;
        if((ground.normal.y<.42f && from.y-end.y<.4f) || end.y-from.y>.4f || !Safe(end,true) ||
            ground.collider.GetComponentInParent<GrabbableObject>() || ground.collider.GetComponentInParent<EnemyAI>()) return false;
        var start=from+Vector3.up*.46f;
        if(Physics.CapsuleCast(start,start+Vector3.up*.72f,.16f,step.normalized,out var obstacle,step.magnitude,
            Walls,QueryTriggerInteraction.Ignore) && obstacle.normal.y<.42f){
            normal=obstacle.normal;return false;
        }
        var next=from.y-end.y>.25f?probe:end;
        var bounds=Round.shipBounds.bounds; bounds.Expand(1.2f);
        if(!Safe(next,true) || (bounds.IntersectRay(new Ray(probe,Vector3.down),out var distance) && distance<=probe.y-end.y) ||
            !Clear(from+Vector3.up*.45f,next+Vector3.up*.45f) || !Clear(from+Vector3.up*1.15f,next+Vector3.up*1.15f)) return false;
        p.offset=Mathf.Max(0,from.y-end.y);
        p.ground=end;
        return true;
    }
    static bool Advance(Pawn p,NavMeshAgent agent,Vector3 delta,out Vector3 normal){
        var from=p.ground;
        normal=Vector3.zero;
        if(delta.sqrMagnitude<.0000001f) return false;
        if(p.role==Role.Hawk) return HawkStep(p,delta,out normal);
        if(NavMesh.Raycast(from,from+delta,out var edge,agent.areaMask)){
            normal=edge.normal; return false;
        }
        if(!NavMesh.SamplePosition(from+delta,out var hit,.9f,agent.areaMask) || !Safe(hit.position,p.outside) ||
            Mathf.Abs(hit.position.y-from.y)>.65f || BlockedByDoor(from,hit.position)) return false;
        // Follow the slope. Do not project a fixed nose beyond the stair tread.
        float level=.76f;
        if(p.ceiling){
            level=Mathf.Max(.6f,p.offset);
            if(Physics.Raycast(hit.position+Vector3.up*.4f,Vector3.up,out var overhead,7,Walls,QueryTriggerInteraction.Ignore))
                level=Mathf.Min(level,Mathf.Max(.6f,overhead.point.y-hit.position.y-.5f));
        }
        var lift=Vector3.up*level;
        if(Physics.Linecast(from+lift,hit.position+lift,out var wall,Walls,QueryTriggerInteraction.Ignore)){
            normal=wall.normal; return false;
        }
        p.ground=hit.position;
        return true;
    }
    static bool Walk(Pawn p,NavMeshAgent agent,Vector3 step){
        if(step.sqrMagnitude<.0000001f) return false;
        int count=Mathf.Max(1,Mathf.CeilToInt(step.magnitude/.16f));
        var delta=step/count;
        bool moved=false;
        for(int i=0;i<count;i++){
            if(Advance(p,agent,delta,out var n)){moved=true;continue;}
            n.y=0;
            if(n.sqrMagnitude<.001f) break;
            var slide=Vector3.ProjectOnPlane(delta,n.normalized);
            if(!Advance(p,agent,slide,out _)) break;
            moved=true;
        }
        return moved;
    }
    static void Move(Pawn p,Vector3 dir,float dt){
        var a=p.ai.agent;
        if(p.role==Role.Hawk){
            if(a.enabled) a.enabled=false;
            if(Walk(p,a,dir*p.speed*dt)) p.f.flags|=Moving;
            if(p.offset>.25f || p.vertical<0){
                p.vertical-=16*dt;
                p.offset=Mathf.Max(0,p.offset+p.vertical*dt);
            } else p.offset=0;
            if(p.offset==0) p.vertical=0;
            p.f.pos=p.ground+Vector3.up*p.offset;
            p.ai.transform.SetPositionAndRotation(p.f.pos,Quaternion.Euler(0,p.f.yaw,0));
            return;
        }
        if(!a.enabled) a.enabled=true;
        if(!a.isOnNavMesh){
            if(!NavMesh.SamplePosition(p.ground,out var fix,1.6f,NavMesh.AllAreas) || !Safe(fix.position,p.outside) || !a.Warp(fix.position)) return;
        }
        a.updateRotation=false; a.updatePosition=false; a.isStopped=true;
        if(a.hasPath) a.ResetPath();
        if(CrossGap(p,a,dt)) return;
        var step=dir*p.speed*dt;
        if(Walk(p,a,step)) p.f.flags|=Moving;
        else if(p.role==Role.Thumper) p.speed=4;
        if(p.role==Role.Masked && p.jumpAt==0 && (p.input.flags&Jump)!=0 && p.offset==0 &&
            p.f.stamina>=.1f && (p.f.flags&Duck)==0){
            p.jumpAt=Now+.15f;
            p.f.stamina-=.1f;
        }
        if(p.jumpAt>0 && Now>=p.jumpAt){
            p.jumpAt=0;
            p.vertical=p.player.jumpForce;
        }
        if(p.ceiling){
            if(Physics.Raycast(p.ground+Vector3.up*.4f,Vector3.up,out var roof,7,Walls,QueryTriggerInteraction.Ignore)
                && roof.normal.y<-.5f && roof.point.y-p.ground.y>1.5f)
                p.offset=Mathf.Min(roof.point.y-p.ground.y-.5f, Mathf.MoveTowards(p.offset,roof.point.y-p.ground.y-.5f,dt*6));
            else p.ceiling=false;
        }
        if(!p.ceiling){
            // PlayerControllerB moves with fallValue before applying gravity.
            bool masked=p.role==Role.Masked;
            float rise=masked?p.vertical*dt:p.vertical*dt-8f*dt*dt;
            p.vertical-=(masked?38f:16f)*dt;
            var head=p.ground+Vector3.up*(p.offset+Height(p));
            if(rise>0 && Physics.SphereCast(head,.12f,Vector3.up,out var roofHit,rise+.08f,Walls,QueryTriggerInteraction.Ignore)){
                rise=Mathf.Max(0,roofHit.distance-.08f); p.vertical=0;
            }
            p.offset=Mathf.Max(0,p.offset+rise);
            if(p.offset==0) p.vertical=0;
            else p.f.flags|=Moving;
        }
        if(p.ceiling) p.f.flags|=512;
        a.nextPosition=p.ground;
        p.f.pos=p.ground+Vector3.up*p.offset;
        p.ai.transform.SetPositionAndRotation(p.f.pos,Quaternion.Euler(0,p.f.yaw,p.ceiling?180:0));
    }

    static void Ability(Pawn p){
        p.nextAction=Now+.4f;
        if(p.role==Role.Nutcracker && (p.input.flags&Reload)!=0 && p.f.ammo<2 && p.reloadUntil==0){
            p.misses=0; p.reloadUntil=Now+2.3f; p.Sound(3);
        }
        if((p.input.flags&Special)==0) return;
        if(p.ai is CentipedeAI){
            p.ceiling=!p.ceiling; p.vertical=0;
        } else if(p.ai is SandSpiderAI s && s.webTraps.Count<5){
            Vector3 mid=Eye(p)+p.ai.transform.forward*.6f, side=p.ai.transform.right;
            if(Clear(Eye(p),mid) && Physics.Raycast(mid,side,out var r,5,Walls,QueryTriggerInteraction.Ignore)
                && Physics.Raycast(mid,-side,out var l,5,Walls,QueryTriggerInteraction.Ignore) &&
                Vector3.Distance(l.point,r.point)>1 && !r.collider.GetComponentInParent<DoorLock>() && !l.collider.GetComponentInParent<DoorLock>()){
                s.SpawnWebTrapServerRpc(l.point,r.point); p.nextAction=Now+1.5f;
            }
        } else if(p.ai is BaboonBirdAI b && !Ship(p.f.pos)){
            if(b.heldScrap){b.DropHeldItemAndSync(false); return;}
            var item=Physics.OverlapSphere(p.f.pos+Vector3.up*.6f,2,~0,QueryTriggerInteraction.Collide)
                .Select(x=>x.GetComponentInParent<GrabbableObject>())
                .Where(g=>g && g.IsSpawned && g.itemProperties && g.itemProperties.itemId!=1531 && g.grabbable &&
                    !g.isHeld && !g.isHeldByEnemy && !g.heldByPlayerOnServer && !g.isInShipRoom && !g.isInElevator &&
                    !g.playerHeldBy && !Ship(g.transform.position) && !Inside(g.transform.position) &&
                    Vector3.Distance(g.transform.position,p.f.pos)<2.3f && Clear(Eye(p),g.transform.position+Vector3.up*.15f))
                .OrderBy(g=>Vector3.Distance(g.transform.position,p.f.pos)).FirstOrDefault();
            if(item) b.GrabItemAndSync(item.NetworkObject);
        }
    }
    void Strike(Pawn p){
        if(p.role==Role.Bracken && (p.f.flags&Watched)!=0) return;
        bool gun=p.role==Role.Nutcracker;
        if(gun && ((p.f.flags&Moving)!=0 || p.f.ammo==0 || p.reloadUntil>0)) return;
        if(p.role==Role.Flea && p.ceiling){p.ceiling=false; p.vertical=-5; p.f.flags&=~512;}
        p.nextAttack=Now+.15f;
        var origin=Eye(p); var aim=Aim(p);
        P target=null; float distance=gun?30:p.role==Role.Flea?1.85f:p.role==Role.Bracken?1.1f:2.2f;
        foreach(var q in Round.allPlayerScripts){
            if(!Alive(q) || q.isInsideFactory==p.outside || q.inAnimationWithEnemy || q.isInHangarShipRoom || Ship(q.transform.position)) continue;
            Vector3 point=q.transform.position+Vector3.up*(q.isCrouching?.65f:1.1f);
            var d=point-origin;
            if(d.magnitude>distance || !Clear(origin,point) || BlockedByDoor(p.ground,q.transform.position)) continue;
            if(gun ? Vector3.Angle(d,aim)>Mathf.Clamp(6+20/d.magnitude,6,28):
                Vector3.Angle(Vector3.ProjectOnPlane(d,Vector3.up),p.ai.transform.forward)>75 && d.magnitude>1.2f) continue;
            target=q; distance=d.magnitude;
        }
        if(gun){ p.f.ammo--; p.Sound(2); p.nextAttack=Now+.85f; }
        p.lastStrike=Now;
        bool landed=target!=null;
        if(gun){
            p.misses=landed?0:p.misses+1;
            if(p.misses==2) Roll(Egg.Review,p);
        }
        if(!landed) return;
        if(p.ai is MaskedPlayerEnemy masked){
            if(p.offset>0 || p.jumpAt>0 || masked.inSpecialAnimation || target.inSpecialInteractAnimation) return;
            p.nextAttack=Now+1;
            p.f.flags=0;
            masked.KillPlayerAnimationServerRpc((int)target.playerClientId);
            return;
        }
        if(!gun){p.nextAttack=Now+(p.role==Role.Hawk?.7f:1f); p.Sound(1);}
        if(p.ai is CentipedeAI flea){
            if(!UnityEngine.Object.FindObjectsByType<CentipedeAI>(FindObjectsSortMode.None).Any(c=>c.clingingToPlayer==target))
                flea.ClingToPlayerServerRpc(target.playerClientId);
            return;
        }
        int amount=p.role==Role.Thumper && (p.f.flags&Charge)!=0?40:20;
        var cause=CauseOfDeath.Mauling;
        if(gun){amount=distance<15?100:distance<23?40:20; cause=CauseOfDeath.Gunshots;}
        if(p.role==Role.Bracken || p.role==Role.Coil){
            amount=-1; cause=CauseOfDeath.Strangulation;
        }
        var hit=new Hit{id=target.actualClientId,amount=amount,reason=(int)cause};
        if(hit.id==Net.LocalClientId) Apply(hit); else Send(HitName,hit.id,hit);
    }
    // Run the player's controller on transforms only. Do not clone player
    // scripts, renderers, inventory, audio, cameras or network objects.
    static void CreatePlayerPose(Pawn p){
        var body=Me.playerBodyAnimator;
        if(!body || !body.runtimeAnimatorController || !Me.thisPlayerModel) return;
        var root=new GameObject("ControllingCompany crouch pose");
        root.SetActive(false);
        root.transform.SetParent(p.ai.transform,false);
        var mapped=new Dictionary<Transform,Transform>{{body.transform,root.transform}};
        Transform Mirror(Transform src){
            if(!src) return null;
            if(mapped.TryGetValue(src,out var found)) return found;
            var parent=Mirror(src.parent);
            if(!parent) return null;
            var copy=new GameObject(src.name).transform;
            copy.SetParent(parent,false);
            copy.localPosition=src.localPosition;
            copy.localRotation=src.localRotation;
            copy.localScale=src.localScale;
            mapped.Add(src,copy);
            return copy;
        }
        var targets=p.ai.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .SelectMany(s=>s.bones).Where(t=>t).Distinct().ToLookup(t=>t.name);
        foreach(var bone in Me.thisPlayerModel.bones){
            if(!bone || bone==body.transform) continue;
            var dst=targets[bone.name].FirstOrDefault(t=>t.parent && bone.parent && t.parent.name==bone.parent.name)
                ??targets[bone.name].FirstOrDefault();
            var src=Mirror(bone);
            if(dst && src) p.bones.Add((src,dst));
        }
        if(p.bones.Count<8){
            instance.Logger.LogWarning("Masked crouch rig mismatch: "+p.bones.Count+" matched bones");
            p.bones.Clear(); Destroy(root); return;
        }
        var pose=root.AddComponent<Animator>();
        pose.avatar=body.avatar;
        pose.runtimeAnimatorController=body.runtimeAnimatorController;
        pose.applyRootMotion=false;
        pose.fireEvents=false;
        pose.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        p.pose=pose;
        instance.Logger.LogInfo("Masked player crouch rig: "+p.bones.Count+" matched bones");
    }
    static void FitMaskedCapsule(Pawn p,bool low){
        if(!p.bodyCapsule && low){
            foreach(var c in p.ai.GetComponentsInChildren<CapsuleCollider>()){
                if(c.direction!=1 || c.bounds.size.y<1.3f || c.bounds.size.y>2.6f ||
                    Vector3.Dot(c.transform.up,Vector3.up)<.95f) continue;
                p.bodyCapsule=c;
                p.standingHeight=c.height; p.standingCenter=c.center;
                break;
            }
        }
        var capsule=p.bodyCapsule;
        if(!capsule) return;
        float h=low?Mathf.Max(2*capsule.radius,p.standingHeight*.66f):p.standingHeight;
        capsule.height=h;
        capsule.center=p.standingCenter-Vector3.up*((p.standingHeight-h)*.5f);
    }
    static void Present(Pawn p){
        var e=p.ai;
        if(Infecting(e)){
            if(p.crouched){
                p.crouched=false;FitMaskedCapsule(p,false);
                if(p.pose) p.pose.gameObject.SetActive(false);
                if(e.creatureAnimator) e.creatureAnimator.SetBool("Crouching",false);
            }
            return;
        }
        if(Attached(e)) return;
        if(!e.ventAnimationFinished){
            e.ventAnimationFinished=true; e.EnableEnemyMesh(true);
            if(e.creatureAnimator) e.creatureAnimator.SetBool("inSpawningAnimation",false);
        }
        if(!Net.IsHost){
            if(e.agent.enabled) e.agent.enabled=false;
            var t=e.transform;
            float blend=Mathf.Clamp01(Time.deltaTime*22);
            t.SetPositionAndRotation(Vector3.Lerp(t.position,p.f.pos,blend),Quaternion.Slerp(t.rotation,
                Quaternion.Euler(0,p.f.yaw,(p.f.flags&512)!=0?180:0),blend));
        }
        if(e is NutcrackerEnemyAI nut){
            if(!nut.gun) nut.GrabGunIfNotHolding();
            if(nut.gun) nut.gun.shellsLoaded=p.f.ammo;
        }
        if(e is SandSpiderAI spider && spider.meshContainer)
            spider.meshContainer.SetPositionAndRotation(e.transform.position,e.transform.rotation);
        bool moving=(p.f.flags&Moving)!=0;
        var anim=e.creatureAnimator;
        if(anim){
            switch(p.role){
                case Role.Masked:
                    bool low=(p.f.flags&Duck)!=0;
                    if(low!=p.crouched){
                        p.crouched=low;
                        FitMaskedCapsule(p,low);
                        if(low && !p.pose) CreatePlayerPose(p);
                        if(p.pose){
                            p.pose.gameObject.SetActive(low);
                            if(low){
                                p.pose.SetFloat("animationSpeed",1f);
                                p.pose.SetBool("crouching",true);
                                p.pose.SetTrigger("startCrouching");
                            }
                        }
                        if(Net.IsHost && e.IsSpawned) ((MaskedPlayerEnemy)e).SetCrouchingServerRpc(low);
                    }
                    if(low && p.pose) p.pose.SetBool("Walking",moving);
                    anim.SetBool("Running",(p.f.flags&Sprint)!=0);
                    anim.SetBool("Crouching",low);
                    ((MaskedPlayerEnemy)e).CalculateAnimationDirection(1f);
                    break;
                case Role.Hawk:((BaboonBirdAI)e).CalculateAnimationDirection(2f);break;
                case Role.Coil:
                    bool cooling=(p.f.flags&Rest)!=0;
                    anim.SetBool("OnCooldown",cooling);
                    anim.SetFloat("walkSpeed",moving && !cooling?6f:0f);
                    if(p.wasCooling && !cooling) ((SpringManAI)e).DoSpringAnimation(true);
                    p.wasCooling=cooling;
                    break;
                case Role.Spider:
                    anim.SetBool("moving",moving);
                    int layer=anim.GetLayerIndex("MoveLegs");
                    if(layer>=0) anim.SetLayerWeight(layer,0);
                    break;
                case Role.Nutcracker:
                    anim.SetBool("IsWalking",moving);
                    anim.SetInteger("State",moving?0:1);
                    break;
                case Role.Thumper:anim.SetFloat("speedMultiplier",moving?1.5f:0);break;
                case Role.Bracken:
                    anim.SetFloat("speedMultiplier",moving?1:0);
                    ((FlowermanAI)e).CalculateAnimationDirection(1f);
                    break;
            }
        }
        if((e is FlowermanAI || e is SpringManAI) && moving && Now>=p.nextStep){
            p.nextStep=Now+(e is SpringManAI?.115f:.34f);
            if(e.creatureSFX && Physics.Raycast(e.transform.position+Vector3.up*.45f,Vector3.down,out var floor,1.75f,Round.walkableSurfacesMask,QueryTriggerInteraction.Ignore)){
                var surface=Round.footstepSurfaces.FirstOrDefault(s=>s!=null && s.surfaceTag==floor.collider.tag) ?? Round.footstepSurfaces.FirstOrDefault();
                var soles=surface?.clips;
                if(soles!=null && soles.Length>0) e.creatureSFX.PlayOneShot(soles[UnityEngine.Random.Range(0,soles.Length)],.32f);
            }
        }
        if(p.heard==p.f.eventNo) return;
        p.heard=p.f.eventNo;
        if(e is NutcrackerEnemyAI n && n.gun){
            var g=n.gun;
            if(p.f.sound==2){
                if(g.gunShootParticle) g.gunShootParticle.Play();
                if(g.gunShootAudio && g.gunShootSFX.Length>0) g.gunShootAudio.PlayOneShot(g.gunShootSFX[0]);
            } else if(p.f.sound==3 || p.f.sound==4){
                if(g.gunAudio) g.gunAudio.PlayOneShot(p.f.sound==3?g.gunReloadSFX:g.gunReloadFinishSFX);
            }
        }
        if(!e.creatureSFX) return;
        object sound=e switch {
            FlowermanAI flower when p.f.sound==1=>flower.crackNeckSFX,
            SpringManAI coil=>coil.springNoises,
            CrawlerAI crawler=>p.f.sound==1?crawler.bitePlayerSFX:crawler.shortRoar,
            SandSpiderAI arachnid when p.f.sound==1=>arachnid.attackSFX,
            SandSpiderAI arachnid=>arachnid.footstepSFX,
            BaboonBirdAI bird=>bird.cawScreamSFX,
            CentipedeAI flea=>flea.shriekClips,
            NutcrackerEnemyAI soldier when p.f.sound==5=>soldier.torsoFinishTurningClips,
            _=>null
        };
        if(sound is AudioClip[] clips && clips.Length>0) sound=clips[UnityEngine.Random.Range(0,clips.Length)];
        if(sound is AudioClip clip && clip) e.creatureSFX.PlayOneShot(clip);
    }
    Type spectatorType;
    TMPro.TextMeshProUGUI hiddenSpectator;
    bool spectatorWasEnabled;
    void HideSpectatorName(bool hide){
        var hud=HUDManager.Instance;
        var label=hide && hud?hud.spectatingPlayerText:null;
        if(hiddenSpectator && hiddenSpectator!=label){
            hiddenSpectator.enabled=spectatorWasEnabled;
            hiddenSpectator=null;
        }
        if(!label) return;
        if(!hiddenSpectator){hiddenSpectator=label;spectatorWasEnabled=label.enabled;}
        label.enabled=false;
    }
    Behaviour paused;
    bool wasEnabled;
    void SpectatorLock(bool locked){
        HideSpectatorName(locked);
        if(spectatorType==null) return;
        if(!locked){
            if(paused){
                paused.enabled=wasEnabled;
                paused=null;
                if(Me && Me.isPlayerDead && GameOn && !Alive(Me.spectatedPlayerScript))
                    Me.spectatedPlayerScript=Round.allPlayerScripts.FirstOrDefault(Alive);
            }
            return;
        }
        if(!paused){
            paused=AccessTools.Field(spectatorType,"Instance")?.GetValue(null) as Behaviour;
            if(!paused) return;
            wasEnabled=paused.enabled;
            AccessTools.Method(spectatorType,"Hide")?.Invoke(paused,null);
            AccessTools.Field(spectatorType,"SpectatingEnemies")?.SetValue(paused,false);
            AccessTools.Field(spectatorType,"SpectatedEnemyIndex")?.SetValue(paused,-1);
        }
        paused.enabled=false;
        if(Round.spectateCamera.TryGetComponent<Light>(out var light)) light.enabled=false;
        // The mod's HUD postfix appends bindings to vanilla text even while its component is disabled.
        var hud=HUDManager.Instance;
        if(!hud) return;
        var hint=hud.holdButtonToEndGameEarlyText;
        if(hint && !string.IsNullOrEmpty(hint.text)){
            int index=hint.text.IndexOf("Spectate Enemies : [",StringComparison.Ordinal);
            if(index<0) index=hint.text.IndexOf("Spectate Players : [",StringComparison.Ordinal);
            if(index>=0) hint.text=hint.text.Substring(0,index).TrimEnd();
        }
        if(hud.spectatorTipText && hud.spectatorTipText.text?.IndexOf("spectat",StringComparison.OrdinalIgnoreCase)>=0)
            hud.spectatorTipText.text="";
    }
    Light vision;
    void ClearVision(){
        if(vision){vision.enabled=false; Destroy(vision.gameObject);}
        vision=null;
    }
    void UpdateVision(Pawn p){
        if(!vision){
            var source=Me.nightVision;
            if(!source) return;
            var go=new GameObject("ControllingCompany local vision");
            go.SetActive(false);
            go.layer=source.gameObject.layer;
            vision=go.AddComponent<Light>();
            vision.type=source.type;
            vision.color=source.color;
            vision.range=source.range*1.10f;
            vision.cullingMask=source.cullingMask;
            vision.shadows=source.shadows;
            if(source.type==LightType.Spot) vision.spotAngle=source.spotAngle;
            if(!go.TryGetComponent<HDLight>(out var hd)) hd=go.AddComponent<HDLight>();
            if(source.TryGetComponent<HDLight>(out var original)){
                original.CopyTo(hd);
                hd.SetRange(source.range*1.10f);
                hd.SetIntensity(original.intensity*1.18f);
            } else vision.intensity=source.intensity*1.18f;
            go.SetActive(true);
            Logger.LogInfo("Local hunter vision enabled. Range "+vision.range+" intensity "+vision.intensity);
        }
        var camera=Round.spectateCamera.transform;
        var point=Attached(p.ai)?p.ai.transform.position:Eye(p);
        vision.transform.SetPositionAndRotation(Vector3.Lerp(point,camera.position,.18f),camera.rotation);
        vision.enabled=p.role!=Role.Nutcracker || (p.f.flags&Moving)==0;
    }
    void OnDisable(){PersonalBadge.Clear(); EndIntro(); ClearVision(); SpectatorLock(false);}
    void PositionCamera(){
        var p=Local();
        bool locked=p!=null && Round && Round.spectateCamera && GameOn;
        SpectatorLock(locked);
        if(!locked){if(vision) ClearVision();return;}
        var rot=Quaternion.Euler(pitch,yaw,0);
        var point=Attached(p.ai)?p.ai.transform.position:Eye(p);
        if(p.role==Role.Nutcracker) point-=Vector3.up*(aperture*.48f);
        var back=rot*Vector3.back;
        float length=Physics.SphereCast(point,.16f,back,out var hit,2.5f,Walls,QueryTriggerInteraction.Ignore)?
            Mathf.Max(0,hit.distance-.06f):2.5f;
        if(p.role==Role.Nutcracker) length*=1-.48f*aperture;
        Round.spectateCamera.transform.SetPositionAndRotation(point+back*length,rot);
        UpdateVision(p);
    }
    Canvas overlay;
    UnityEngine.UI.Image shade,upper,lower;
    float aperture;
    UnityEngine.UI.Image Shutter(bool top){
        var anchor=new Vector2(.5f,top?1:0);
        var panel=Place(overlay.transform,"Eye shutter",anchor,Vector2.zero,Vector2.zero);
        panel.anchorMin=new Vector2(0,anchor.y); panel.anchorMax=new Vector2(1,anchor.y);
        var image=panel.gameObject.AddComponent<UnityEngine.UI.Image>();
        image.raycastTarget=false;image.color=new Color(.016f,.012f,.012f);
        var rim=Place(panel,"Brass edge",new Vector2(.5f,1-anchor.y),new Vector2(0,4),Vector2.zero);
        rim.anchorMin=new Vector2(0,1-anchor.y);rim.anchorMax=new Vector2(1,1-anchor.y);
        var edge=rim.gameObject.AddComponent<UnityEngine.UI.Image>();
        edge.raycastTarget=false;edge.color=new Color(.43f,.24f,.11f);
        return image;
    }
    void EyeEffects(Pawn p){
        bool nut=p!=null && p.role==Role.Nutcracker;
        bool closed=nut && ((p.f.flags&Moving)!=0 || p.input.x!=0 || p.input.z!=0);
        aperture=nut?Mathf.MoveTowards(aperture,closed?1:0,Time.deltaTime*5f):0;
        foreach(var shutter in new[]{upper,lower}){
            shutter.gameObject.SetActive(aperture>0);
            if(aperture>0) shutter.rectTransform.sizeDelta=new Vector2(0,((RectTransform)overlay.transform).rect.height*.5f*Mathf.SmoothStep(0,1,aperture)+1);
        }
        bool hurt=p!=null && p.role==Role.Bracken && (p.f.flags&Watched)!=0;
        shade.enabled=closed || hurt;
        if(closed) shade.color=Color.black;
        if(!hurt) return;
        shade.color=new Color(.62f,.018f,.03f,.11f+.09f*Mathf.Sin(Now*9));
        if(Now<p.nextHurt) return;
        p.nextHurt=Now+.9f;
        var clip=p.ai.enemyType.hitEnemyVoiceSFX;
        var hud=HUDManager.Instance;
        if(!clip && hud && hud.warningSFX!=null) clip=hud.warningSFX.FirstOrDefault(c=>c);
        if(clip && hud && hud.UIAudio) hud.UIAudio.PlayOneShot(clip,.55f);
    }
    TMPro.TextMeshProUGUI controls,reticle,doorHint;
    UnityEngine.UI.Image doorHand;
    bool styledHints;
    void StyleHints(){
        if(styledHints || !Me || !Me.cursorTip || !HUDManager.Instance) return;
        var sample=HUDManager.Instance.controlTipLines?.FirstOrDefault(t=>t && t.font);
        if(!sample || !Me.cursorTip.font) return;
        controls.font=sample.font;
        controls.fontSharedMaterial=sample.fontSharedMaterial;
        controls.color=sample.color;
        controls.alpha=1;
        doorHint.font=Me.cursorTip.font;
        doorHint.fontSharedMaterial=Me.cursorTip.fontSharedMaterial;
        doorHint.color=Me.cursorTip.color;
        doorHint.alpha=1;
        styledHints=true;
    }
    static RectTransform Place(Transform parent,string name,Vector2 anchor,Vector2 size,Vector2 offset){
        var go=new GameObject(name,typeof(RectTransform));
        var rect=(RectTransform)go.transform;
        rect.SetParent(parent,false);
        rect.anchorMin=rect.anchorMax=rect.pivot=anchor;
        rect.sizeDelta=size;rect.anchoredPosition=offset;
        return rect;
    }
    TMPro.TextMeshProUGUI Label(string name,Vector2 anchor,Vector2 size,Vector2 offset,bool left=false){
        var box=Place(overlay.transform,name,anchor,size,offset);
        var bg=box.gameObject.AddComponent<UnityEngine.UI.Image>();
        bg.raycastTarget=false;
        bg.color=new Color(.025f,.04f,.05f,name=="Aim"?0:.90f);
        var rect=Place(box,"Caption",Vector2.zero,Vector2.zero,Vector2.zero);
        rect.anchorMax=Vector2.one;rect.offsetMin=new Vector2(8,4);rect.offsetMax=new Vector2(-8,-4);
        var label=rect.gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        label.raycastTarget=false; label.fontSize=17;
        label.color=Color.white;
        label.alignment=left?TMPro.TextAlignmentOptions.MidlineLeft:TMPro.TextAlignmentOptions.Center;
        return label;
    }
    void MakeOverlay(){
        var root=new GameObject("ControllingCompany HUD",typeof(RectTransform),typeof(Canvas));
        overlay=root.GetComponent<Canvas>();
        overlay.renderMode=RenderMode.ScreenSpaceOverlay; overlay.sortingOrder=32000;
        var scale=root.AddComponent<UnityEngine.UI.CanvasScaler>();
        scale.uiScaleMode=UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scale.referenceResolution=new Vector2(1600,900);scale.matchWidthOrHeight=.5f;
        var full=Place(root.transform,"Vision",Vector2.zero,Vector2.zero,Vector2.zero);
        full.anchorMax=Vector2.one;
        shade=full.gameObject.AddComponent<UnityEngine.UI.Image>();
        shade.color=Color.black;shade.raycastTarget=false;shade.enabled=false;
        upper=Shutter(true); lower=Shutter(false);
        styledHints=false;
        var corner=Place(root.transform,"Hunter controls",Vector2.one,new Vector2(405,250),new Vector2(-55,-68));
        controls=corner.gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        controls.alignment=TMPro.TextAlignmentOptions.TopRight;
        controls.fontSize=22;controls.lineSpacing=9;controls.raycastTarget=false;
        var center=new Vector2(.5f,.5f);
        var prompt=Place(root.transform,"Door interaction",center,Vector2.zero,Vector2.zero);
        doorHand=Place(prompt,"Hand",center,new Vector2(42,42),Vector2.zero).gameObject.AddComponent<UnityEngine.UI.Image>();
        doorHand.preserveAspect=true;doorHand.raycastTarget=false;
        doorHint=Place(prompt,"Use door",center,new Vector2(400,48),new Vector2(0,-47)).gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        doorHint.alignment=TMPro.TextAlignmentOptions.Center;
        doorHint.fontSize=23;doorHint.raycastTarget=false;
        reticle=Label("Aim",new Vector2(.5f,.5f),new Vector2(50,50),Vector2.zero);
        reticle.text="+";
    }
    void RenderOverlay(){
        DrawIntro();
        if(!overlay && Local()==null) return;
        if(!overlay) MakeOverlay();
        var p=Local();
        bool playing=p!=null && Round && GameOn;
        HideSpectatorName(playing);
        controls.gameObject.SetActive(playing);
        doorHint.transform.parent.gameObject.SetActive(playing && (p.f.flags&(OpenDoor|CloseDoor))!=0);
        if(playing) StyleHints();
        reticle.transform.parent.gameObject.SetActive(playing);
        EyeEffects(playing?p:null);
        try{DrawEggs(playing?p:null);}catch(Exception ex){Fault("Private HUD",ex);}
        if(!playing) return;
        bool door=(p.f.flags&(OpenDoor|CloseDoor))!=0;
        bool watched=(p.f.flags&Watched)!=0;
        string keys=p.role switch {
            Role.Masked=>"Infect : [LMB]\nSprint : [Shift]\nCrouch : [Ctrl]\nJump : [Space]",
            Role.Flea=>"Latch : [Hold LMB]"+(door?"":"\nClimb / drop : [E]"),
            Role.Hawk=>"Attack : [LMB]\nPick up / drop : [E]",
            Role.Nutcracker=>"Fire : [LMB]\nReload : [R]",
            Role.Spider=>"Attack : [LMB]"+(door?"":"\nSpin web : [E]"),
            Role.Bracken=>(watched?"Execute blocked":"Execute : [LMB]")+"\nDash : [Shift]",
            Role.Coil=>((p.f.flags&Rest)!=0?"Cooling down":"Execute : [LMB]")+"\nCross marked gap : [Space]",
            Role.Thumper=>(p.f.flags&Charge)!=0?"Charge hit : [LMB]":"Attack : [LMB]",
            _=>"Attack : [LMB]"
        };
        string state=p.role switch {
            Role.Masked=>"Stamina "+Mathf.RoundToInt(100*p.f.stamina)+"%",
            Role.Nutcracker=>(p.f.flags&Loading)!=0?"Reloading":p.f.ammo+" / 2",
            Role.Bracken=>"HP "+Mathf.CeilToInt(p.f.hp)+"   Dash "+(p.f.timer>0?p.f.timer.ToString("0.0")+"s":"ready"),
            Role.Coil=>((p.f.flags&Rest)!=0?"Rest ":"Run left ")+p.f.timer.ToString("0.0")+"s",
            Role.Thumper=>(p.f.flags&Charge)!=0?"40 damage":"20 damage",
            _=>""
        };
        string title=p.role switch {Role.Spider=>"Bunker Spider",Role.Flea=>"Snare Flea",Role.Coil=>"Coil-Head",Role.Hawk=>"Baboon Hawk",_=>p.role.ToString()};
        controls.text="<color=#FFAA66>"+title+(watched?"   WATCHED":"")+"</color>\n"+keys+
            (state.Length==0?"":"\n<color=#DBE4E5>"+state+"</color>");
        if(door){
            doorHint.text=(p.f.flags&OpenDoor)!=0?"Open door : [E]":"Close door : [E]";
            if(!doorHand.sprite){
                var d=NearbyDoors(p.f.pos).FirstOrDefault(x=>x.doorTrigger && x.doorTrigger.hoverIcon);
                doorHand.sprite=d?d.doorTrigger.hoverIcon:Me.grabItemIcon;
            }
            doorHand.enabled=doorHand.sprite!=null;
            reticle.text=doorHand.enabled?"":"+";
        } else reticle.text="+";
    }
}
}
