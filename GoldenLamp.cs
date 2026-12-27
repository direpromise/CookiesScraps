using System.Collections.Generic;
using CookiesShared;
using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesScraps
{
    internal sealed class GoldenLamp : MonoBehaviour
    {
        private static readonly Skin Small = new Skin { Type="Flashlight", Name="Golden Flashlight" };
        private static readonly Skin Pro = new Skin { Type="ProFlashlight", Name="Golden Pro-flashlight" };
        private static readonly ulong Key=VariantRoll.Hash("CookiesScraps.GoldenLight");
        private static readonly Color Warm=new Color(1f,.80f,.43f);
        private static Texture2D gunPreview;
        private FlashlightItem lamp;
        // Two lamps can briefly share one player's helmet during a slot change.
        private static readonly Dictionary<Light,GoldenLamp> helmets = new Dictionary<Light,GoldenLamp>();
        private Light helmet;
        private Color beforeHelmet, bulb, spill;
        private GoldMotes dust;

        // Equipment shares a price. A stable-price roll would gild every light of one type at once.
        internal static Skin Roll(string type, ulong id)
        {
            var style=type=="Flashlight"?Small:type=="ProFlashlight"?Pro:null;
            return style!=null && VariantRoll.Pick(0,id,Key,0,100)==0 ? style:null;
        }
        internal static bool Special(Skin skin) => skin==Small || skin==Pro;
        internal static void Prepare(Skin skin,Texture map)
        {
            if (!skin.Map && map && SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Null)
            {
                try { skin.Map=GoldenShotgun.Gild(map,Vector2.one,Vector2.zero,false); }
                catch (System.Exception ex) { CookiesShared.ClientRuntime.WarnOnce("Gold light texture unavailable.", ex); }
            }
        }
        internal static void Polish(MaterialPropertyBlock block)
        {
            block.SetColor("_BaseColor",Color.white);
            block.SetFloat("_Metallic",.82f);
            block.SetFloat("_Smoothness",.88f);
            block.SetFloat("_AlbedoAffectEmissive",1f);
            block.SetColor("_EmissiveColor",new Color(1.11f,.94f,.63f));
        }
        internal void Bind(FlashlightItem item)
        {
            lamp=item;
            if (lamp.flashlightBulb) bulb=lamp.flashlightBulb.color;
            if (lamp.flashlightBulbGlow) spill=lamp.flashlightBulbGlow.color;
            OnEnable();
        }
        private void OnEnable()
        {
            if (!lamp) return;
            if (lamp.flashlightBulb) lamp.flashlightBulb.color=Warm;
            if (lamp.flashlightBulbGlow) lamp.flashlightBulbGlow.color=Warm;
        }
        private void Restore()
        {
            if (!ReferenceEquals(helmet,null) && helmets.TryGetValue(helmet, out var owner) && owner==this)
            {
                helmets.Remove(helmet);
                if (helmet && helmet.color==Warm) helmet.color=beforeHelmet;
            }
            helmet=null;
        }
        private void OnDisable()
        {
            Restore();
            if (dust) dust.Hide();
            if (!lamp) return;
            if (lamp.flashlightBulb && lamp.flashlightBulb.color==Warm) lamp.flashlightBulb.color=bulb;
            if (lamp.flashlightBulbGlow && lamp.flashlightBulbGlow.color==Warm) lamp.flashlightBulbGlow.color=spill;
        }
        private void LateUpdate()
        {
            if (!lamp || !lamp.IsSpawned)
            {
                Restore();
                if (dust) dust.Hide();
                return;
            }
            var owner=lamp.playerHeldBy;
            Light next=lamp.isBeingUsed && lamp.usingPlayerHelmetLight && owner && owner==CookiesShared.ClientRuntime.Local &&
                (owner.pocketedFlashlight==lamp || owner.currentlyHeldObjectServer==lamp) ? owner.helmetLight : null;
            if (helmet!=next)
            {
                Restore(); helmet=next;
                if (helmet)
                {
                    beforeHelmet=helmets.TryGetValue(helmet,out var previous) && previous && helmet.color==Warm
                        ? previous.beforeHelmet : helmet.color;
                    helmets[helmet]=this;
                    helmet.color=Warm;
                }
            }
            var light=helmet?helmet:lamp.flashlightBulb;
            if (!lamp.isBeingUsed || !light || !light.isActiveAndEnabled || !CookiesScrapsBase.Dust.Value)
            {
                if (dust) dust.Hide();
                return;
            }
            if (!dust) dust=GoldMotes.Create(transform);
            dust.Beam(light.transform,lamp.NetworkObjectId);
        }

        internal static void Gallery()
        {
            var entries=new List<CollectionPanel.Entry>();
            foreach (var group in CookiesScrapsBase.Groups.Values)
            {
                string type=group.Type;
                var prefab=VariantHotbar.Prefab(type);
                MeshFilter filter=null;
                Texture source=null;
                if (prefab)
                {
                    foreach (var r in prefab.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        foreach (var mat in r.sharedMaterials)
                        {
                            if (!mat || !mat.HasProperty("_BaseColorMap")) continue;
                            var map=mat.GetTexture("_BaseColorMap");
                            if (!map || map.name!=group.OriginalMap) continue;
                            filter=r.GetComponent<MeshFilter>();source=map;break;
                        }
                        if (filter) break;
                    }
                }
                string family=type.EndsWith("Sign")?"Signs":"Flashlights";
                foreach(var skin in group.Skins)
                    entries.Add(VariantHotbar.ModelCard(skin.Name,family,type,skin.Map,filter));
                var rare=type=="StopSign"?GoldenSigns.Stop:type=="YieldSign"?GoldenSigns.Yield:type=="Flashlight"?Small:Pro;
                if (Special(rare)) Prepare(rare,source); else GoldenSigns.Prepare(rare,source);
                var card=VariantHotbar.ModelCard(rare.Name,"Golden",type,rare.Map,filter);
                entries.Add(card);
            }
            var gun=VariantHotbar.Prefab("Shotgun");
            if (!gunPreview && gun && gun.TryGetComponent<ShotgunItem>(out var shot) && shot.itemProperties)
            {
                var sprite=shot.itemProperties.itemIcon;
                if (sprite)
                {
                    var tex=sprite.texture;
                    var rect=sprite.textureRect;
                    gunPreview=GoldenShotgun.Gild(tex,new Vector2(rect.width/tex.width,rect.height/tex.height),
                        new Vector2(rect.x/tex.width,rect.y/tex.height),true);
                }
            }
            entries.Add(VariantHotbar.Preview("Golden Shotgun","Golden",gunPreview));
            CollectionPanel.Open("CookiesScraps   /   Designs",entries);
        }
        internal static void ResetLights()
        {
            foreach (var entry in helmets)
                if (entry.Key && entry.Value && entry.Key.color==Warm) entry.Key.color=entry.Value.beforeHelmet;
            helmets.Clear();
        }
        internal static void Release()
        {
            ResetLights();
            if (Small.Map) Destroy(Small.Map);
            if (Pro.Map) Destroy(Pro.Map);
            if (gunPreview) Destroy(gunPreview);
        }
    }

    // A single tiny billboard mesh per active gold light or reloading gun.
    internal sealed class GoldMotes : MonoBehaviour
    {
        private const int Count=12;
        private Mesh mesh;
        private MeshRenderer draw;
        private Vector3[] points;
        private float start;
        private double next;
        private Transform hinge;
        internal static GoldMotes Create(Transform parent)
        {
            var go=new GameObject("Gold motes");
            go.transform.SetParent(parent,false);
            var fx=go.AddComponent<GoldMotes>();
            fx.enabled=false;
            fx.points=new Vector3[Count*4];
            fx.mesh=new Mesh {name="Gold sparks"};
            fx.mesh.MarkDynamic();
            var indices=new int[Count*6];
            for(int i=0;i<Count;i++)
            {
                int p=i*4,j=i*6;
                indices[j]=p;indices[j+1]=p+1;indices[j+2]=p+2;
                indices[j+3]=p;indices[j+4]=p+2;indices[j+5]=p+3;
            }
            fx.mesh.vertices=fx.points;fx.mesh.triangles=indices;
            go.AddComponent<MeshFilter>().sharedMesh=fx.mesh;
            fx.draw=go.AddComponent<MeshRenderer>();
            fx.draw.sharedMaterial=Midas.Shine;
            fx.draw.receiveShadows=false;fx.draw.shadowCastingMode=ShadowCastingMode.Off;
            fx.draw.enabled=false;
            return fx;
        }
        internal void Hide(){if(draw && draw.enabled)draw.enabled=false;}
        internal void Beam(Transform light,ulong key)
        {
            var net=Unity.Netcode.NetworkManager.Singleton;
            double clock=net && net.IsListening?net.ServerTime.Time:Time.timeAsDouble;
            Draw(light,(float)(clock%256)+(key%23),false);
        }
        internal void Burst(Transform joint)
        {
            hinge=joint;start=Time.unscaledTime;next=0;enabled=true;
        }
        private void LateUpdate()
        {
            float life=(Time.unscaledTime-start)/.21f;
            if (life>=1 || !hinge) {Hide();enabled=false;return;}
            Draw(hinge,life,true);
        }
        private void Draw(Transform source,float t,bool burst)
        {
            var round=StartOfRound.Instance;
            var cam=round?round.activeCamera:null;
            bool lite=CookiesScrapsBase.Performance.Value;
            if (!cam || (cam.transform.position-source.position).sqrMagnitude>(lite?64:225)) {Hide();return;}
            if (Time.unscaledTimeAsDouble<next) return;
            next=Time.unscaledTimeAsDouble+(lite?.055:.025);
            var world=transform.worldToLocalMatrix;
            Vector3 right=world.MultiplyVector(cam.transform.right),up=world.MultiplyVector(cam.transform.up);
            var origin=source.position;
            int n=lite?Count/2:Count;
            for(int i=0;i<n;i++)
            {
                float a=i*2.4f;
                float d=Mathf.Repeat(i*.618f+t*.25f,1);
                float radius=burst?.22f*t:(.04f+d*.28f);
                float spin=burst?a:a+Mathf.Sin(t+i)*.48f;
                Vector3 offset=new Vector3(Mathf.Cos(spin)*radius,Mathf.Sin(spin)*radius,burst?0:.23f+1.55f*d);
                if (burst) offset.y+=.15f*t-.09f*t*t;
                Vector3 center=world.MultiplyPoint3x4(origin+source.rotation*offset);
                float size=burst?.012f*(1-t):.004f*Mathf.Sin(d*Mathf.PI)*(.6f+.4f*Mathf.Cos(i+t*6));
                points[i*4]=center+up*size;points[i*4+1]=center+right*size;
                points[i*4+2]=center-up*size;points[i*4+3]=center-right*size;
            }
            if(n<Count)System.Array.Clear(points,4*n,4*(Count-n));
            mesh.vertices=points;
            if(!draw.enabled) draw.enabled=true;
        }
        private void OnDestroy(){ if(mesh) Destroy(mesh); }
    }
}
