using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using CookiesShared;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesScraps
{
    internal sealed class GoldenShotgun : MonoBehaviour
    {
        private static readonly ulong Key = VariantRoll.Hash("CookiesScraps.GoldenShotgun");
        private static readonly int BaseMap = Shader.PropertyToID("_BaseColorMap");
        private static Texture2D finish;
        private static Sprite icon, iconSource;
        private static bool warned;

        // All v81 Nutcracker guns are $60. A price-based roll would turn the
        // entire level gold or none of it. Ownership, ammo and map seed can change.
        internal static bool Roll(ulong id) => VariantRoll.Pick(0, id, Key, 0, 100) == 0;
        internal static bool IsGold(ShotgunItem gun) => gun && gun.IsSpawned && Roll(gun.NetworkObjectId);

        internal static void Install(Harmony harmony, ManualLogSource log)
        {
            ClientRuntime.Hook(harmony, log, typeof(ShotgunItem), "ReloadGunEffectsServerRpc",
                typeof(GoldenShotgun), nameof(LocalReload), signature: new[] { typeof(bool) });
            ClientRuntime.Hook(harmony, log, typeof(ShotgunItem), "ReloadGunEffectsClientRpc",
                typeof(GoldenShotgun), nameof(RemoteReload), signature: new[] { typeof(bool) });
            ClientRuntime.Hook(harmony, log, typeof(ShotgunItem), "ShootGun", typeof(GoldenShotgun),
                nameof(Fired), true, new[] { typeof(Vector3), typeof(Vector3) });
            ClientRuntime.Hook(harmony, log, typeof(GrabbableObject), "EquipItem", typeof(GoldenShotgun),
                nameof(Equipped), signature: Type.EmptyTypes);
            ClientRuntime.Hook(harmony, log, typeof(ShotgunItem), nameof(ShotgunItem.DiscardItem),
                typeof(Midas), nameof(Midas.ForgetGun), true, Type.EmptyTypes);
        }

        private static void Equipped(GrabbableObject __instance)
        {
            if (__instance is ShotgunItem gun && gun && gun.IsSpawned && !VariantHotbar.TakingPhoto(gun.itemProperties))
                Apply(gun);
        }

        // Vanilla calls ShootGun once on the shooter and once per observer.
        // No extra network messages, casts for damage, or changes to the shot.
        private static void Fired(ShotgunItem __instance, Vector3 __0, Vector3 __1)
        {
            if (!__instance || !__instance.IsSpawned) return;
            try
            {
                bool golden = IsGold(__instance);
                Midas.Shot(__instance, __0, __1, golden);
                if (!golden) return;
                if (CookiesScrapsBase.Tracers.Value) GoldTracers.Show(__instance, __0, __1);
                // Keep both PlayOneShot calls together, after any first-use tracer setup.
                ShotgunSound.Play(__instance.gunShootAudio);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void Warn(Exception e)
        {
            if (warned) return;
            warned = true;
            ClientRuntime.WarnOnce("Shotgun effect unavailable.", e);
        }

        internal static void Attach(ShotgunItem gun)
        {
            if (!gun.IsSpawned || VariantHotbar.TakingPhoto(gun.itemProperties))
            {
                if (gun.isActiveAndEnabled) gun.StartCoroutine(WaitForSpawn(gun));
                return;
            }
            Apply(gun);
        }

        private static IEnumerator WaitForSpawn(ShotgunItem gun)
        {
            yield return VariantHotbar.WaitForAppearance(gun);
            if (gun && gun.IsSpawned) Apply(gun);
        }

        private static void Apply(ShotgunItem gun)
        {
            if (!IsGold(gun) || gun.TryGetComponent<GoldenShotgun>(out _)) return;
            try { gun.gameObject.AddComponent<GoldenShotgun>().Wrap(gun); }
            catch (Exception ex) { Warn(ex); }
        }

        private static Texture2D shellGold;
        private static AudioClip chime;
        private float nextReload;
        private GoldMotes sparks;

        private static void LocalReload(ShotgunItem __instance, bool __0)
        {
            if (!__0 && __instance && __instance.IsOwner && __instance.playerHeldBy &&
                __instance.playerHeldBy == ClientRuntime.Local) Close(__instance);
        }
        private static void RemoteReload(ShotgunItem __instance, bool __0)
        {
            // Remote reloads are spatial world effects, never local input or HUD.
            if (!__0 && __instance && !__instance.IsOwner && __instance.isHeld &&
                ClientRuntime.Playing(__instance.playerHeldBy) && __instance.playerHeldBy != ClientRuntime.Local &&
                __instance.playerHeldBy.currentlyHeldObjectServer == __instance) Close(__instance);
        }

        private static void Close(ShotgunItem gun)
        {
            // A listen server can enter the RPC wrapper twice on one reload.
            if (!gun.IsSpawned || !gun.TryGetComponent<GoldenShotgun>(out var view) ||
                Time.unscaledTime < view.nextReload) return;
            view.nextReload=Time.unscaledTime+.24f;
            try
            {
                var volume=CookiesScrapsBase.ReloadVolume.Value;
                if (gun.gunAudio && volume>0)
                {
                    if (!chime) chime=Chime();
                    gun.gunAudio.PlayOneShot(chime,volume);
                }
                if (CookiesScrapsBase.ReloadSpark.Value)
                {
                    if (!view.sparks) view.sparks=GoldMotes.Create(gun.transform);
                    view.sparks.Burst(view.barrel ? view.barrel : gun.transform);
                }
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static AudioClip Chime()
        {
            const int hz=32000;
            var data=new float[9600];
            for (int i=0;i<data.Length;i++)
            {
                float t=i/(float)hz, p=t*2f*Mathf.PI;
                float strike=Mathf.Sin(p*1840f)+.56f*Mathf.Sin(p*3127f)+.37f*Mathf.Sin(p*4920f);
                float latch=t>.042f ? Mathf.Sin((t-.042f)*5820f)*Mathf.Exp(-75*(t-.042f)):0;
                data[i]=.43f*(strike*Mathf.Exp(-21*t)+latch)*Mathf.Clamp01((data.Length-i)/320f);
            }
            var clip=AudioClip.Create("CookiesScraps/Gold latch",data.Length,1,hz,false);
            clip.SetData(data,0);
            return clip;
        }

        private Transform barrel;
        private Vector3 tip;
        private ScanNodeProperties scan;
        private string oldName;
        private const string Title = "Golden Shotgun";

        private void Wrap(ShotgunItem gun)
        {
            scan = gun.GetComponentInChildren<ScanNodeProperties>(true);
            if (scan)
            {
                oldName = scan.headerText;
                CookiesScrapsBase.ShowNames.SettingChanged += Rename;
                Rename(null, null);
            }
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            var block = new MaterialPropertyBlock();
            foreach (var r in gun.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Only the cartridges on this animated gun, never loose ammunition.
                bool shell = r.name.StartsWith("ShotgunShell", StringComparison.Ordinal);
                if (!shell && r.gameObject.layer != 6) continue;
                var mat = r.sharedMaterial;
                if (!mat || !mat.HasProperty(BaseMap)) continue;
                var map = mat.GetTexture(BaseMap);
                if (shell)
                {
                    r.GetPropertyBlock(block, 0);
                    if (map)
                    {
                        if (!shellGold) shellGold = Gild(map, Vector2.one, Vector2.zero, false);
                        block.SetTexture(BaseMap,shellGold);
                    }
                    GoldenLamp.Polish(block);
                    r.SetPropertyBlock(block,0);
                    continue;
                }
                if (!map || map.name != "ShotgunTexB") continue;
                if (r.name == "GunBarrel") FindTip(r, gun);
                if (!finish) finish = Gild(map, Vector2.one, Vector2.zero, false);
                r.GetPropertyBlock(block, 0);
                if (block.isEmpty) r.GetPropertyBlock(block);
                block.SetTexture(BaseMap, finish);
                block.SetColor("_BaseColor", Color.white);
                block.SetFloat("_Metallic", .87f);
                block.SetFloat("_Smoothness", .86f);
                block.SetFloat("_AlbedoAffectEmissive", 1f);
                block.SetColor("_EmissiveColor", new Color(1.13f, 1.13f, .91f));
                r.SetPropertyBlock(block, 0);
            }
            VariantHotbar.Refresh(gun);
        }

        // GunShootRayPoint sits near the grip on the remote model. Find the
        // far end of the barrel in mesh space so both rigs emit from the bore.
        private void FindTip(MeshRenderer renderer, ShotgunItem gun)
        {
            barrel = renderer.transform;
            var bounds = renderer.localBounds;
            var e = bounds.extents;
            var span = e.x > e.y && e.x > e.z ? Vector3.right * e.x :
                e.y > e.z ? Vector3.up * e.y : Vector3.forward * e.z;
            var back = gun.TryGetComponent<MeshRenderer>(out var stock) ? stock.bounds.center : gun.transform.position;
            var a = bounds.center + span;
            var b = bounds.center - span;
            tip = (barrel.TransformPoint(a)-back).sqrMagnitude > (barrel.TransformPoint(b)-back).sqrMagnitude ? a : b;
        }

        internal static Vector3 Muzzle(ShotgunItem gun, Vector3 fallback)
        {
            if (gun.TryGetComponent<GoldenShotgun>(out var view) && view.barrel)
            {
                var at = view.barrel.TransformPoint(view.tip);
                if ((at - fallback).sqrMagnitude < 6.25f) return at;
            }
            var ray = gun.shotgunRayPoint;
            return ray && (ray.position - fallback).sqrMagnitude < 4f ? ray.position : fallback;
        }

        private void Rename(object sender, EventArgs args)
        {
            if (scan && (scan.headerText == oldName || scan.headerText == Title))
                scan.headerText = CookiesScrapsBase.ShowNames.Value ? Title : oldName;
        }

        private void OnDestroy()
        {
            CookiesScrapsBase.ShowNames.SettingChanged -= Rename;
            if (scan && scan.headerText == Title) scan.headerText = oldName;
        }

        // Tint a private copy of the installed art. Its original shadows, wood
        // grain, engravings, surface wear and transparent outline stay visible.
        internal static Texture2D Gild(Texture source, Vector2 scale, Vector2 offset, bool hud)
        {
            int w = Mathf.Max(1, Mathf.RoundToInt(source.width * scale.x));
            int h = Mathf.Max(1, Mathf.RoundToInt(source.height * scale.y));
            var active = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D result = null;
            try
            {
                Graphics.Blit(source, rt, scale, offset);
                RenderTexture.active = rt;
                result = new Texture2D(w, h, TextureFormat.RGBA32, !hud)
                {
                    name = "Cookies shotgun gold", filterMode = source.filterMode, wrapMode = source.wrapMode
                };
                result.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var pixels = result.GetRawTextureData<Color32>();
                var ramp = new Color32[256];
                for (int i = 0; i < ramp.Length; i++)
                {
                    float t = Mathf.Pow(i / 255f, .48f);
                    var c = Color.Lerp(new Color(.21f,.087f,.012f), new Color(1f,.825f,.18f), t * 1.47f);
                    ramp[i] = Color.Lerp(c, new Color(1f,.985f,.72f), Mathf.Clamp01((t-.68f)*3.125f));
                }
                for (int i = 0; i < w*h; i++)
                {
                    Color32 raw = pixels[i];
                    var c = ramp[(raw.r * 3 + raw.g * 4 + raw.b) >> 3];
                    c.a = raw.a;
                    pixels[i] = c;
                }
                result.Apply(!hud, true);
                return result;
            }
            catch { if (result) Destroy(result); throw; }
            finally { RenderTexture.active = active; RenderTexture.ReleaseTemporary(rt); }
        }

        internal static Sprite Icon(GrabbableObject item)
        {
            if (!(item is ShotgunItem gun)) return TrophyItem.Icon(item);
            if (!IsGold(gun) || !gun.itemProperties.itemIcon || VariantHotbar.TakingPhoto(gun.itemProperties)) return null;
            var original = gun.itemProperties.itemIcon;
            if (icon && iconSource == original) return icon;
            var tex = original.texture;
            var rect = original.textureRect;
            var pixels = Gild(tex, new Vector2(rect.width / tex.width, rect.height / tex.height),
                new Vector2(rect.x / tex.width, rect.y / tex.height), true);
            try
            {
                icon = Sprite.Create(pixels, new Rect(0, 0, pixels.width, pixels.height),
                    new Vector2(.5f,.5f), original.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                iconSource = original;
                return icon;
            }
            catch { Destroy(pixels); throw; }
        }

        internal static void Clear()
        {
            // VariantHotbar owns the generated sprites.
            icon = iconSource = null;
            warned = false;
            GoldTracers.Clear();
        }

        internal static void Release()
        {
            ShotgunSound.Release();
            if (chime) Destroy(chime);
            if (shellGold) Destroy(shellGold);
            if (finish) Destroy(finish);
        }
    }
}
