using System.Collections.Generic;
using UnityEngine;

namespace CookiesScraps
{
    // A single shared mesh and UV atlas. Build once, on the first matching roll.
    internal static class PizzaSignMesh
    {
        internal static Texture2D Art;
        private static Mesh shared;
        internal static Mesh Model => shared ? shared : (shared = new Builder().Build());

        internal static void Finish(MaterialPropertyBlock block)
        {
            block.SetFloat("_Metallic", 0f);
            block.SetFloat("_Smoothness", .22f);
            block.SetFloat("_SmoothnessRemapMax", .26f);
        }

        internal static void Release()
        {
            if (shared) Object.Destroy(shared);
            shared = null;
            Art = null;
        }

        private sealed class Builder
        {
            // Profile coordinates in cm from the tip. Local Z follows the shaft.
            private const float Pivot = .049f, Tip = .741f;
            private const int Slices = 20;
            private readonly List<Vector3> points = new List<Vector3>(1728);
            private readonly List<Vector2> uv = new List<Vector2>(1728);
            private readonly List<int> indices = new List<int>(8448);
            private int side;

            // Top left of the atlas is the cheese, bottom left the toasted crust.
            // The narrow right column holds the salami and the material ramps.
            private static Vector2 Tex(float x, float y) => new Vector2(x / 256f, 1f - y / 256f);
            private static Vector2 Ramp(int row, float light) => Tex(202 + 44 * light, 76 + 24 * row);

            private void Point(float u, float h, float depth, Vector2 coord, bool shaft = false)
            {
                // Leave a little space around the head in the first-person view.
                float width = shaft ? .01f : .0094f;
                points.Add(new Vector3(Pivot + side * depth * .01f, u * width, Tip + h * .01f));
                uv.Add(coord);
            }

            private void Tri(int a, int b, int c)
            {
                indices.Add(a);
                indices.Add(side > 0 ? b : c);
                indices.Add(side > 0 ? c : b);
            }

            private void Bridge(int start, int count, bool closed = false)
            {
                int n = closed ? count : count - 1;
                for (int i = 0; i < n; i++)
                {
                    int a = start + i, b = start + (i + 1) % count;
                    Tri(a, b, b + count);
                    Tri(a, b + count, a + count);
                }
            }

            // Contour samples along the lower edge. Extra points at the hanging
            // drops let the cheese extend beyond both the sauce and the dough.
            private static readonly Vector2[] Melt = {
                new Vector2(-30,48), new Vector2(-26,42), new Vector2(-23,38),
                new Vector2(-21,33), new Vector2(-19.8f,31), new Vector2(-19.1f,28),
                new Vector2(-19,21), new Vector2(-18.7f,19.1f), new Vector2(-17.9f,18.3f),
                new Vector2(-16.6f,18), new Vector2(-15.5f,18.5f), new Vector2(-15,19.7f),
                new Vector2(-14.8f,22.6f), new Vector2(-14,23.1f),
                new Vector2(-13,22), new Vector2(-10,15), new Vector2(-7.5f,12),
                new Vector2(-5,7), new Vector2(-2,3.3f), new Vector2(0,2.7f),
                new Vector2(2,3.2f), new Vector2(6.1f,10), new Vector2(7.4f,10.4f),
                new Vector2(8.1f,9.5f), new Vector2(8.4f,6.3f), new Vector2(9.1f,5.2f),
                new Vector2(10,4.9f), new Vector2(11,5.2f), new Vector2(11.6f,6.3f),
                new Vector2(11.9f,13), new Vector2(12.5f,17),
                new Vector2(14.5f,22.8f), new Vector2(17.2f,25), new Vector2(20,31.4f),
                new Vector2(22,33), new Vector2(23,32), new Vector2(23.6f,30.4f),
                new Vector2(24.8f,30), new Vector2(25.6f,30.9f), new Vector2(26,38),
                new Vector2(27.4f,42.7f), new Vector2(30,48)
            };

            private void Layers()
            {
                // The dough and tomato lip share a bevel. The endpoints are
                // concealed inside the curved crust at the wide end.
                const int count = 15;
                void Edge(float depth, float rise, int band, float light, bool top = false)
                {
                    for (int i = -7; i <= 7; i++)
                    {
                        float u = Mathf.Abs(i) <= 1 ? i * 2.5f : (i - Mathf.Sign(i)) * 5f;
                        float h = top ? 51 : Mathf.Max(0, (Mathf.Abs(u) - 2.5f) * 1.65f) + rise;
                        Point(u, h, depth, Ramp(band, light));
                    }
                }
                int first = points.Count;
                Edge(0, 0, 0, .54f);
                Edge(1.7f, .12f, 0, .9f);
                Edge(2.25f, .63f, 0, .62f);
                Edge(2.3f, .66f, 1, .19f);
                Edge(3.18f, 1.1f, 1, .86f);
                Edge(3.28f, 0, 1, .32f, true);
                for (int i = 0; i < 5; i++) Bridge(first + i * count, count);

                // Round the underside of each drip back towards the dough.
                void Cheese(float depth, float rise, float light, bool top = false)
                {
                    foreach (var p in Melt)
                    {
                        float h = top ? 51 : p.y + rise;
                        var coord = light < 0 ? Tex(96 + p.x * 2.8f, 156 - h * 2.8f) : Ramp(2, light);
                        Point(p.x, h, depth, coord);
                    }
                }
                int start = points.Count;
                Cheese(0, 3.8f, .2f);
                Cheese(2.3f, .62f, .42f);
                Cheese(3.3f, 0, .69f);
                Cheese(4.1f, .18f, .85f);
                Cheese(4.55f, 1.12f, -1);
                Cheese(4.55f, 0, -1, true);
                for (int i = 0; i < 5; i++) Bridge(start + i * Melt.Length, Melt.Length);
            }

