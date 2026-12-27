using CookiesShared;
using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesScraps
{
    // One centre streak and six around it. Each burst only ticks for its
    // visible lifetime. No network objects, light sources or gameplay RNG.
    internal sealed class GoldTracers : MonoBehaviour
    {
        private const int Count = 7;
        // Allow overlapping blasts, but only allocate as many bursts as are in use.
        private static readonly GoldTracers[] pool = new GoldTracers[12];
        private static readonly int Tint = Shader.PropertyToID("_UnlitColor");
        private static readonly Color Core = new Color(5.6f, 4.15f, 1.72f);
        private static readonly Color Amber = new Color(3.4f, 2.0f, .27f);
        private static readonly ulong SpreadKey = VariantRoll.Hash("GoldenBuckshot");
        private readonly LineRenderer[] lines = new LineRenderer[Count];
        private Material core, amber;
        private double start;
        private float life;

        internal static void Show(ShotgunItem gun, Vector3 origin, Vector3 forward)
        {
            var round = StartOfRound.Instance;
            if (!round || forward.sqrMagnitude < .001f || !Midas.Shine) return;
            int slot = 0;
            for (int i = 0; i < pool.Length; i++)
            {
                if (!pool[i] || !pool[i].gameObject.activeSelf) { slot = i; break; }
                if (pool[i].start < pool[slot].start) slot = i;
            }
            var burst = pool[slot];
            if (!burst)
            {
                burst = new GameObject("Golden buckshot").AddComponent<GoldTracers>();
                burst.transform.SetParent(round.transform, false);
                burst.Build();
                pool[slot] = burst;
            }
            burst.Fire(gun, origin, forward.normalized, round.collidersAndRoomMaskAndDefault);
        }

        private void Build()
        {
            // Private materials keep overlapping shots independent and never
            // change the opaque highlights on a Midas statue.
            core = new Material(Midas.Shine) { name = "Cookies tracer core", renderQueue = (int)RenderQueue.Transparent };
            core.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            core.EnableKeyword("_BLENDMODE_ADD");
            core.SetFloat("_BlendMode", 1f);
            core.SetFloat("_SurfaceType", 1f);
            core.SetInt("_SrcBlend", (int)BlendMode.One);
            core.SetInt("_DstBlend", (int)BlendMode.One);
            core.SetInt("_ZWrite", 0);
            core.SetInt("_ZTestDepthEqualForOpaque", (int)CompareFunction.LessEqual);
            core.SetShaderPassEnabled("TransparentDepthPrepass", false);
            core.SetShaderPassEnabled("TransparentDepthPostpass", false);
            amber = new Material(core) { name = "Cookies tracer amber" };
            for (int i = 0; i < Count; i++)
            {
                var child = new GameObject("Tracer");
                child.transform.SetParent(transform, false);
                var line = child.AddComponent<LineRenderer>();
                line.sharedMaterial = i == 0 ? core : amber;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                // A recycled world-space streak has no travel between shots.
                line.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                line.lightProbeUsage = LightProbeUsage.Off;
                line.reflectionProbeUsage = ReflectionProbeUsage.Off;
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.startWidth = i == 0 ? .024f : .016f;
                line.endWidth = i == 0 ? .046f : .036f;
                lines[i] = line;
            }
        }

        private void Fire(ShotgunItem gun, Vector3 origin, Vector3 forward, int mask)
        {
            var muzzle = GoldenShotgun.Muzzle(gun, origin);
            // Endpoint spread uses only values in the vanilla shot. Missing an
            // earlier blast or changing spectator camera cannot rotate the fan.
            float angle = VariantRoll.Pick(0, gun.NetworkObjectId, SpreadKey, 0, 360) * Mathf.Deg2Rad;
            var right = Vector3.Cross(Mathf.Abs(forward.y) > .98f ? Vector3.forward : Vector3.up, forward).normalized;
            var up = Vector3.Cross(forward, right);
            for (int i = 0; i < Count; i++)
            {
                var dir = forward;
                if (i != 0)
                {
                    angle += Mathf.PI / 3f;
                    dir = (forward + (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) *
                        ((i & 1) == 0 ? .15f : .112f)).normalized;
                }
                Vector3 end = Physics.Raycast(origin, dir, out var hit, 30f, mask, QueryTriggerInteraction.Ignore)
                    ? hit.point : origin + dir * 30f;
                if (Physics.Linecast(muzzle, end, out var wall, mask, QueryTriggerInteraction.Ignore))
                    end = wall.point;
                lines[i].SetPosition(0, muzzle);
                lines[i].SetPosition(1, end);
            }
            life = CookiesScrapsBase.TracerDuration.Value;
            start = Time.realtimeSinceStartupAsDouble;
            core.SetColor(Tint, Core);
            amber.SetColor(Tint, Amber);
            gameObject.SetActive(true);
        }

        private void Update()
        {
            // Unity's frame clock can lag wall time during a heavy scene load.
            float t = (float)((Time.realtimeSinceStartupAsDouble - start) / life);
            if (!CookiesScrapsBase.Tracers.Value || t >= 1f)
            {
                gameObject.SetActive(false);
                return;
            }
            // HDRP/Unlit ignores tint alpha. Dim the additive light from the
            // first frame, quickly at first and more gently toward the end.
            float intensity = (1f - t) / (1f + 3f * t);
            var white = Core * intensity;
            var gold = Amber * intensity;
            white.a = gold.a = 1f;
            core.SetColor(Tint, white);
            amber.SetColor(Tint, gold);
        }

        private void OnDestroy()
        {
            if (core) Destroy(core);
            if (amber) Destroy(amber);
        }

        internal static void Clear()
        {
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i]) Destroy(pool[i].gameObject);
                pool[i] = null;
            }
        }
    }
}
