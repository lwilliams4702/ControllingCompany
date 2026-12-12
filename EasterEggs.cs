using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Unity.Netcode;
using TMPro;
using P=GameNetcodeStuff.PlayerControllerB;

namespace ControllingCompany {
public sealed partial class Hunters {
    enum Egg { Web, Review, Cash, Face, Pins, Stare, Union, Peace, Corpse }
    static readonly int[] odds={4,2,10,5,1,25,25,15,10};
    static readonly (string line,string author)[] rareLines={
        ("Well, well, well. If it isn't the consequences of my own actions.","You, approximately eight seconds ago"),
        ("Your employment contract does not specify that death constitutes resignation.","The Company"),
        ("We have been trying to reach you regarding your ship's extended warranty.","Unknown"),
        ("You are being promoted to customer.","Human Resources"),
        ("Have you tried turning yourself off and on again?","IT Department"),
        ("Jimmy, you absolute fucking idiot.","Logie"),
        ("Your replacement has already been notified.","The Company"),
        ("Unfortunately, your death occurred during an unpaid break.","Human Resources"),
        ("Your cause of death has been classified as a learning opportunity.","Management"),
        ("Death is a natural part of the onboarding process.","The Company"),
        ("You have been selected for mandatory reincarnation.","Human Resources"),
        ("This could have been an email.","Your next of kin")
    };
    struct Notice:INetworkSerializeByMemcpy {public int kind;public ulong body;}
    readonly System.Random easterRandom=new System.Random();
    readonly HashSet<(ulong,Egg)> tried=new HashSet<(ulong,Egg)>();
    readonly Dictionary<(ulong,ulong,ulong),float> gathering=new Dictionary<(ulong,ulong,ulong),float>();
    readonly Queue<Notice> notices=new Queue<Notice>();
    float nextSocial;
    class Offer {
        public GrabbableObject shovel;
        public float expires;
        public bool low;
        public int count;
        public ulong hunter;
    }
    readonly Dictionary<ulong,Offer> offers=new Dictionary<ulong,Offer>();
    void ResetEggs(){
        tried.Clear(); gathering.Clear(); offers.Clear(); notices.Clear();
        nextSocial=0; noticeUntil=0;
        if(toast) toast.gameObject.SetActive(false);
    }
    void Roll(Egg kind,params Pawn[] group){
        if(!Net.IsHost || group.Any(p=>tried.Contains((p.f.owner,kind)))) return;
        foreach(var p in group) tried.Add((p.f.owner,kind));
        if(easterRandom.Next(100)>=odds[(int)kind]) return;
        foreach(var p in group){
            var n=new Notice{kind=(int)kind,body=p.f.body};
            if(p.player==Me) notices.Enqueue(n);
            else Send(Channel+"notice",p.f.owner,n);
        }
    }
    void OnNotice(ulong sender,FastBufferReader reader){
        if(sender!=NetworkManager.ServerClientId || Net.IsHost || reader.Length-reader.Position<FastBufferWriter.GetWriteSize<Notice>()) return;
        reader.ReadValueSafe(out Notice n);
        if(n.kind>=0 && n.kind<odds.Length) notices.Enqueue(n);
    }
    static bool Facing(Pawn p,Vector3 pt,float angle)=>Vector3.Angle(Aim(p),pt-Eye(p))<angle;
    void CheckEggs(){
        if(Now<nextSocial || pawns.Count==0) return;
        nextSocial=Now+.1f;
        var all=pawns.Values.Where(p=>p.ai && !p.ai.isEnemyDead && p.player).OrderBy(p=>p.f.owner).ToArray();
        foreach(var p in all){
            if(p.ai is SandSpiderAI spider && spider.webTraps!=null && spider.webTraps.Count(t=>t && t.isActiveAndEnabled)>=5 && !tried.Contains((p.f.owner,Egg.Web))) Roll(Egg.Web,p);
            if(p.ai is BaboonBirdAI hawk && hawk.heldScrap && hawk.heldScrap.scrapValue>100 && !tried.Contains((p.f.owner,Egg.Cash))) Roll(Egg.Cash,p);
            if(Attached(p.ai) && !tried.Contains((p.f.owner,Egg.Face))) Roll(Egg.Face,p);
            if(tried.Contains((p.f.owner,Egg.Corpse))) continue;
            var corpse=p.player.deadBody;
            bool looking=false;
            if(corpse && corpse.bodyParts!=null && !Attached(p.ai)){
                foreach(var part in corpse.bodyParts){
                    if(!part || (part.position-Eye(p)).sqrMagnitude>25 || !Facing(p,part.position,17)) continue;
                    if(!Physics.Linecast(Eye(p),part.position,out var hit,Walls,QueryTriggerInteraction.Ignore) ||
                        hit.collider.GetComponentInParent<DeadBodyInfo>()==corpse){looking=true;break;}
                }
            }
            if(!looking) p.corpseSince=0;
            else if(p.corpseSince==0) p.corpseSince=Now;
            else if(Now-p.corpseSince>=3) Roll(Egg.Corpse,p);
        }
        foreach(var q in Round.allPlayerScripts){
            if(!Alive(q)) continue;
            var id=q.actualClientId;
            var heldItem=q.currentlyHeldObjectServer;
            if(heldItem is Shovel && heldItem.isHeld && !heldItem.isPocketed){
                if(!offers.TryGetValue(id,out var last) || last.shovel!=heldItem || last.expires>0)
                    offers[id]=new Offer{shovel=heldItem};
                continue;
            }
            if(!offers.TryGetValue(id,out var o)) continue;
            if(!o.shovel || o.shovel.isPocketed || o.shovel.isHeldByEnemy || o.shovel.isHeld ||
                (o.expires>0 && Now>o.expires)){offers.Remove(id); continue;}
            if(o.expires==0){
                var recipient=all.FirstOrDefault(p=>NearOffer(p,q));
                if(recipient==null){offers.Remove(id);continue;}
                o.hunter=recipient.f.body; o.expires=Now+5; o.low=q.isCrouching;
            }
            var hunter=all.FirstOrDefault(p=>p.f.body==o.hunter);
            if(hunter==null || !NearOffer(hunter,q)){offers.Remove(id);continue;}
            if(q.isCrouching && !o.low && ++o.count>=3){Roll(Egg.Peace,hunter);offers.Remove(id);}
            o.low=q.isCrouching;
        }
        if(all.Length<2){gathering.Clear();return;}
        var valid=new HashSet<(ulong,ulong,ulong)>();
        for(int i=0;i<all.Length;i++)for(int j=i+1;j<all.Length;j++){
            var a=all[i]; var b=all[j];
            if(!Near(a,b)) continue;
            if(a.role==Role.Coil && b.role==Role.Coil && Facing(a,Eye(b),24) && Facing(b,Eye(a),24) &&
                Clear(Eye(a),Eye(b)) && !tried.Contains((a.f.owner,Egg.Stare)) && !tried.Contains((b.f.owner,Egg.Stare))){
                var pair=(a.f.body,b.f.body,ulong.MaxValue);
                valid.Add(pair);
                if(!gathering.TryGetValue(pair,out float start)) gathering[pair]=Now;
                else if(Now-start>=5) Roll(Egg.Stare,a,b);
            }
            if(!Peaceful(a) || !Peaceful(b)) continue;
            for(int k=j+1;k<all.Length;k++){
                var c=all[k];
                if(!Peaceful(c) || !Near(a,c) || !Near(b,c)) continue;
                var trio=(a.f.body,b.f.body,c.f.body);
                valid.Add(trio);
                if(!gathering.TryGetValue(trio,out float began)) gathering[trio]=Now;
                else if(Now-began>=10) Roll(Egg.Union,a,b,c);
            }
        }
        foreach(var key in gathering.Keys.ToArray()) if(!valid.Contains(key)) gathering.Remove(key);
    }
    bool Peaceful(Pawn p)=>!tried.Contains((p.f.owner,Egg.Union)) && !Attached(p.ai) && Now-p.lastStrike>.15f;
    static bool Near(Pawn a,Pawn b)=>(a.f.pos-b.f.pos).sqrMagnitude<=25;
    static bool NearOffer(Pawn p,P q){
        var pt=q.transform.position+Vector3.up;
        return (p.f.pos-q.transform.position).sqrMagnitude<16 && Facing(p,pt,60) && Clear(Eye(p),pt);
    }

