using UnityEngine;

namespace CookiesShared
{
    // Render the selected map with the actual mesh once. No camera, cloned items or
    // extra scene objects. The projection is independent of how the item is held.
    internal static class IconRenderer
    {
        private const int Size = 128;

        internal static Texture2D Draw(Mesh mesh, Texture map, string type, bool gold, bool rotated = false,
            MeshFilter[] parts = null, Transform root = null, Bounds bounds = default)
        {
            Shader shader = Shader.Find("Unlit/Texture");
            if (!shader || !shader.isSupported) throw new System.NotSupportedException("Unlit texture shader unavailable.");
            UnityEngine.Rendering.CommandBuffer cmd = null;
            Material mat = null;
            RenderTexture rt = null;
            var prev = RenderTexture.active;
            Texture2D tex = null;
            try
            {
                cmd = new UnityEngine.Rendering.CommandBuffer();
                mat = new Material(shader);
                rt = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32);
                bool statue = parts != null && root;
                var b = statue ? bounds : mesh.bounds;
                bool gift = type == "GiftBox";
                bool sign = type.EndsWith("Sign");
                var scale = Vector3.one;
                var center = b.center;
                if (gift) scale.z = .3333f;
                var forward = gift ? new Vector3(-1, -1.5f, -.88f) :
                    sign ? new Vector3(1, -.08f, -.08f) : new Vector3(1, -.30f, -.54f);
                var rot = Quaternion.Inverse(Quaternion.LookRotation(forward, Vector3.forward));
                if (!gift) rot = Quaternion.AngleAxis(sign ? -22 : -44, Vector3.forward) * rot;
                // Crop some of the signpost to make the artwork legible at HUD size.
                if (sign) center.z += b.extents.z * .26f;
                float half = gift ? b.extents.x * 1.76f : b.extents.z * (sign ? .83f : 1.21f);
                if (statue)
                {
                    rot = Quaternion.Inverse(Quaternion.LookRotation(new Vector3(.6f, -.25f, -1), Vector3.up));
                    half = Mathf.Max(.01f, b.extents.magnitude * 1.04f);
                }
                else if (rotated)
                {
                    // RuntimeIcons applies the stage after the item's rotation and +90° yaw.
                    if (gift)
                    {
                        rot = Quaternion.Euler(-15, 0, 0) * Quaternion.Euler(-90, 110, -40);
                        half = b.extents.x * 1.48f;
                    }
                    else if (sign)
                    {
                        rot = Quaternion.Euler(0, 10, -40) * Quaternion.Euler(-90, 90, -160);
                        half = b.extents.z * .98f;
                        center = b.center + Vector3.forward * (b.extents.z * .105f);
                    }
                    else
                    {
                        rot = Quaternion.Euler(-30, 0, -40) * Quaternion.Euler(0, 140, 0)
                            * Quaternion.Euler(-90, 90, 0); // flashlight housing is a child mesh
                    }
                }
                var model = Matrix4x4.TRS(Vector3.zero, rot, scale)*Matrix4x4.Translate(-center);
                var view = Matrix4x4.Scale(new Vector3(1, 1, -1))*Matrix4x4.Translate(new Vector3(0, 0, half * 3f));
                var proj = Matrix4x4.Ortho(-half, half, -half, half, .01f, half * 6);
                mat.mainTexture = map;
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, Color.clear);
                cmd.SetViewProjectionMatrices(view, proj);
                if (statue)
                {
                    foreach (var part in parts)
                    {
                        if (!part || !part.sharedMesh) continue;
                        var partMesh = part.sharedMesh;
                        // A miniature's direct children already have the saved pose.
                        // Avoid rounding differences from the current hand or ship transform.
                        var t = part.transform;
                        var matrix = model * (t.parent == root
                            ? Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale)
                            : root.worldToLocalMatrix * t.localToWorldMatrix);
                        for (int i = 0; i < partMesh.subMeshCount; i++)
                            cmd.DrawMesh(partMesh, matrix, mat, i, 0);
                    }
                }
                else cmd.DrawMesh(mesh, model, mat, 0, 0);
                if (!statue && mesh.subMeshCount > 1)
                {
                    var properties = new MaterialPropertyBlock();
                    properties.SetTexture("_MainTex", Texture2D.whiteTexture);
                    cmd.DrawMesh(mesh, model, mat, 1, 0, properties);
                }
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = rt;
                tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true)
                {
                    name = "Cookies " + map.name,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear
                };
                tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                Finish(tex, gift, sign, gold, type == "YieldSign", rotated);
                tex.Apply(true, true);
                return tex;
            }
            catch
            {
                if (tex) UnityEngine.Object.Destroy(tex);
                throw;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt) RenderTexture.ReleaseTemporary(rt);
                cmd?.Release();
                if (mat) UnityEngine.Object.Destroy(mat);
            }
        }
        // A little contrast keeps the three faces distinct at inventory scale.
        private static void Finish(Texture2D tex, bool gift, bool sign, bool gold, bool yieldSign, bool rotated)
        {
            var pixels = tex.GetPixels32();
            const float unit = 1f / Size;
            for (int i = 0; i < pixels.Length; ++i)
            {
                var p = pixels[i];
                float x = (i % Size + .5f) * unit, y = (i / Size + .5f) * unit;
                if (sign && y < .055f) { pixels[i] = default; continue; }
                if (p.a < 40) continue;
                float light;
                if (gift && rotated)
                {
                    float lid = .64f + Mathf.Abs(x - .29f) * (x < .29f ? .55f : .095f);
                    light = y >= lid ? 1.07f : x < .29f ? .72f : .95f;
                    if (y < lid && y > lid - .027f) light *= .79f;
                    if (gold) light += .16f * Mathf.Max(0, 1 - 8 * Mathf.Abs(x - .42f*y - .20f));
                }
                else if (gift)
                {
                    float lid = .466f + (x < .58f ? (.58f - x) * .36f : (x - .58f) * .46f);
                    light = y >= lid ? 1.06f : x < .58f ? .94f : .70f;
                    if (y < lid - .10f && y > lid - .115f) light *= .87f;
                    if (gold) light += .14f * Mathf.Max(0, 1 - 8 * Mathf.Abs(x - .42f*y - .08f));
                }
                else if (!sign)
                {
                    float across = (y - x) * 2.35f;
                    light = .88f + .3f * across - .4f * across * across +
                        .24f * Mathf.Max(0, 1 - 5 * Mathf.Abs(across - .36f));
                    if (p.r == 255 && p.g == 255 && p.b == 255) light = 1;
                }
                else light = 1.07f;
                pixels[i] = new Color32(Channel(p.r, light), Channel(p.g, light), Channel(p.b, light), 255);
            }
            // A thin outline stays visible against both dark corridors and snow.
            for (int i = Size; i < pixels.Length - Size; i++)
            {
                if (pixels[i].a < 40 && (pixels[i-1].a == 255 || pixels[i+1].a == 255 ||
                    pixels[i+Size].a == 255 || pixels[i-Size].a == 255))
                    pixels[i] = new Color32(31, 21, 29, 210);
            }
            // Keep the highlights on the rim and clear of the lettering.
            if (gold && sign)
            {
                if (rotated && yieldSign)
                {
                    Glint(pixels, 87, 115, 8);
                    Glint(pixels, 107, 94, 7);
                    Glint(pixels, 73, 81, 5);
                }
                else if (rotated)
                {
                    Glint(pixels, 60, 106, 9);
                    Glint(pixels, 104, 78, 7);
                    Glint(pixels, 66, 63, 5);
                }
                else if (yieldSign)
                {
                    Glint(pixels, 59, 114, 9);
                    Glint(pixels, 100, 95, 7);
                    Glint(pixels, 66, 70, 5);
                }
                else
                {
                    Glint(pixels, 48, 109, 10);
                    Glint(pixels, 104, 75, 8);
                    Glint(pixels, 66, 50, 6);
                }
            }
            else if (gold)
            {
                Glint(pixels, 33, 80, 11);
                Glint(pixels, 104, 52, 8);
                Glint(pixels, 83, 104, 6);
            }
            tex.SetPixels32(pixels);
        }

        private static byte Channel(byte c, float light) => (byte)Mathf.Clamp(c * light, 0, 255);

        private static void Glint(Color32[] pixels, int cx, int cy, int radius)
        {
            for (int y = -radius; y <= radius; ++y)
            for (int x = -radius; x <= radius; ++x)
            {
                float edge = (Mathf.Abs(x) * 1.18f + Mathf.Abs(y) + Mathf.Abs(x * y) * 1.35f) / radius;
                int i = (cy+y) * Size + cx+x;
                if (edge <= 1) pixels[i] = new Color32(255, 255, 240, 255);
                else if (edge < 1.65f && pixels[i].a == 255)
                    pixels[i] = Color32.Lerp(pixels[i], new Color32(255, 244, 157, 255), .5f);
            }
        }
    }
}