            // Slightly cupped rounds with a curled, browned lip.
            private void Pepperoni(float u, float h, float radius, float phase)
            {
                int first = points.Count;
                void Ring(float size, float depth, float texRadius, float curl)
                {
                    for (int i = 0; i < Slices; i++)
                    {
                        float t = i * (Mathf.PI * 2 / Slices);
                        float r = radius * size * (1 + .041f * Mathf.Sin(3 * t + phase));
                        float lift = curl * Mathf.Cos(3 * t + phase);
                        Point(u + r * Mathf.Cos(t), h + r * Mathf.Sin(t), depth + lift,
                            Tex(224 + texRadius * Mathf.Cos(t + phase), 32 + texRadius * Mathf.Sin(t + phase)));
                    }
                }
                // Keep the center flat so grazing lights don't reveal a fan of triangles.
                Ring(.98f, 4.25f, 29, 0);
                Ring(1, 5.28f, 26, .13f);
                Ring(.94f, 5.65f, 23, .08f);
                Ring(.77f, 5.53f, 18, 0);
                for (int i = 0; i < 3; i++) Bridge(first + Slices * i, Slices, true);
                int center = points.Count;
                Point(u, h, 5.53f, Tex(224, 32));
                int start = center - Slices;
                for (int i = 0; i < Slices; i++) Tri(start + i, start + (i + 1) % Slices, center);
            }

            // Rounded, slightly lumpy roll along the top. Mirror the half tube
            // with the rest of the slice so either face works in first person.
            private void Crust()
            {
                const int sections = 18;
                int start = points.Count;
                for (int arc = 0; arc <= 8; arc++)
                {
                    float angle = Mathf.PI * (arc / 8f - .5f);
                    for (int i = -9; i <= 9; i++)
                    {
                        float u = i / 9f, x = 36 * u;
                        float end = Mathf.Abs(u);
                        float radius = (6.4f + .32f * Mathf.Sin(17 * u) + .35f * Mathf.Cos(8 * u))
                            * (end > .99f ? .39f : end > .87f ? .98f : 1);
                        float middle = 51.7f - u * u * 2.45f + .17f * Mathf.Sin(22 * u);
                        Point(x, middle + radius * Mathf.Sin(angle), radius * 1.18f * Mathf.Cos(angle),
                            Tex(96 + u * 87, 246 - arc * 8));
                    }
                    if (arc != 0) Bridge(start + (arc - 1) * (sections + 1), sections + 1);
                }
                for (int i = 1; i < 8; i++)
                {
                    int a = start + i * (sections + 1);
                    Tri(start, a, a + sections + 1);
                    Tri(start + sections, a + 2 * sections + 1, a + sections);
                }
            }

            // A slim steel shaft with a crimped collar, ending inside the tip.
            private void Handle()
            {
                const int sides = 10;
                int first = points.Count;
                void Ring(float z, float radius, int row, float value)
                {
                    int start = points.Count;
                    for (int i = 0; i < sides; i++)
                    {
                        float t = i * (Mathf.PI * 2 / sides);
                        float shade = .73f + .27f * Mathf.Cos(2 * t);
                        Point(radius * Mathf.Sin(t), z, radius * Mathf.Cos(t), Ramp(row, value * shade), true);
                    }
                    if (start > first) Bridge(start - sides, sides, true);
                }
                Ring(-110, 2.05f, 3, .22f);
                Ring(-109.2f, 2.44f, 3, .7f);
                Ring(-107, 2.44f, 3, .43f);
                Ring(-106.7f, 2.16f, 3, .9f);
                Ring(-8, 2.16f, 3, .82f);
                Ring(-7.5f, 2.66f, 3, .26f);
                Ring(-6, 2.66f, 3, .46f);
                Ring(-5.9f, 2.66f, 1, .68f);
                Ring(-3.1f, 2.66f, 1, .83f);
                Ring(-3, 2.66f, 3, .4f);
                Ring(-2.4f, 3.04f, 3, .86f);
                Ring(.05f, 3.04f, 3, .55f);
                Ring(1.35f, 2.0f, 3, .21f);
                for (int i = 1; i < sides - 1; i++) Tri(first, first + i + 1, first + i);
            }

            internal Mesh Build()
            {
                side = 1;
                Handle();
                for (int i = 0; i < 2; i++)
                {
                    side = i == 0 ? 1 : -1;
                    Layers();
                    Crust();
                    Pepperoni(-11.4f, 34.4f, 7.7f, .2f);
                    Pepperoni(11.2f, 34.9f, 7.45f, 2.3f);
                    Pepperoni(.25f, 17.2f, 7.25f, 4.2f);
                }
                var mesh = new Mesh { name = "Cookies Pizza Sign" };
                mesh.SetVertices(points);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }
    }
}
