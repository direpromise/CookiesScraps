using System.Collections.Generic;
using UnityEngine;

namespace CookiesScraps
{
    // The stock cookie uses the original 16 x 16 pixel grid. The art occupies
    // 12 rows, each centered horizontally. Never change the item's colliders.
    internal static class CookieSignMesh
    {
        private static readonly int[] Widths = { 6, 10, 12, 14, 14, 14, 14, 14, 14, 12, 10, 6 };
        private const float Pitch = .0685f, Front = .004f, Back = .054f;
        private static Mesh shared;
        internal static Texture2D Art;
        internal static Mesh Model => shared ? shared : (shared = Build());

        internal static void Release()
        {
            if (shared) Object.Destroy(shared);
            shared = null;
            Art = null;
        }

        private static Mesh Build()
        {
            var positions = new List<Vector3>(288);
            var uv = new List<Vector2>(288);
            var indices = new List<int>(432);
            Vector3 Point(int col, int row, float depth) =>
                new Vector3(depth, (col - 7) * Pitch, 1.039f + (6 - row) * Pitch);
            Vector2 Texel(float col, float row) => new Vector2((col + 1) / 16f, (14 - row) / 16f);

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 topLeft, Vector2 bottomRight)
            {
                int i = positions.Count;
                positions.Add(a); positions.Add(b); positions.Add(c); positions.Add(d);
                uv.Add(topLeft);
                uv.Add(new Vector2(bottomRight.x, topLeft.y));
                uv.Add(bottomRight);
                uv.Add(new Vector2(topLeft.x, bottomRight.y));
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
            }

            // Sample inside a solid pixel to keep the edges, back and handle
            // in the same palette without another texture or material.
            void Solid(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int row)
            {
                Quad(a, b, c, d, Texel(4.25f, row + .25f), Texel(4.75f, row + .75f));
            }

            void Rim(int x0, int y0, int x1, int y1)
            {
                Solid(Point(x0, y0, Front), Point(x0, y0, Back),
                    Point(x1, y1, Back), Point(x1, y1, Front), Mathf.Max(y0, y1) > 7 ? 11 : 1);
            }

            for (int y = 0; y < Widths.Length; y++)
            {
                int left = 7 - Widths[y] / 2, right = 14 - left;
                Quad(Point(left, y, Front), Point(right, y, Front),
                    Point(right, y + 1, Front), Point(left, y + 1, Front),
                    Texel(left, y), Texel(right, y + 1));
                Solid(Point(right, y, Back), Point(left, y, Back),
                    Point(left, y + 1, Back), Point(right, y + 1, Back), 0);
                Rim(left, y + 1, left, y);
                Rim(right, y, right, y + 1);
                if (y == 0) Rim(left, y, right, y);
                if (y == Widths.Length - 1) Rim(right, y + 1, left, y + 1);
                else if (Widths[y + 1] != Widths[y])
                {
                    int next = 7 - Widths[y + 1] / 2;
                    Rim(next, y + 1, left, y + 1);
                    Rim(right, y + 1, 14 - next, y + 1);
                }
            }

            // Faceted wooden post with closed ends. Keep the game's grip and pivot.
            Vector3 Post(int j, float z)
            {
                float angle = (j % 8) * Mathf.PI / 4;
                return new Vector3(.05f + .027f * Mathf.Cos(angle), .027f * Mathf.Sin(angle), z);
            }
            const float foot = -.37f, top = .707f;
            for (int j = 0; j < 8; j++)
                Solid(Post(j, foot), Post(j + 1, foot), Post(j + 1, top), Post(j, top), j == 3 || j == 4 ? 0 : 1);
            for (int j = 1; j < 7; j += 2)
            {
                Solid(Post(0, foot), Post(j + 2, foot), Post(j + 1, foot), Post(j, foot), 11);
                Solid(Post(0, top), Post(j, top), Post(j + 1, top), Post(j + 2, top), 1);
            }

            var mesh = new Mesh { name = "Cookies Pixel Cookie Sign" };
            mesh.SetVertices(positions);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
