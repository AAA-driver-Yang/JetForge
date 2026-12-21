using System.Collections.Generic;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace JetForge.UI
{
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed class JetForgePartIcons : MonoBehaviour
    {
        readonly List<EditorPartIcon> buttons = new List<EditorPartIcon>();

        // KSP rebuilds the grid after category changes and searches.
        void Start() => InvokeRepeating(nameof(RefreshIcons), 0f, 0.25f);

        void RefreshIcons()
        {
            var list = EditorPartList.Instance;
            if (!list || !list.partGrid || GameDatabase.Instance == null) return;
            list.partGrid.GetComponentsInChildren(false, buttons);
            foreach (var button in buttons)
            {
                string id = button.AvailPart?.name;
                if (id != "JetForgeEngine" && id != "JetForgeIntake") continue;
                if (button.GetComponent<JetForgeIconView>()) continue;
                var texture = GameDatabase.Instance.GetTexture("JetForge/Icons/" + id + "_icon", false);
                if (texture != null)
                    button.gameObject.AddComponent<JetForgeIconView>().Bind(button, texture);
            }
        }
    }

    public sealed class JetForgeIconView : MonoBehaviour
    {
        EditorPartIcon button;
        AvailablePart part;
        RawImage image;
        Transform hidden;

        public void Bind(EditorPartIcon owner, Texture texture)
        {
            button = owner;
            part = owner.AvailPart;
            image = new GameObject("JetForgeIcon", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = texture;
            var rect = image.rectTransform;
            rect.SetParent(owner.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        void LateUpdate()
        {
            if (!button || button.AvailPart != part || !image)
            {
                Destroy(this);
                return;
            }
            image.color = button.isGrey ? Color.gray : Color.white;
            var preview = button.PartIcon;
            if (preview && preview != transform && !transform.IsChildOf(preview) && preview.gameObject.activeSelf)
            {
                hidden = preview;
                hidden.gameObject.SetActive(false);
            }
        }

        void OnDestroy()
        {
            if (hidden) hidden.gameObject.SetActive(true);
            if (image) Destroy(image.gameObject);
        }
    }
}
