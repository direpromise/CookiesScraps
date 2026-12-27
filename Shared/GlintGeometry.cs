using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesShared
{
    internal static class GlintGeometry
    {
        // Each star has a fixed center and eight animated vertices.
        internal static void Update(Renderer target, Camera camera, Mesh stars, Vector3[] vertices,
            Vector3[] normals, ref Vector3 lastNormal, double now, float intensity, float scale = 1f)
        {
            Transform meshTransform = target.transform, view = camera.transform;
            Vector3 right = meshTransform.InverseTransformVector(view.right);
            Vector3 up = meshTransform.InverseTransformVector(view.up);

            // All billboards share the same normal. Avoid rebuilding mesh topology.
            Vector3 normal = Vector3.Cross(up, right).normalized;
            if (lastNormal != normal)
            {
                lastNormal = normal;
                for (int i = 0; i < normals.Length; i++)
                    normals[i] = normal;
                stars.normals = normals;
            }
            for (int i = 0; i < vertices.Length / 9; i++)
            {
                float phase = (float)((now * (2.7 + i * .13) + i * 2.4) % (Mathf.PI * 2));
                float pulse = Mathf.Sin(phase);
                int start = i * 9;
                Vector3 center = vertices[start];
                if (pulse <= 0)
                {
                    for (int k = 1; k <= 8; k++)
                        vertices[start + k] = center;
                    continue;
                }
                float size = (.023f + .008f * (i % 3)) * intensity * pulse * pulse;
                size *= scale;
                float angle = .25f * Mathf.Cos(phase);
                float sin = Mathf.Sin(angle) * size, cos = Mathf.Cos(angle) * size;
                Vector3 top = .8f * sin * right + cos * up;
                Vector3 side = .8f * cos * right - sin * up;
                const float diagonal = .13435029f; // .19 / sqrt(2)
                Vector3 a = diagonal * (top + side), b = diagonal * (side - top);
                vertices[start + 1] = center + top;
                vertices[start + 2] = center + a;
                vertices[start + 3] = center + side;
                vertices[start + 4] = center + b;
                vertices[start + 5] = center - top;
                vertices[start + 6] = center - a;
                vertices[start + 7] = center - side;
                vertices[start + 8] = center - b;
            }
            stars.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
        }
    }
}