    RectTransform toast;
    TextMeshProUGUI toastLabel;
    UnityEngine.UI.RawImage webBadge;
    Texture2D badge;
    float noticeUntil;
    ulong noticeBody;
    readonly Dictionary<Egg,AudioClip> sounds=new Dictionary<Egg,AudioClip>();
    void MakeToast(){
        toast=Place(overlay.transform,"Private notice",new Vector2(1,0),new Vector2(478,132),Vector2.zero);
        var back=toast.gameObject.AddComponent<UnityEngine.UI.Image>();
        back.raycastTarget=false;back.color=new Color(.075f,.105f,.14f,.99f);
        var icon=Place(toast,"Web",new Vector2(0,.5f),new Vector2(70,70),new Vector2(13,0));
        webBadge=icon.gameObject.AddComponent<UnityEngine.UI.RawImage>();
        webBadge.raycastTarget=false;
        if(!badge){
            badge=new Texture2D(96,96,TextureFormat.RGBA32,false);
            for(int y=0;y<96;y++)for(int x=0;x<96;x++){
                float dx=x-47.5f,dy=y-47.5f,r=Mathf.Sqrt(dx*dx+dy*dy);
                float angle=Mathf.Repeat(Mathf.Atan2(dy,dx)+Mathf.PI/8,Mathf.PI/4)-Mathf.PI/8;
                float arc=r*(1+.08f*Mathf.Cos(angle*8));
                bool silk=r<44 && (r<5 || Mathf.Abs(angle)*r<1.1f || Mathf.Abs(Mathf.Repeat(arc+5,10)-5)<1.1f);
                badge.SetPixel(x,y,silk?new Color(1,.81f,.38f):Color.Lerp(new Color(.24f,.22f,.38f),new Color(.04f,.05f,.1f),r/60));
            }
            badge.Apply();
        }
        webBadge.texture=badge;
        var caption=Place(toast,"Notice",Vector2.zero,Vector2.zero,Vector2.zero);
        caption.anchorMax=Vector2.one;caption.offsetMax=new Vector2(-12,-5);
        toastLabel=caption.gameObject.AddComponent<TextMeshProUGUI>();
        toastLabel.raycastTarget=false;toastLabel.fontSize=18;toastLabel.color=Color.white;
        toastLabel.alignment=TextAlignmentOptions.MidlineLeft;
    }
    void PlayEgg(Egg kind){
        var hud=HUDManager.Instance;
        if(!hud || !hud.UIAudio) return;
        if(!sounds.TryGetValue(kind,out var clip) || !clip){
            const int rate=24000;
            var samples=new float[rate];
            var random=new System.Random(47);
            void Tone(float start,float hz,float decay,float gain,float grit=0){
                int offset=(int)(rate*start);
                for(int i=offset;i<samples.Length;i++){
                    float t=(float)(i-offset)/rate;
                    samples[i]+=gain*Mathf.Min(1,t*300)*Mathf.Exp(-decay*t)*
                        (Mathf.Sin(2*Mathf.PI*hz*t)+grit*((float)random.NextDouble()*2-1));
                }
            }
            if(kind==Egg.Web){Tone(0,587,10,.3f);Tone(.095f,880,9,.26f);Tone(.18f,1175,6,.2f);}
            if(kind==Egg.Cash){Tone(0,160,32,.3f,1);Tone(.085f,295,34,.22f,1);Tone(.18f,1760,5,.35f);Tone(.18f,2638,7,.14f);}
            if(kind==Egg.Pins){
                Tone(0,83,12,.44f,.4f);
                for(int j=0;j<13;j++) Tone(.03f+j*j*.0045f,330+random.Next(620),32,.15f,.95f);
            }
            clip=AudioClip.Create("ControllingCompany "+kind,rate,1,rate,false);
            clip.SetData(samples,0);sounds[kind]=clip;
        }
        hud.UIAudio.PlayOneShot(clip,.55f);
    }
    void DrawEggs(Pawn p){
        if(p==null || showing || !GameOn){
            if(toast) toast.gameObject.SetActive(false);
            noticeUntil=0;return;
        }
        if(noticeBody!=p.f.body) noticeUntil=0;
        if(Now>=noticeUntil){
            if(toast) toast.gameObject.SetActive(false);
            while(notices.Count>0){
                var n=notices.Dequeue();
                if(n.body!=p.f.body) continue;
                var kind=(Egg)n.kind;
                if(kind==Egg.Cash || kind==Egg.Pins){PlayEgg(kind);continue;}
                if(!toast) MakeToast();
                bool web=kind==Egg.Web;
                webBadge.gameObject.SetActive(web);
                toastLabel.rectTransform.offsetMin=new Vector2(web?96:18,5);
                toastLabel.text=kind switch {
                    Egg.Web=>"<size=15><color=#99CBE8>Achievement Unlocked!</color></size>\n<b>Web Developer</b>\n<size=15>Keep five webs active at once as a Bunker Spider.</size>\n<size=14><i><color=#B6C3CD>Successfully deployed to production.</color></i></size>",
                    Egg.Review=>"<b>Performance Review</b>\nConsider alternative employment.",
                    Egg.Face=>"You are now in a relationship.",
                    Egg.Stare=>"This is awkward.",
                    Egg.Union=>"Collective bargaining initiated.",
                    Egg.Peace=>"Negotiations requested.",
                    Egg.Corpse=>"Damn. I looked good.",
                    _=>""
                };
                toast.sizeDelta=web?new Vector2(478,132):new Vector2(405,96);
                noticeUntil=Now+(web?6:4); noticeBody=n.body;
                toast.gameObject.SetActive(true);
                if(web) PlayEgg(kind);
                break;
            }
        }
        if(toast && Now<noticeUntil){
            float left=noticeUntil-Now;
            float duration=webBadge.gameObject.activeSelf?6:4;
            toast.anchoredPosition=new Vector2(-18,Mathf.SmoothStep(-toast.sizeDelta.y-12,18,Mathf.Clamp01(Mathf.Min(left,duration-left)/.32f)));
        }
    }
}
}
