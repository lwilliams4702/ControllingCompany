using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TMPro;
using UnityEngine;
using P=GameNetcodeStuff.PlayerControllerB;

namespace ControllingCompany {
internal static class PersonalBadge {
    const string fingerprint="";
    static ulong matched;
    static P wearer;
    static MeshRenderer original;
    static Texture2D lettering;
    static bool oldHidden;
    static float nextScan;
    static GameObject panel;

    static bool Matches(ulong id){
        if(id==0) return false;
        if(matched!=0) return matched==id;
        using(var sha=SHA256.Create()){
            var data=Encoding.ASCII.GetBytes("ControllingCompany.badge."+id.ToString(CultureInfo.InvariantCulture));
            if(Convert.ToBase64String(sha.ComputeHash(data))!=fingerprint) return false;
        }
        matched=id;return true;
    }
    internal static void Clear(){
        if(original) original.forceRenderingOff=oldHidden;
        if(panel) UnityEngine.Object.Destroy(panel);

        if(lettering) UnityEngine.Object.Destroy(lettering);
        original=null;panel=null;lettering=null;wearer=null;
    }
    static Texture2D MakePatch(){
        // A single opaque fabric patch avoids TMP highlights and depth overlap.
        string[] rows={
            "11110 00000 00001 00001 00000",
            "10001 00000 00001 00001 00000",
            "10001 01110 01101 01101 10001",
            "10001 00001 10011 10011 10001",
            "10001 01111 10001 10001 10001",
            "10001 10001 10001 10001 01111",
            "11110 01111 01111 01111 00001",
            "00000 00000 00000 00000 01110"
        };
        var tex=new Texture2D(35,12,TextureFormat.RGBA32,false);
        tex.filterMode=FilterMode.Point;tex.wrapMode=TextureWrapMode.Clamp;
        for(int y=0;y<12;y++)for(int x=0;x<35;x++){
            bool ink=y>=2 && y<10 && x>=3 && x<32 && rows[9-y][x-3]=='1';
            tex.SetPixel(x,y,ink?new Color(1,.83f,.4f):new Color(.045f,.055f,.07f));
        }
        tex.Apply();return tex;
    }
    static bool failed;
    internal static void Refresh(HUDManager __instance){
        if(failed) return;
        try{Draw(__instance);}catch(Exception err){failed=true;Clear();Debug.LogWarning("ControllingCompany Personal Badge: "+err.Message);}
    }
    static void Draw(HUDManager hud){
        var r=StartOfRound.Instance;
        var net=GameNetworkManager.Instance;
        var me=net?net.localPlayerController:null;
        if(!r || !me || r.allPlayerScripts==null){if(panel || wearer) Clear();return;}
        if(!wearer && panel) Clear();
        if(wearer && (wearer.playerSteamId!=matched || wearer.disconnectedMidGame)) Clear();
        if(!wearer && Time.unscaledTime>=nextScan){
            nextScan=Time.unscaledTime+1;
            foreach(var p in r.allPlayerScripts)
                if(p && !p.disconnectedMidGame && Matches(p.playerSteamId)){wearer=p;break;}
        }
        if(!wearer) return;
        if(wearer==me){
            if(hud.playerLevelText && string.Equals(hud.playerLevelText.text?.Trim(),"Boss",StringComparison.OrdinalIgnoreCase))
                hud.playerLevelText.text="Daddy";
            return;
        }
        var badge=wearer.playerBadgeMesh;
        if(!badge || !badge.sharedMesh || !badge.TryGetComponent<MeshRenderer>(out var mr)) return;
        if(original && original!=mr){Clear();return;}
        var cam=r.activeCamera;
        bool visible=cam && mr.enabled && badge.gameObject.activeInHierarchy && wearer.isPlayerControlled && !wearer.isPlayerDead;
        if(!visible){
            if(panel) panel.SetActive(false);
            if(original) original.forceRenderingOff=oldHidden;
            return;
        }
        if(!panel){
            original=mr;oldHidden=mr.forceRenderingOff;
            panel=new GameObject("ControllingCompany personal title",typeof(RectTransform),typeof(Canvas));
            panel.layer=mr.gameObject.layer;
            panel.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            ((RectTransform)panel.transform).sizeDelta=new Vector2(35,12);
            var label=new GameObject("Daddy",typeof(RectTransform),typeof(UnityEngine.UI.RawImage));
            label.layer=panel.layer;label.transform.SetParent(panel.transform,false);
            var image=label.GetComponent<UnityEngine.UI.RawImage>();
            image.rectTransform.sizeDelta=new Vector2(35,12);
            image.raycastTarget=false;
            image.texture=lettering=MakePatch();
        }
        original.forceRenderingOff=true;
        panel.SetActive(true);
        var size=mr.bounds.size;
        panel.transform.localScale=Vector3.one*(Mathf.Clamp(Mathf.Max(size.x,size.y,size.z),.15f,.24f)/35);
        panel.transform.SetPositionAndRotation(mr.bounds.center-cam.transform.forward*.025f,cam.transform.rotation);
    }
}
}
