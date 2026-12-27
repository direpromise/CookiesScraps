using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesScraps
{
    // One mesh per fresh cast. The flash, flying sparks and settling glints
    // share a material. All vertex storage is allocated at creation time.
    internal sealed class CastHighlights : MonoBehaviour
    {
        private const int Count = 22;
        private static readonly int[] triangles = Indices();
        private readonly Vector3[] vertices = new Vector3[Count * 8];
        private readonly Vector3[] directions = new Vector3[Count];
        private Vector3 center, radius;
        private float start, size;
        private Mesh mesh;
        private MeshRenderer draw;
        private MeshRenderer[] surfaces;
        private MaterialPropertyBlock flashBlock;
        private int tint;

        private void UpdateFlash(float pulse)
        {
            if (surfaces == null) return;
            if (pulse > 0)
            {
                var baseColor = Midas.Reflective ? new Color(1.12f, 1.09f, .93f) : new Color(1.35f, 1.3f, 1.08f);
                flashBlock.SetColor(tint, Color.Lerp(baseColor, new Color(3.7f, 2.96f, 1.22f), pulse * pulse));
            }
            foreach (var surface in surfaces)
                if (surface) surface.SetPropertyBlock(pulse > 0 ? flashBlock : null);
            if (pulse <= 0) surfaces = null;
        }

        private static int[] Indices()
        {
            var result = new int[Count * 12];
            for (int i = 0; i < Count * 2; i++)
            {
                int v = i * 4, j = i * 6;
                result[j] = v; result[j + 1] = v + 1; result[j + 2] = v + 2;
                result[j + 3] = v; result[j + 4] = v + 2; result[j + 5] = v + 3;
            }
            return result;
        }

        internal void Begin(Vector3 origin, Vector3 dimensions)
        {
            start = Time.time;
            surfaces = GetComponentsInChildren<MeshRenderer>(true);
            flashBlock = new MaterialPropertyBlock();
            tint = Shader.PropertyToID(Midas.Reflective ? "_EmissiveColor" : "_UnlitColor");
            UpdateFlash(1f);
            center = origin;
            radius = dimensions * .52f;
            size = Mathf.Clamp(dimensions.magnitude * .062f, .065f, .19f);
            for (int i = 0; i < Count; i++)
            {
                float y = 1 - (i + .5f) * 2 / Count;
                float r = Mathf.Sqrt(1 - y*y), a = i * 2.399963f;
                directions[i] = new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a));
            }
            mesh = new Mesh { name = "Cast highlights", vertices = vertices, triangles = triangles };
            mesh.MarkDynamic();
            mesh.bounds = new Bounds(center, dimensions * 1.3f + Vector3.one * 4);
            var child = new GameObject("Midas flash");
            child.transform.SetParent(transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            draw = child.AddComponent<MeshRenderer>();
            draw.sharedMaterial = Midas.Shine;
            draw.shadowCastingMode = ShadowCastingMode.Off;
            draw.receiveShadows = false;
            draw.enabled = false;
        }

        private void LateUpdate()
        {
            float t = Time.time - start;
            if (t > 1.65f || !draw || !mesh) { Destroy(this); return; }
            var round = StartOfRound.Instance;
            var cam = round ? round.activeCamera : null;
            float strength = CookiesScrapsBase.Glitter.Value;
            if (surfaces != null) UpdateFlash(strength > 0 ? Mathf.Clamp01(1f - t * 4f) : 0);
            if (!cam || !(strength > 0) || (cam.transform.position - transform.position).sqrMagnitude > (CookiesScrapsBase.Performance.Value ? 100f : 625f))
            {
                draw.enabled = false;
                return;
            }
            Vector3 right = transform.InverseTransformDirection(cam.transform.right);
            Vector3 up = transform.InverseTransformDirection(cam.transform.up);
            Vector3 front = transform.InverseTransformDirection(-cam.transform.forward);
            float burst = Mathf.Clamp01(t * 2.1f);
            float flash = Mathf.Clamp01(1f - 5f * t);
            for (int i = 0; i < Count; i++)
            {
                var d = directions[i];
                bool spark = i < 14;
                var p = center + Vector3.Scale(radius, d);
                float scale;
                if (spark)
                {
                    p += d * (burst * (2f - burst) * .68f);
                    p += front * (.12f + flash * .23f);
                    scale = (1 - burst) * (.65f + flash * 1.25f);
                }
                else
                {
                    float pulse = Mathf.Clamp01(1 - Mathf.Abs(t - .18f * (i - 13)) * 5);
                    scale = pulse * pulse * .72f;
                }
                float a = scale * size * strength;
                Diamond(8*i, p, up*a, right*(a*.12f));
                Diamond(8*i+4, p, up*(a*.12f), right*(a*.8f));
            }
            mesh.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            draw.enabled = true;
        }

        private void Diamond(int i, Vector3 p, Vector3 up, Vector3 right)
        {
            vertices[i] = p + up;
            vertices[i+1] = p + right;
            vertices[i+2] = p - up;
            vertices[i+3] = p - right;
        }

        private void OnDestroy()
        {
            UpdateFlash(0);
            if (draw) Destroy(draw.gameObject);
            if (mesh) Destroy(mesh);
        }
    }
}
