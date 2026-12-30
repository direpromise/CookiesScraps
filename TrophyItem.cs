using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using CookiesShared;
using UnityEngine;

namespace CookiesScraps
{
    [DefaultExecutionOrder(100)] // The bar first follows the hand in GrabbableObject.LateUpdate.
    internal sealed class TrophyItem : MonoBehaviour
    {
        internal GrabbableObject Item;
        internal byte[] Data;
        internal uint? ScanTicket;
        private static readonly Dictionary<GrabbableObject, TrophyItem> views =
            new Dictionary<GrabbableObject, TrophyItem>();
        internal static IEnumerable<TrophyItem> Active => views.Values;
        private Sprite icon;
        private bool iconAttempted;
        private Renderer original;
        private Renderer[] bars;
        private GameObject anchor;
        private MeshRenderer[] parts;
        private Renderer[] details;
        private bool reduced;
        private float checkDetailAt;
        private GoldStatue figure;
        private ScanNodeProperties scanner;
        private string originalText, label;
        private bool visibleModel;
        private GoldStatue corpse;
        private float dropTime;
        private bool fitted, collecting;

        internal void PresentBody(GoldStatue cast)
        {
            if (!cast) return;
            if (!visibleModel || !figure || !anchor || !cast.gameObject.activeInHierarchy || !isActiveAndEnabled)
            {
                cast.Condense();
                return;
            }
            corpse = cast;
            anchor.SetActive(false);
            // The guest's fall and the vanilla pickup can settle a few ticks apart.
            // This deadline only stops physics. A pickup is what starts the shrink.
            dropTime = Time.time;
        }

        private void UpdateBody()
        {
            if (collecting) return;
            if (!corpse || Item.isPocketed || Item.isHeldByEnemy)
            {
                FinishPickup();
                return;
            }
            if (Item.isHeld && Item.playerHeldBy)
            {
                collecting = true;
                corpse.StopFall();
                StartCoroutine(Collect());
                return;
            }
            if (fitted) return;
            float age = Time.time - dropTime;
            if (age < 1.5f && (!corpse.Landed || age < .4f ||
                (!Item.reachedFloorTarget && Item.fallTime < 1f))) return;

            corpse.StopFall();
            fitted = true;
            // Place the fallen body's horizontal center over the unmodified bar.
            // Preserve height on ordinary landings so the feet never sink into the floor.
            var root = corpse.transform;
            var center = root.TransformPoint(corpse.Pivot);
            var at = transform.position;
            if ((center - at).sqrMagnitude > 9f)
                at.y += Project(root.localToWorldMatrix, corpse.Shape.extents).y - Item.itemProperties.verticalOffset;
            else at.y = center.y;
            root.position += at - center;
        }

