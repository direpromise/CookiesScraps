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
        private static readonly Dictionary<GrabbableObject, TrophyItem> views =
            new Dictionary<GrabbableObject, TrophyItem>();
        private static readonly Dictionary<uint, Sprite> icons = new Dictionary<uint, Sprite>();
        private Renderer original;
        private Renderer[] bars;
        private GameObject anchor;
        private MeshFilter[] parts;
        private GoldStatue figure;
        private BoxCollider grab;
        private Vector3 oldCenter, oldSize;
        private ScanNodeProperties scanner;
        private string originalText, label;
        private bool visibleModel;
        private uint kind;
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
                RestoreGrip();
                StartCoroutine(Collect());
                return;
            }
            if (fitted) return;
            float age = Time.time - dropTime;
            if (age < 1.5f && (!corpse.Landed || age < .4f ||
                (!Item.reachedFloorTarget && Item.fallTime < 1f))) return;

            corpse.StopFall();
            fitted = true;
            if (!grab) return;
            // The captured bounds exclude sparkle meshes and are independent of
            // camera culling. Project the rigid pose onto the vanilla grab box.
            var root = corpse.transform;
            var center = root.TransformPoint(corpse.Pivot);
            var ext = corpse.Shape.extents;
            if ((center - transform.position).sqrMagnitude > 9f)
            {
                // Keep an out-of-bounds cast over the loot, still full size.
                float height = Project(root.localToWorldMatrix, ext).y;
                var at = transform.position + Vector3.up * (height - Item.itemProperties.verticalOffset);
                root.position += at - center;
                center = at;
            }
            var local = Project(transform.worldToLocalMatrix * root.localToWorldMatrix, ext);
            var scale = Abs(transform.lossyScale);
            grab.center = transform.InverseTransformPoint(center);
            // Keep a usable center target on swarms and oversized enemies.
            grab.size = new Vector3(Mathf.Clamp(local.x * scale.x, .14f, 1.4f) / scale.x,
                                   Mathf.Clamp(local.y * scale.y, .14f, 1.4f) / scale.y,
                                   Mathf.Clamp(local.z * scale.z, .14f, 1.4f) / scale.z) * 2f;
        }

        private static Vector3 Project(Matrix4x4 m, Vector3 ext) =>
            Abs(m.MultiplyVector(Vector3.right * ext.x)) +
            Abs(m.MultiplyVector(Vector3.up * ext.y)) +
            Abs(m.MultiplyVector(Vector3.forward * ext.z));

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private void RestoreGrip()
        {
            if (!grab) return;
            grab.center = visibleModel ? gripCenter : oldCenter;
            grab.size = visibleModel ? gripSize : oldSize;
        }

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
            if (!collecting) RestoreGrip();
            collecting = false;
            if (anchor && Item) anchor.SetActive(visibleModel && !Item.isPocketed && !Item.deactivated);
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
            icons.Clear(); // VariantHotbar owns and releases the generated sprites.
        }

        internal static Sprite Icon(GrabbableObject item)
        {
            if (!views.TryGetValue(item, out var view) || !view || !view.visibleModel ||
                !view.figure || !Midas.Foil) return null;
            if (icons.TryGetValue(view.kind, out var icon)) return icon;
            icons[view.kind] = null;
            var texture = IconRenderer.Draw(null, Midas.Foil, "Statue", true, false,
                view.parts, view.figure.transform, view.figure.Shape);
            try
            {
                icon = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(.5f,.5f), 100f, 0, SpriteMeshType.FullRect);
                icons[view.kind] = icon;
                return icon;
            }
            catch { Destroy(texture); throw; }
        }

        internal void Show()
        {
            if (!Item || !Item.itemProperties || Data == null || Data.Length < 13) return;
            kind = BitConverter.ToUInt32(Data, 0);
            views[Item] = this;
            CookiesScrapsBase.Statues.SettingChanged += Toggle;
            Toggle(null, null);
        }

        private void Toggle(object sender, EventArgs args)
        {
            if (!this || !Item || !Item.itemProperties) return;
            if (CookiesScrapsBase.Statues.Value && !anchor)
            {
                try { Build(); }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CookiesScraps] Keeping vanilla model. " + ex.Message);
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
            RestoreGrip();
            ShowBody(visibleModel && gameObject.activeInHierarchy);
            enabled = visibleModel || corpse;
            if (anchor) anchor.SetActive(visibleModel && !corpse && !Item.isPocketed && !Item.deactivated);
            VariantHotbar.Refresh(Item);
        }

        private Vector3 gripCenter, gripSize;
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
                bool firstPerson = holder.IsOwner && holder.gameplayCamera;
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
                // Match the grab target to the visible miniature. Keep the
                // stock layer, interaction range, inventory weight and scan node.
                if (TryGetComponent<BoxCollider>(out var box))
                {
                    var center = model.transform.TransformPoint(bounds.center);
                    grab = box;
                    oldCenter = box.center;
                    oldSize = box.size;
                    gripCenter = transform.InverseTransformPoint(center);
                    Vector3 dimensions = Vector3.Max(Vector3.one * .25f, s * scale);
                    gripSize = Project(transform.worldToLocalMatrix * Matrix4x4.Rotate(transform.rotation * q), dimensions);
                }
                scanner = GetComponentInChildren<ScanNodeProperties>(true);
                originalText = scanner ? scanner.headerText : null;
                label = "Golden " + name + " statue";
                figure = model;
                parts = model.GetComponentsInChildren<MeshFilter>(true);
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
            if (grab) { grab.center = oldCenter; grab.size = oldSize; }
            if (anchor) Destroy(anchor);
        }

        private void OnDestroy()
        {
            if (!ReferenceEquals(Item, null)) views.Remove(Item);
            Detach();
        }

        // Use the stock bar mesh as a visibility signal even if the item cached
        // its renderer list before the pose arrived.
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
            for (int i = 0; i < bars.Length; i++)
            {
                var bar = bars[i];
                if (bar && !bar.forceRenderingOff) bar.forceRenderingOff = true;
            }
            if ((Item.isHeld || inHand) && figure) UpdateGripPose();
            if (!ReferenceEquals(corpse, null)) UpdateBody();
            bool visible = !corpse && !Item.isPocketed && !Item.deactivated && (!original || original.enabled);
            if (anchor.activeSelf != visible) anchor.SetActive(visible);
        }
    }
}
