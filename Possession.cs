using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using TMPro;
using P = GameNetcodeStuff.PlayerControllerB;

namespace ControllingCompany {
public sealed partial class Hunters {
    // Player-supplied parody lines. Only the local recipient picks a quote.
    static readonly Dictionary<Role,(string line,string author)[]> quotes=new Dictionary<Role,(string,string)[]>{
        [Role.Flea]=new[]{
            ("Death is not the end. It is the beginning [of suffocating your friends].","Sun Tsu"),
            ("A friend is someone who takes your breath away. A best friend hits you with a shovel afterward.","Aristotle"),
            ("The only thing we have to fear is fear itself. And whatever the fuck is on the ceiling.","Franklin D. Roosevelt"),
            ("Love is in the air. Unfortunately, oxygen is not.","William Shakespeare"),
        },
        [Role.Bracken]=new[]{
            ("When we fade to black, what do we become? Black men.","Charles Dickens"),
            ("Behind every great man is another man preparing to snap his fucking neck.","Confucius"),
            ("The unexamined life is not worth living. The overexamined Bracken will fucking kill you.","Socrates"),
            ("Speak softly and carry a recently deceased coworker.","Theodore Roosevelt"),
            ("Privacy is a fundamental human right. Especially when disposing of a body.","Thomas Jefferson"),
            ("You miss 100% of the necks you don't snap.","Wayne Gretzky"),
        },
        [Role.Spider]=new[]{
            ("The itsy bitsy dead bitch climbed up the waterspout...","Anonymous"),
            ("Oh, what a tangled web we weave, when first we practice manslaughter.","Walter Scott"),
            ("With great power comes great responsibility. With eight legs comes significantly more responsibility.","Uncle Ben"),
            ("The early bird gets the worm, but the minimum-wage employee gets the spider.","Benjamin Franklin"),
            ("All men are created equal, except those currently being wrapped in a fucking cocoon.","Thomas Jefferson"),
            ("One small step for man, eight disproportionately large steps for that ugly bastard.","Neil Armstrong"),
        },
        [Role.Coil]=new[]{
            ("Give a man a fish, and he eats for a day. Give a wooden man a shotgun, and nobody eats.","Confucius"),
            ("I came, I saw, I fucking moved.","Julius Caesar"),
            ("The right to bear arms shall not be infringed, even upon the wooden.","George Washington"),
            ("I think, therefore I am. I blink, therefore I was.","René Descartes"),
            ("Beauty is in the eye of the beholder. So is your continued fucking existence.","Plato"),
            ("Never turn your back on those who love you, particularly those who lack functioning arms.","Mother Teresa"),
            ("Out of sight, out of mind. Out of mind, out of skull.","Plato"),
            ("The eyes are the window to the soul. Closing them is the window to unemployment.","William Shakespeare"),
            ("Don't cry because it's over. Smile because your eyelids are no longer necessary.","Dr. Seuss"),
            ("You can lead a horse to water, but you cannot make your incompetent coworker watch the fucking Coilhead.","Anonymous"),
            ("There is nothing permanent except change, and apparently that thing's erection for eye contact.","Heraclitus"),
            ("In the blink of an eye, everything can change. Including the structural integrity of your neck.","Marcus Aurelius"),
        },
        [Role.Thumper]=new[]{
            ("It is not the strongest of the species that survives, but the one that can turn a fucking corner.","Charles Darwin"),
            ("An object in motion stays in motion until it eats your ass.","Isaac Newton"),
            ("Float like a butterfly, sting like a freight train.","Muhammad Ali"),
            ("Slow and steady wins the race, provided the race has several ninety-degree turns.","Aesop"),
            ("Run, you fat bitch.","Gandalf"),
            ("The shortest distance between two points is a straight line through your rib cage.","Pythagoras"),
            ("Life moves pretty fast. If you don't stop and look around once in a while, neither will the Thumper.","Ferris Bueller"),
            ("The journey of a thousand miles begins with whatever the fuck that noise was.","Lao Tzu"),
        },
        [Role.Masked]=new[]{
            ("When one door closes, another opens. Unfortunately, that was not a door.","Alexander Graham Bell"),
            ("Not all those who wander are lost. Some are just incredibly fucking gullible.","J.R.R. Tolkien"),
            ("Opportunity knocks. Sometimes it chews.","Thomas Edison"),
            ("Ask not what your country can do for you. Ask why your coworkers aren't doing shit.","John F. Kennedy"),
            ("Knock, and the door shall be opened unto you. Sometimes it shall eat unto you.","Jesus Christ"),
            ("When God closes a door, Satan installs a remarkably convincing alternative.","Pope Francis"),
            ("Fool me once, shame on you. Fool me twice, how the fuck did I fall for another door?","George W. Bush"),
            ("Do not judge a book by its cover. Do, however, judge a door by its suspicious lack of a handle.","Mark Twain"),
            ("The road to hell is paved with good intentions and improperly labeled fire exits.","Dante Alighieri"),
        },
        [Role.Hawk]=new[]{
            ("If man evolved from monkeys, why are monkeys still beating his ass?","Charles Darwin"),
            ("Apes together strong. Employee alone stupid.","Caesar"),
            ("There is no greater humiliation than losing an argument with a chicken.","Socrates"),
            ("Man is the most intelligent animal on Earth, yet here we are.","Charles Darwin"),
            ("United we stand, divided we get jumped by oversized poultry.","Abraham Lincoln"),
            ("It takes a village to raise a child. It takes three chickens to kill a grown man.","African Proverb"),
            ("Violence is never the answer, unless that motherfucker has a yield sign.","Mahatma Gandhi"),
            ("All animals are equal, but some animals are considerably more disrespectful than others.","George Orwell"),
        },
        [Role.Nutcracker]=new[]{
            ("Life is like a box of chocolates. Except this box has a twelve-gauge.","Forrest Gump"),
            ("Peace was never an option, but standing still certainly was.","Mahatma Gandhi"),
        },
    };
    struct Intro : INetworkSerializeByMemcpy {public int role; public ulong owner;}
    readonly Dictionary<ulong,(Role role,float due)> pending=new Dictionary<ulong,(Role,float)>();
    readonly System.Random quoteRng=new System.Random();
    const float RevealAt=6.6f, RevealDeadline=RevealAt+1.4f;
    float introStart=-100;
    bool showing;
    UnityEngine.UI.Image curtain;
    TextMeshProUGUI words,credit;
    void Prepare(P q, Role role){
        var id=q.actualClientId;
        pending[id]=(role,Now+RevealAt);
        var intro=new Intro{owner=id,role=(int)role};
        if(q==Me) BeginIntro(intro);
        else Send(Channel+"intro",id,intro);
    }
    void OnIntro(ulong sender,FastBufferReader reader){
        if(sender!=NetworkManager.ServerClientId || Net.IsHost || reader.Length-reader.Position<FastBufferWriter.GetWriteSize<Intro>()) return;
        reader.ReadValueSafe(out Intro intro);
        BeginIntro(intro);
    }
    void BeginIntro(Intro intro){
        if(!Me || !Me.isPlayerDead || Me.actualClientId!=intro.owner || !GameOn || Local()!=null || showing ||
            !quotes.TryGetValue((Role)intro.role,out var pool)) return;
        if(!overlay) MakeOverlay();
        if(!curtain){
            var rect=Place(overlay.transform,"ControllingCompany fade",Vector2.zero,Vector2.zero,Vector2.zero);
            rect.anchorMax=Vector2.one;
            curtain=rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            curtain.raycastTarget=false;
            TextMeshProUGUI Title(string name,float bottom,float top,float size){
                var box=Place(rect,name,new Vector2(.5f,.5f),Vector2.zero,Vector2.zero);
                box.anchorMin=new Vector2(.12f,bottom); box.anchorMax=new Vector2(.88f,top);
                var label=box.gameObject.AddComponent<TextMeshProUGUI>();
                label.raycastTarget=false; label.alignment=TextAlignmentOptions.Center;
                label.enableAutoSizing=true; label.fontSizeMin=13; label.fontSizeMax=size;
                return label;
            }
            words=Title("Last words",.43f,.63f,44);
            credit=Title("Attribution",.34f,.43f,24);
        }
        bool rare=easterRandom.Next(100)==0;
        if(rare) pool=rareLines;
        var pick=pool[quoteRng.Next(pool.Length)];
        words.text="<i>“"+pick.line+"”</i>";
        credit.text="—  "+pick.author;
        introStart=Now; revealStart=0; showing=true;
        curtain.gameObject.SetActive(true);
        DrawIntro();
    }
    void EndIntro(){
        showing=false;
        if(curtain) curtain.gameObject.SetActive(false);
    }
    void DrawIntro(){
        if(!showing) return;
        float t=Now-introStart;
        if(!curtain || !Me || !Me.isPlayerDead || !GameOn || t>=RevealDeadline+.5f){EndIntro();return;}
        float reveal=Local()!=null?Mathf.Max(RevealAt,revealStart):RevealDeadline;
        if(Local()==null && t<RevealDeadline) revealStart=t;
        if(t>=reveal+.5f){EndIntro();return;}
        float Ramp(float v)=>Mathf.SmoothStep(0,1,Mathf.Clamp01(v));
        curtain.color=new Color(0,0,0,Ramp(t/.45f)*(1-Ramp((t-reveal)/.5f)));
        float outAlpha=1-Ramp((t-(RevealAt-.42f))/.38f);
        words.color=new Color(1,.96f,.88f,Ramp((t-.32f)/.38f)*outAlpha);
        credit.color=new Color(1,.6f,.32f,Ramp((t-.64f)/.32f)*outAlpha);
    }
    float revealStart;
}
}