        private static Vector3 Project(Matrix4x4 m, Vector3 ext) =>
            Abs(m.MultiplyVector(Vector3.right * ext.x)) +
            Abs(m.MultiplyVector(Vector3.up * ext.y)) +
            Abs(m.MultiplyVector(Vector3.forward * ext.z));

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));


        private IEnumerator Collect()
        {
            var root = corpse.transform;
            var pivot = corpse.Pivot;
            var center = root.TransformPoint(pivot);
            var rotation = root.rotation;
            var scale = root.localScale;
            float start = Time.time;
            const float duration = .36f;
            while (corpse && Item && Item.isHeld && !Item.isPocketed && !Item.deactivated && figure && visibleModel)
            {
                float t = (Time.time - start) / duration;
                if (t >= 1f) break;
                // Follow the hand each frame. Scale about the body center instead
                // of sweeping a tall enemy's feet through the player's camera.
                var target = figure.transform;
                float travel = Mathf.SmoothStep(0, 1, t);
                float shrink = Mathf.SmoothStep(0, 1, t * 1.22f);
                root.localScale = Vector3.Lerp(scale, target.lossyScale, shrink);
                var turn = Quaternion.Slerp(rotation, target.rotation, travel);
                var at = Vector3.Lerp(center, target.TransformPoint(pivot), travel) +
                         Vector3.up * (.14f * Mathf.Sin(t * Mathf.PI));
                root.SetPositionAndRotation(at - turn * Vector3.Scale(pivot, root.localScale), turn);
                yield return null;
            }
            FinishPickup();
        }

        private void FinishPickup()
        {
            if (corpse) corpse.Condense();
            corpse = null;
            collecting = false;
            if (anchor && Item) SyncGripVisibility();
            if (!visibleModel) enabled = false;
        }

        // A hidden world model is still unclaimed. Keep it until a real grab
        // or despawn, including when the item's GameObject is temporarily culled.
        private void ShowBody(bool show)
        {
            if (!corpse || collecting) return;
            if (show && Item && (Item.isHeld || Item.isHeldByEnemy || Item.isPocketed || Item.hasBeenHeld))
            {
                FinishPickup();
                return;
            }
            if (corpse.gameObject.activeSelf != show)
                corpse.gameObject.SetActive(show);
            if (show) fitted = false;
        }

        private void OnEnable()
        {
            if (visibleModel) ShowBody(true);
        }

        private void OnDisable()
        {
            if (collecting)
            {
                StopAllCoroutines();
                FinishPickup();
            }
            else ShowBody(false);
        }

        internal static void ClearViews()
        {
            foreach (var view in views.Values)
                if (view) view.Detach();
            views.Clear();
        }

        internal static Sprite Icon(GrabbableObject item)
        {
            if (!views.TryGetValue(item, out var view) || !view || !view.visibleModel ||
                !view.figure || !Midas.Foil) return null;
            // Two statues of the same enemy can have completely different silhouettes.
            if (view.iconAttempted) return view.icon;
            view.iconAttempted = true;
            var texture = IconRenderer.Draw(null, Midas.Foil, "Statue", true, false,
                view.figure.GetComponentsInChildren<MeshFilter>(true), view.figure.transform, view.figure.Shape);
            try
            {
                view.icon = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(.5f,.5f), 100f, 0, SpriteMeshType.FullRect);
                return view.icon;
            }
            catch { Destroy(texture); throw; }
        }

        internal void Show()
        {
            if (!Item || !Item.itemProperties || Data == null || Data.Length < 13) return;
            views[Item] = this;
            CookiesScrapsBase.Statues.SettingChanged += Toggle;
            Toggle(null, null);
            TrophySync.RequestPrice(this);
        }

        private void Toggle(object sender, EventArgs args)
        {
            if (!this || !Item || !Item.itemProperties) return;
            if (CookiesScrapsBase.Statues.Value && !anchor)
            {
                try { Build(); }
                catch (Exception ex)
                {
                    CookiesShared.ClientRuntime.WarnOnce("Keeping vanilla gold bar.", ex);
                    return;
                }
            }
            visibleModel = CookiesScrapsBase.Statues.Value && anchor;
            if (bars != null)
                foreach (var bar in bars) if (bar) bar.forceRenderingOff = visibleModel;
            if (scanner && (visibleModel || scanner.headerText == label))
                scanner.headerText = visibleModel ? label : originalText;
            if (collecting && !visibleModel)
            {
                StopAllCoroutines();
                FinishPickup();
            }
            ShowBody(visibleModel && gameObject.activeInHierarchy);
            enabled = visibleModel || corpse;
            if (anchor) SyncGripVisibility();
            VariantHotbar.Refresh(Item);
        }

        private Vector3 restPosition, handOffset;
        private Quaternion restRotation;
        private float restScale;
        private bool inHand;
        private const float HandRatio = .65f;
        // First-person fingers close to the right of the vanilla bar pivot.
        private static readonly Vector3 PalmOffset = new Vector3(.14f, -.018f, 0f);

        // The stock bar lies across the palm. Keep the figure upright without
        // rotating the shared item, its grab box or the player's hand.
        private void UpdateGripPose()
        {
            var holder = Item.playerHeldBy;
            if (Item.isHeld && holder && !Item.isPocketed)
            {
                bool firstPerson = holder == CookiesShared.ClientRuntime.Local && holder.gameplayCamera;
                var basis = firstPerson ? holder.gameplayCamera.transform : holder.transform;
                var hand = Quaternion.Inverse(anchor.transform.rotation) * basis.rotation;
                var model = figure.transform;
                if (!inHand) model.localScale = Vector3.one * (restScale * HandRatio);
                model.localRotation = hand;
                model.localPosition = hand * (firstPerson ? handOffset + PalmOffset : handOffset);
                inHand = true;
            }
            else if (inHand)
            {
                var model = figure.transform;
                model.localScale = Vector3.one * restScale;
                model.localRotation = restRotation;
                model.localPosition = restPosition;
                inHand = false;
            }
        }

        private void Build()
        {
            var model = new GameObject("Midas miniature").AddComponent<GoldStatue>();
            try
            {
                string name = TrophyPose.Build(Data, model);
                Bounds bounds = model.Shape;
                Vector3 s = bounds.size;
                float extent = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
                if (!(extent > .001f && extent < 1000)) throw new InvalidDataException("Empty statue");
                float scale = .54f / extent;
                var graphics = GetComponentsInChildren<Renderer>(true);
                var size = transform.lossyScale;
                if (Mathf.Abs(size.x) < .0001f || Mathf.Abs(size.y) < .0001f || Mathf.Abs(size.z) < .0001f)
                    throw new InvalidDataException("Invalid gold bar scale.");
                anchor = new GameObject("Statue grip");
                anchor.transform.SetParent(transform, false);
                anchor.transform.localScale = new Vector3(1 / size.x, 1 / size.y, 1 / size.z);
                var q = Quaternion.Inverse(Quaternion.Euler(Item.itemProperties.restingRotation));
                model.transform.SetParent(anchor.transform, false);
                model.transform.localRotation = q;
                model.transform.localScale = Vector3.one * scale;
                model.transform.localPosition = q * (Vector3.up * (s.y * scale * .5f - Item.itemProperties.verticalOffset)
                    - bounds.center * scale);
                restPosition = model.transform.localPosition;
                restRotation = q;
                restScale = scale;
                handOffset = (Vector3.up * (s.y * .42f) - bounds.center) * (scale * HandRatio);
                scanner = GetComponentInChildren<ScanNodeProperties>(true);
                originalText = scanner ? scanner.headerText : null;
                label = "Golden " + name + " statue";
                figure = model;
                parts = model.GetComponentsInChildren<MeshRenderer>(true);
                // Capture only the vanilla geometry that was visible before attaching
                // the miniature. Leave scanner, map markers and particle effects alone.
                for (int i = 0; i < graphics.Length; i++)
                {
                    var r = graphics[i];
                    if (!r || r.forceRenderingOff || (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) ||
                        r.gameObject.layer == 22 || r.gameObject.layer == 14)
                        graphics[i] = null;
                    else if (!original) original = r;
                }
                bars = graphics;
            }
            catch
            {
                Destroy(model.gameObject);
                if (anchor) Destroy(anchor);
                enabled = false;
                throw;
            }
        }

        private void Detach()
        {
            VariantHotbar.ReleasePrivateIcon(icon);
            icon = null;
            CookiesScrapsBase.Statues.SettingChanged -= Toggle;
            if (!ReferenceEquals(corpse, null))
            {
                StopAllCoroutines();
                FinishPickup();
            }
            if (!visibleModel)
            {
                if (anchor) Destroy(anchor);
                return;
            }
            visibleModel = false;
            enabled = false;
            if (bars != null)
                foreach (var bar in bars) if (bar) bar.forceRenderingOff = false;
            if (scanner && scanner.headerText == label) scanner.headerText = originalText;
            if (anchor) Destroy(anchor);
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(Item, null)) views.Remove(Item);
            Detach();
        }

        private bool SyncGripVisibility()
        {
            bool visible = visibleModel && !corpse && !Item.isPocketed && !Item.deactivated &&
                (!original || original.enabled);
            if (anchor.activeSelf == visible) return visible;

            // PocketItem disables the meshes before we hide the grip. EquipItem
            // skips inactive children, so restore only our miniature on reveal.
            // Leave forceRenderingOff to the detail and gold bar visibility rules.
            if (visible)
                foreach (var part in parts)
                    if (part && !part.enabled) part.enabled = true;
            anchor.SetActive(visible);
            return visible;
        }

        // Only the unheld miniature can lose small details. Keep the body, grab
        // target, hotbar pose and original full-size cast intact at any distance.
        private void UpdateDetails()
        {
            bool lite = CookiesScrapsBase.Performance.Value && !Item.isHeld;
            if (!lite && !reduced) return;
            if (lite && Time.unscaledTime < checkDetailAt) return;
            checkDetailAt = Time.unscaledTime + .35f;
            var round = StartOfRound.Instance;
            var camera = round ? round.activeCamera : null;
            bool far = lite && camera && (camera.transform.position - transform.position).sqrMagnitude > (reduced ? 100f : 144f);
            if (far == reduced) return;
            if (details == null)
            {
                var small = new List<Renderer>();
                foreach (var r in parts)
                    if (r && !r.forceRenderingOff && r.bounds.size.sqrMagnitude < .0169f) small.Add(r);
                // A fragmented model (e.g. a swarm) might consist only of tiny parts.
                details = small.Count == parts.Length ? Array.Empty<Renderer>() : small.ToArray();
            }
            foreach (var renderer in details) if (renderer) renderer.forceRenderingOff = far;
            reduced = far;
        }

        private void LateUpdate()
        {
            if (!Item) return;
            if (!visibleModel)
            {
                if (!corpse || Item.isHeld || Item.isHeldByEnemy || Item.isPocketed)
                    FinishPickup();
                return;
            }
            if (!anchor) return;
            if ((Item.isHeld || inHand) && figure) UpdateGripPose();
            if (!ReferenceEquals(corpse, null)) UpdateBody();
            if (SyncGripVisibility() && parts.Length > 1) UpdateDetails();
        }
    }
}
