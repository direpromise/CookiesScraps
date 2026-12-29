using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CookiesScraps
{
    // The housing and bulb are separate material slots on both vanilla flashlights.
    internal sealed class FlashlightMesh
    {
        private static readonly Dictionary<Texture, FlashlightMesh> designs = new Dictionary<Texture, FlashlightMesh>();
        private readonly bool pro, pumpkin;
        private Mesh mesh;
        private Texture2D carving;
        private Material shell;

        private FlashlightMesh(bool pro, bool pumpkin)
        {
            this.pro = pro;
            this.pumpkin = pumpkin;
        }

        internal static void Register(Texture2D art, bool pro, bool pumpkin, int icon)
        {
            art.wrapMode = TextureWrapMode.Clamp;
            art.mipMapBias = -0.65f;
            designs.Add(art, new FlashlightMesh(pro, pumpkin));
            CookiesShared.VariantHotbar.Register(art, pro ? "ProFlashlight" : "Flashlight", icon);
        }

        internal static FlashlightMesh For(Skin skin)
        {
            if (skin == null || !skin.Map || !designs.TryGetValue(skin.Map, out var design) ||
                skin.Type != (design.pro ? "ProFlashlight" : "Flashlight")) return null;
            return design;
        }

        internal Mesh Model => mesh ? mesh : (mesh = new Builder(pro, pumpkin).Build());

        // HDRP requires the emission keyword on the material. Share the masked
        // material, but keep the on/off color in the individual renderer's block.
        internal Material CarvedShell(Material source)
        {
            if (!pumpkin || shell) return shell;
            string mask = pro ? "JackProGlow.png" : "JackGlow.png";
            using (var stream = typeof(FlashlightMesh).Assembly.GetManifestResourceStream(mask))
            using (var reader = new BinaryReader(stream))
            {
                var bytes = reader.ReadBytes((int)stream.Length);
                carving = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                {
                    name = mask, wrapMode = TextureWrapMode.Clamp, mipMapBias = -.65f
                };
                if (!carving.LoadImage(bytes, true))
                {
                    UnityEngine.Object.Destroy(carving);
                    throw new InvalidDataException("Invalid carving mask " + mask);
                }
            }
            shell = new Material(source) { name = pro ? "Cookies Jack Pro" : "Cookies Jack" };
            shell.EnableKeyword("_EMISSIVE_COLOR_MAP");
            shell.SetTexture("_EmissiveColorMap", carving);
            shell.SetFloat("_AlbedoAffectEmissive", 0f);
            return shell;
        }

        internal static void Release()
        {
            foreach (var design in designs.Values)
            {
                if (design.mesh) UnityEngine.Object.Destroy(design.mesh);
                if (design.shell) UnityEngine.Object.Destroy(design.shell);
                if (design.carving) UnityEngine.Object.Destroy(design.carving);
            }
            designs.Clear();
        }

        // Local Z runs from the battery cap to the lens. The lower half of each
        // texture holds paint ramps, the upper half the waffle or carved face.
        private sealed class Builder
        {
            private const float Tau = (float)(2 * Math.PI);
            private readonly List<Vector3> points = new List<Vector3>(1750);
            private readonly List<Vector2> uv = new List<Vector2>(1750);
            private readonly List<int> body = new List<int>(8000);
            private readonly List<int> bulb = new List<int>(54);
            private readonly bool pro;
            private readonly float heel, rim;
            private readonly string name;

            private static float Sin(float a) => (float)Math.Sin(a);
            private static float Cos(float a) => (float)Math.Cos(a);
            private static Vector3 Axis(float a) => new Vector3(Cos(a), Sin(a), 0);
            private static Vector3 At(float a, float r, float z) => new Vector3(r * Cos(a), r * Sin(a), z);
            private static Vector2 Paint(int band, float shade) => new Vector2(shade, (band + .5f) / 32);

            private void Point(Vector3 position, Vector2 tex)
            {
                points.Add(position);
                uv.Add(tex);
            }

            private void Join(int n)
            {
                int start = points.Count - 2 * (n + 1);
                for (int a = start; a < start + n; ++a)
                {
                    int b = a + n + 1;
                    // Caps end in a single point.
                    if (points[a] != points[a+1])
                    {
                        body.Add(a); body.Add(a+1); body.Add(b);
                    }
                    if (points[b] != points[b+1])
                    {
                        body.Add(a+1); body.Add(b+1); body.Add(b);
                    }
                }
            }

            private void Band(int color, params (float z, float radius, float light)[] rows)
            {
                const int n = 16;
                for (int j = 0; j < rows.Length; ++j)
                {
                    var row = rows[j];
                    for (int i = 0; i <= n; ++i)
                    {
                        float a = Tau * i / n;
                        Point(At(a, row.radius, row.z), Paint(color, row.light + .06f * Cos(a * 3)));
                    }
                    if (j != 0) Join(n);
                }
            }

            // A sequence of cross sections around the cherry stem or a sprinkle.
            private void Stem(int color, float radius, params Vector3[] centers)
            {
                const int n = 6;
                var along = (centers[1] - centers[0]).normalized;
                var u = Vector3.Cross(along, Math.Abs(along.z) > .8f ? Vector3.right : Vector3.forward).normalized;
                for (int j = 0; j < centers.Length; j++)
                {
                    var dir = (centers[Math.Min(j+1, centers.Length-1)] - centers[Math.Max(j-1, 0)]).normalized;
                    var v = Vector3.Cross(dir, u).normalized;
                    u = Vector3.Cross(v, dir);
                    float width = j == 0 || j == centers.Length-1 ? 0 : radius;
                    for (int i = 0; i <= n; i++)
                    {
                        float a = Tau * i / n;
                        Point(centers[j] + (u * Cos(a) + v * Sin(a)) * width, Paint(color, .66f + .24f * Cos(a)));
                    }
                    if (j > 0) Join(n);
                }
            }

            private void Cone()
            {
                float top = pro ? 3.98f : .74f;
                const int n = 16;
                for (int j = 0; j <= 1; ++j)
                {
                    for (int i = 0; i <= n; ++i)
                        Point(At(Tau * i / n, j == 0 ? .92f : 1.19f, j == 0 ? heel + .33f : top),
                            new Vector2(.02f + .96f * i / n, .53f + .44f*j));
                    if (j > 0) Join(n);
                }
                Band(2, (top-.55f,1.14f,.27f), (top-.5f,1.22f,.9f), (top,1.23f,.4f));
            }

            // Each lower edge curls back into the cone. Vary the lengths and
            // spacing of the drips so they don't look like a repeating frill.
            private void Scoop(float z, float r, float h, int color, bool fudge)
            {
                const int n = 64;
                void Row(float size, float y, float melt, float shade, bool first = false)
                {
                    for (int i = 0; i <= n; i++)
                    {
                        float a = Tau * i / n;
                        int slice = (i+(fudge ? 2 : 6)) % 8;
                        float wave = -Cos(Tau*slice/8);
                        float drip = Math.Abs(slice-4) <= 1 ? .88f + .12f*wave : .07f;
                        float drop = drip * (.43f + .21f*Sin(5*a+1.3f));
                        float w = size + .012f*Sin(5*a) + .024f*wave*melt;
                        Point(At(a, r*w, z + y*h - melt*(drop + .085f*wave)),
                            Paint(color, shade + .07f*wave + .05f*Cos(3*a)));
                    }
                    if (!first) Join(n);
                }
                Row(.6f,-.48f,.12f,.23f,true);
                float skirt = fudge ? .065f : 0;
                Row(.78f+skirt,-.58f,.96f,.53f);
                Row(.86f+skirt,-.57f,1,.77f);
                Row(.91f+skirt,-.49f,.82f,.91f);
                Row(.96f,-.28f,.21f,.68f);
                if (fudge)
                {
                    Row(.89f,.06f,0,.72f);
                    Row(.77f,.34f,0,.86f);
                    Row(.64f,.48f,0,.48f);
                    return;
                }
                Row(1,.06f,0,.72f);
                Row(.95f,.48f,0,.84f);
                Row(.82f,.81f,0,.91f);
                Row(.63f,1,0,.74f);
            }

            private void Sprinkles(float z, float r, float h)
            {
                for (int i = 0; i < 32; ++i)
                {
                    float a = i * 2.39996f, y = .23f + .39f*Sin(i*3.71f);
                    float w = y < .06f ? 1 + .12f*(y-.06f) : y < .48f ? 1 - .119f*(y-.06f) : .95f - .39f*(y-.48f);
                    var center = At(a, r * (w+.012f*Sin(5*a)) + .017f, z + y*h);
                    float slope = y < .06f ? .12f : y < .48f ? -.12f : -.39f;
                    var up = Vector3.forward + Axis(a) * (slope*r/h);
                    var v = (up*Cos(i*1.31f) + Axis(a+Tau/4)*Sin(i*1.31f)).normalized * .14f;
                    Stem(6+i%5, .056f, center-v, center-v*.75f, center+v*.75f, center+v);
                }
            }

            private void Cherry()
            {
                var center = At(4.04f, 2.06f, 5.22f);
                const int n = 12;
                for (int j=0; j<8; j++)
                {
                    float t = (j-3.5f)*Tau/14;
                    for (int i=0; i<=n; i++)
                    {
                        float a = Tau*i/n;
                        Point(center + At(a, .48f*Cos(t), .47f*Sin(t) - (j==7 ? .11f : 0)),
                            Paint(11, .53f + .24f*Sin(t) + .11f*Cos(a*2)));
                    }
                    if (j>0) Join(n);
                }
                Stem(4,.055f,center,center+new Vector3(0,0,.43f),
                    center+new Vector3(.02f,-.23f,.79f),center+new Vector3(.16f,-.45f,.99f));
            }

            private void IceCream()
            {
                Cone();
                if (pro)
                {
                    Scoop(4.1f,1.77f,1.18f,3,false);
                    Scoop(5.1f,1.86f,1.21f,4,true);
                    Cherry();
                }
                float z=pro ? 6.25f : 1.18f, r=pro ? 1.93f : 1.67f, h=pro ? 1.44f : 1.29f;
                Scoop(z,r,h,5,false);
                Sprinkles(z,r,h);
            }

            private void Jack()
            {
                float top = pro ? 3.84f : -.02f;
                int wraps = pro ? 7 : 5;
                for (int i=0; i<wraps; ++i)
                {
                    float z = heel+.33f+(top-heel-.33f)*i/wraps;
                    float step = (top-heel-.33f)/wraps;
                    int color = i%2==0 ? 2 : 3;
                    Band(color, (z,1,.20f),(z+.075f,1.11f,.76f),(z+step-.045f,1.09f,.65f),(z+step,1,.26f));
                }

                // Two opposite carvings, with the UV seam on the uncut sides.
                float mid = pro ? 5.52f : 1.03f;
                float radius = pro ? 2.12f : 1.78f;
                float height = pro ? 1.88f : 1.39f;
                const int n=24;
                for (int face=0; face<2; ++face)
                {
                    void Row(float y, float size, bool first=false)
                    {
                        for (int i=0; i<=n; ++i)
                        {
                            float a=(face+.5f+(float)i/n)*Tau/2 + .21f;
                            float flute=.959f+.041f*Cos(10*(a-.21f));
                            Point(At(a, radius*size*flute, mid+height*y),
                                new Vector2(.025f+.95f*i/n, .75f+.22f*y));
                        }
                        if (!first) Join(n);
                    }
                    Row(-1,.41f,true); Row(-.89f,.71f); Row(-.63f,.91f); Row(-.32f,.985f);
                    Row(0,1); Row(.34f,.985f); Row(.63f,.91f); Row(.87f,.75f); Row(1,.51f);
                }
            }

            internal Builder(bool pro, bool pumpkin)
            {
                this.pro = pro;
                name = (pumpkin ? "Jack" : "Scoop") + (pro ? " Pro" : "");
                heel = pro ? -1.0645f : -3.265f;
                rim = pro ? 7.7f : 2.488f;
                Band(pumpkin ? 4 : 0, (heel,0,.3f), (heel,1,.41f), (heel+.09f,1.17f,.85f),
                    (heel+.32f,1.17f,.53f), (heel+.4f,1.06f,.92f), (heel+.4f,.91f,.19f));
                if (pumpkin) Jack(); else IceCream();
                float r = pro ? 1.24f : .89f;
                Band(pumpkin ? 0 : 5, (rim-.54f, r+.17f,.26f), (rim-.21f, r+.32f,.69f),
                    (rim-.06f,r+.27f,.85f), (rim,r+.17f,.92f), (rim,r,.7f));
                Band(1, (rim,r,.55f), (rim-.04f,r-.04f,.86f), (rim-.21f,r-.05f,.29f));
                const int sides = 16;
                int first = points.Count;
                for (int i=0; i<sides; ++i)
                {
                    float a = Tau*i/sides;
                    Point(At(a,r-.02f,rim-.16f),new Vector2(.5f+.5f*Cos(a),.5f+.5f*Sin(a)));
                    if (i>=2) { bulb.Add(first); bulb.Add(first+i-1); bulb.Add(first+i); }
                }
            }

            internal Mesh Build()
            {
                var mesh = new Mesh { name = "Cookies " + name };
                mesh.SetVertices(points);
                mesh.SetUVs(0, uv);
                mesh.subMeshCount = 2;
                mesh.SetTriangles(body, 0);
                mesh.SetTriangles(bulb, 1);
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }
    }
}
