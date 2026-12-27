using System;
using CookiesShared;
using UnityEngine;

namespace CookiesScraps
{
    internal static class GoldenSigns
    {
        internal static readonly Skin Stop = new Skin { Type = "StopSign", Name = "Golden Stop Sign" };
        internal static readonly Skin Yield = new Skin { Type = "YieldSign", Name = "Golden Yield Sign" };
        private static readonly ulong StopKey = VariantRoll.Hash("GoldenStopSign");
        private static readonly ulong YieldKey = VariantRoll.Hash("GoldenYieldSign");

        // Independent of presets, local spawn order, and Unity's random number stream.
        internal static Skin Roll(string type, int price, ulong seed)
        {
            bool stop = type == "StopSign";
            if (!stop && type != "YieldSign") return null;
            if (VariantRoll.Pick(price, seed, stop ? StopKey : YieldKey, 0, 100) != 0) return null;
            return stop ? Stop : Yield;
        }

        internal static bool IsGold(GrabbableObject item)
        {
            if (!item || !item.itemProperties || !(item is Shovel)) return false;
            string type = item.itemProperties.name;
            return (type == "StopSign" || type == "YieldSign") &&
                Roll(type, VariantMemory.RollValue(item), VariantMemory.Get(item)) != null;
        }

        internal static bool Special(Skin skin) => skin == Stop || skin == Yield;

        // Sample the installed game's albedo once per sign type. Preserve its
        // actual lettering, outline, wear and post. No exported game art in the mod.
        internal static void Prepare(Skin skin, Texture source)
        {
            if (skin.Map || !source || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            bool stop = skin == Stop;
            int w = Mathf.Min(1024, source.width), h = Mathf.Min(1024, source.height);
            var active = RenderTexture.active;
            RenderTexture rt = null;
            Texture2D map = null;
            try
            {
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                map = new Texture2D(w, h, TextureFormat.RGBA32, true);
                map.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var colors = map.GetRawTextureData<Color32>();
                // Derive a small diagonal foil ramp once, outside the pixel loop.
                var ramp = new Color32[3 * (w + h)];
                for (int i = 0; i < w + h; i++)
                {
                    float phase = i * 21f / w;
                    float t = .5f + .5f * Mathf.Cos(phase);
                    float shine = Mathf.Pow(t, 12f);
                    // Use the stock print mask in both directions. The warm ship
                    // lights turn orange midtones red, so keep the face yellow
                    // and let a darker gold edge carry the lettering contrast.
                    var face = new Color32((byte)(184 + 71*t), (byte)(134 + 81*t + 36*shine),
                        (byte)(21 + 48*t + 119*shine), 255);
                    var stamp = new Color32((byte)(71 + 34*t + 24*shine),
                        (byte)(44 + 19*t + 18*shine), (byte)(3 + 8*t), 255);
                    ramp[i * 3] = stop ? face : stamp;
                    ramp[i * 3 + 1] = stop ? stamp : face;
                    ramp[i * 3 + 2] = new Color32((byte)(163 + 92*t),
                        (byte)(115 + 77*t + 45*shine), (byte)(20 + 45*t + 109*shine), 255);
                }
                for (int y = 0; y < h; ++y)
                {
                    int row = y*w;
                    int offset = stop ? h - 1 - y : y;
                    for (int x = 0; x < w; ++x)
                    {
                        var c = colors[row+x];
                        int j = 3*(x + offset);
                        // The post has two gray facets. Black YIELD print is on the face.
                        if (c.r < 165 && c.r > 32 && Math.Abs(c.r-c.b) < 18)
                        {
                            var metal = ramp[j+2];
                            int light = c.r < 80 ? 180 : 255;
                            colors[row+x] = new Color32((byte)(metal.r*light/255), (byte)(metal.g*light/255), (byte)(metal.b*light/255), c.a);
                        }
                        else
                        {
                            int mask = stop ? c.g : c.r;
                            var lo = ramp[j]; var hi = ramp[j+1];
                            colors[row+x] = new Color32((byte)(lo.r+(hi.r-lo.r)*mask/255),
                                (byte)(lo.g+(hi.g-lo.g)*mask/255), (byte)(lo.b+(hi.b-lo.b)*mask/255), c.a);
                        }
                    }
                }
                // Also selects the existing hotbar renderer's golden sparkles.
                map.name = "Cookies gold foil";
                map.Apply(true, true);
                skin.Map = map;
            }
            catch (Exception ex)
            {
                if (map) UnityEngine.Object.Destroy(map);
                Debug.LogWarning("[CookiesScraps] Gold map unavailable. " + ex.Message);
            }
            finally
            {
                RenderTexture.active = active;
                if (rt) RenderTexture.ReleaseTemporary(rt);
            }
        }

        internal static void Release()
        {
            if (Stop.Map) UnityEngine.Object.Destroy(Stop.Map);
            if (Yield.Map) UnityEngine.Object.Destroy(Yield.Map);
            Stop.Map = Yield.Map = null;
            SignGlitter.Release();
        }
    }
}
