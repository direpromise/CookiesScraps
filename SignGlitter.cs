using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesScraps
{
    // Same timed four-point glints as CookiesPresents, attached to the sign edges.
    internal sealed class SignGlitter : MonoBehaviour
    {
        private Vector3[] normals;
        private Vector3 lastNormal;
        private int layer = -1;
        private Vector3[] Anchors;
        private Mesh stars;
        private MeshRenderer starRenderer;
        private Vector3[] vertices;
        // Model-space positions on the plate and stem. Keep glints away from the letters.
        private static readonly Vector3[] Stop = {
            new Vector3(.03f,-.012f,.292f),new Vector3(.008f,.394f,.976f),new Vector3(.008f,-.144f,1.445f),
            new Vector3(.03f,.014f,-.191f),new Vector3(.008f,.33f,.805f),new Vector3(.008f,-.296f,1.316f),
            new Vector3(.008f,-.402f,1.107f),new Vector3(.008f,-.234f,.704f),new Vector3(.008f,.058f,1.444f),
            new Vector3(.03f,.016f,.575f),new Vector3(.008f,.343f,.814f),new Vector3(.008f,.295f,1.314f)
        };
        private static readonly Vector3[] Yield = {
            new Vector3(.008f,.275f,1.309f),new Vector3(.008f,-.23f,1.204f),new Vector3(.008f,.189f,1.323f),
            new Vector3(.03f,.01f,.517f),new Vector3(.008f,-.151f,1.03f),new Vector3(.008f,.008f,.836f),
            new Vector3(.008f,.225f,1.142f),new Vector3(.03f,.014f,-.209f),new Vector3(.008f,-.005f,1.312f),
            new Vector3(.03f,-.018f,.238f),new Vector3(.03f,.013f,.538f),new Vector3(.008f,-.29f,1.29f)
        };
        private static MaterialPropertyBlock glint;
        private MeshRenderer target;
        private bool wrapped;
        private void Awake() => CookiesScrapsBase.Glitter.SettingChanged += SyncGlitter;

        private void SyncGlitter(object sender, System.EventArgs args)
        {
            if (!this) return;
            enabled = wrapped && CookiesScrapsBase.Glitter.Value > 0;
            if (enabled && target && !stars)
            {
                CreateGlints();
                starRenderer.enabled = false;
            }
        }

        internal void Apply(MeshRenderer renderer, MaterialPropertyBlock block, bool stop)
        {
            target = renderer;
            Anchors = stop ? Stop : Yield;
            wrapped = true;
            SyncGlitter(null, null);
            block.SetColor("_BaseColor", Color.white);
            block.SetFloat("_Metallic", .65f);
            block.SetFloat("_Smoothness", .82f);
            block.SetFloat("_AlbedoAffectEmissive", 1f);
            block.SetColor("_EmissiveColor", new Color(1.16f, 1f, .76f));
        }

        internal void Remove()
        {
            wrapped = false;
            enabled = false;
        }

        private void CreateGlints()
        {
            var child = new GameObject("Golden sign glints");
            child.transform.SetParent(target.transform, false);
            stars = new Mesh { name = "Golden sign glints" };
            stars.MarkDynamic();
            vertices = new Vector3[Anchors.Length * 9];
            normals = new Vector3[vertices.Length];
            var bounds = target.localBounds;
            var indices = new int[Anchors.Length * 24];
            for (int i = 0; i < Anchors.Length; i++)
            {
                Vector3 center = Anchors[i];
                for (int j = 0; j < 9; j++)
                    vertices[i * 9 + j] = center;
                for (int k = 0; k < 8; k++)
                {
                    int p = i * 24 + k * 3;
                    indices[p] = i * 9;
                    indices[p + 1] = i * 9 + 1 + k;
                    indices[p + 2] = i * 9 + 1 + (k + 1) % 8;
                }
            }
            stars.vertices = vertices;
            stars.triangles = indices;
            // Include the entire pulse at double intensity, even for scaled signs.
            Vector3 scale = target.transform.lossyScale;
            float minScale = Mathf.Min(Mathf.Abs(scale.x), Mathf.Min(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            bounds.Expand(.16f / Mathf.Max(.001f, minScale) + .04f * bounds.size.magnitude);
            stars.bounds = bounds;
            child.AddComponent<MeshFilter>().sharedMesh = stars;
            starRenderer = child.AddComponent<MeshRenderer>();
            starRenderer.sharedMaterial = target.sharedMaterial;
            starRenderer.shadowCastingMode = ShadowCastingMode.Off;
            starRenderer.receiveShadows = false;
            if (glint == null)
            {
                glint = new MaterialPropertyBlock();
                glint.SetTexture("_BaseColorMap", Texture2D.whiteTexture);
                glint.SetColor("_EmissiveColor", new Color(4.5f, 3.7f, 2.7f));
            }
            starRenderer.SetPropertyBlock(glint);
        }

        private static readonly Plane[] Frustum = new Plane[6];
        private static int viewFrame = -1;
        private static Camera lastCamera;
        private static Quaternion lastRotation;
        private static Vector3 lastPosition;

        private bool InView(Camera camera)
        {
            if (!camera || !target || target.forceRenderingOff || !target.enabled || !target.gameObject.activeInHierarchy)
                return false;
            Bounds bounds = target.bounds;
            Transform view = camera.transform;
            Vector3 position = view.position;
            if ((bounds.center - position).sqrMagnitude > (CookiesScrapsBase.Performance.Value ? 81f : 400f))
                return false;

            // One non-allocating frustum calculation shared by all golden signs in this view.
            Quaternion rotation = view.rotation;
            if (viewFrame != Time.frameCount || lastCamera != camera ||
                rotation != lastRotation || position != lastPosition)
            {
                GeometryUtility.CalculateFrustumPlanes(camera, Frustum);
                viewFrame = Time.frameCount;
                lastCamera = camera;
                lastRotation = rotation;
                lastPosition = position;
            }
            bounds.Expand(.16f);
            return GeometryUtility.TestPlanesAABB(Frustum, bounds);
        }

        private double nextGlint;
        private void LateUpdate()
        {
            if (CookiesScrapsBase.Performance.Value)
            {
                if (Time.unscaledTimeAsDouble < nextGlint) return;
                nextGlint = Time.unscaledTimeAsDouble + .05;
            }
            float intensity = CookiesScrapsBase.Glitter.Value;
            var round = StartOfRound.Instance;
            Camera camera = round ? round.activeCamera : null;
            if (!stars || !starRenderer || !(intensity > 0) || !InView(camera))
            {
                if (starRenderer && starRenderer.enabled)
                    starRenderer.enabled = false;
                return;
            }
            if (!starRenderer.enabled)
                starRenderer.enabled = true;
            int currentLayer = target.gameObject.layer;
            if (layer != currentLayer)
                starRenderer.gameObject.layer = layer = currentLayer;

            var network = Unity.Netcode.NetworkManager.Singleton;
            double now = network && network.IsListening ? network.ServerTime.Time : Time.timeAsDouble;
            if (Anchors == Yield) now += .7;
            CookiesShared.GlintGeometry.Update(target, camera, stars, vertices, normals,
                ref lastNormal, now, intensity);
        }

        private void OnDisable()
        {
            if (starRenderer)
                starRenderer.enabled = false;
        }

        private void OnDestroy()
        {
            CookiesScrapsBase.Glitter.SettingChanged -= SyncGlitter;
            if (stars)
                Destroy(stars);
            if (starRenderer)
                Destroy(starRenderer.gameObject);
        }

        internal static void ResetView()
        {
            viewFrame = -1;
            lastCamera = null;
        }

        internal static void Release()
        {
            glint = null;
            lastCamera = null;
        }
    }
}
