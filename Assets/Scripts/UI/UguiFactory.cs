using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RadiationSim.UI
{
    internal readonly struct LabeledSlider
    {
        public readonly Slider Slider;
        public readonly Text ValueText;
        public readonly string Format;

        public LabeledSlider(Slider slider, Text valueText, string format)
        {
            Slider = slider;
            ValueText = valueText;
            Format = format;
        }

        public void Set(float value)
        {
            if (Slider == null) return;
            float clamped = Mathf.Clamp(value, Slider.minValue, Slider.maxValue);
            Slider.SetValueWithoutNotify(clamped);
            if (ValueText != null)
                ValueText.text = clamped.ToString(Format);
        }
    }

    internal sealed class UguiFactory : IDisposable
    {
        internal static readonly Color BgPanel = new Color(0.06f, 0.08f, 0.11f, 0.90f);
        internal static readonly Color BgHeader = new Color(0.04f, 0.06f, 0.09f, 0.96f);
        internal static readonly Color BgCard = new Color(0.11f, 0.14f, 0.19f, 0.94f);
        internal static readonly Color AccentCyan = new Color(0.12f, 0.78f, 0.95f, 1.0f);
        internal static readonly Color AccentAmber = new Color(0.95f, 0.64f, 0.12f, 1.0f);
        internal static readonly Color TextMain = new Color(0.92f, 0.95f, 0.98f, 1.0f);
        internal static readonly Color TextMuted = new Color(0.64f, 0.72f, 0.80f, 1.0f);

        private Font _uiFont;
        private bool _ownsFont;
        private Sprite _whiteSprite;

        public UguiFactory()
        {
            _uiFont = Font.CreateDynamicFontFromOSFont("Segoe UI", 16);
            _ownsFont = _uiFont != null;
            if (_uiFont == null)
                _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var tex = Texture2D.whiteTexture;
            _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        public void Dispose()
        {
            if (_whiteSprite != null)
            {
                UnityEngine.Object.Destroy(_whiteSprite);
                _whiteSprite = null;
            }
            if (_ownsFont && _uiFont != null)
            {
                UnityEngine.Object.Destroy(_uiFont);
                _uiFont = null;
                _ownsFont = false;
            }
        }

        public static void StretchFill(RectTransform rt)
        {
            SetRect(rt, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        }

        public static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
        }

        public static LayoutElement WithLayout(GameObject go, float w = -1f, float h = -1f, float minW = -1f, float flexW = -1f)
        {
            if (!go.TryGetComponent(out LayoutElement le))
                le = go.AddComponent<LayoutElement>();
            if (w >= 0f) le.preferredWidth = w;
            if (h >= 0f)
            {
                le.minHeight = h;
                le.preferredHeight = h;
            }
            if (minW >= 0f) le.minWidth = minW;
            if (flexW >= 0f) le.flexibleWidth = flexW;
            return le;
        }

        public GameObject CreatePanel(string name, Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size, bool raycast = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = color;
            img.raycastTarget = raycast;
            SetRect(img.rectTransform, anchorMin, anchorMax, pivot, pos, size);
            return go;
        }

        public RectTransform MakeScrollablePanel(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 offsetMin, Vector2 offsetMax, out GameObject panelObj)
        {
            panelObj = new GameObject(name);
            panelObj.transform.SetParent(parent, false);
            var img = panelObj.AddComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = BgPanel;
            img.raycastTarget = true;
            var prt = img.rectTransform;
            prt.anchorMin = anchorMin;
            prt.anchorMax = anchorMax;
            prt.pivot = pivot;
            prt.offsetMin = offsetMin;
            prt.offsetMax = offsetMax;

            var scroll = panelObj.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = 32f;

            var vp = new GameObject("Область_просмотра");
            vp.transform.SetParent(panelObj.transform, false);
            var vpImg = vp.AddComponent<Image>();
            vpImg.sprite = _whiteSprite;
            vpImg.raycastTarget = false;
            var vprt = vpImg.rectTransform;
            StretchFill(vprt);
            vp.AddComponent<Mask>().showMaskGraphic = false;

            var content = new GameObject("Содержимое");
            content.transform.SetParent(vp.transform, false);
            var crt = content.AddComponent<RectTransform>();
            SetRect(crt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);

            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 10);
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = vprt;
            scroll.content = crt;
            return crt;
        }

        public GameObject CreateSubGroup(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            var csf = go.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return go;
        }

        public GameObject CreateHorizontalRow(string name, Transform parent, float height, float spacing)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            WithLayout(go, h: height);
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            return go;
        }

        public void CreateSectionTitle(Transform parent, string title)
        {
            var t = CreateText("Раздел_" + title, parent, title, 12, AccentCyan, TextAnchor.MiddleLeft);
            t.fontStyle = FontStyle.Bold;
            WithLayout(t.gameObject, h: 20f);
        }

        public Text CreateText(string name, Transform parent, string text, int size, Color col, TextAnchor align)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _uiFont;
            t.fontSize = size;
            t.color = col;
            t.alignment = align;
            t.text = text;
            t.supportRichText = true;
            t.raycastTarget = false;
            return t;
        }

        public Button CreateButton(string name, Transform parent, string label, Color bgCol, out Text textComp)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = bgCol;
            img.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            textComp = CreateText("Подпись", go.transform, label, 12, TextMain, TextAnchor.MiddleCenter);
            StretchFill(textComp.rectTransform);
            return btn;
        }

        public Toggle CreateToggle(Transform parent, string label, Action<bool> onChanged)
        {
            var row = CreateHorizontalRow("Переключатель_" + label, parent, 24f, 8f);
            var hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            hlg.childAlignment = TextAnchor.MiddleLeft;

            var hitImg = row.AddComponent<Image>();
            hitImg.sprite = _whiteSprite;
            hitImg.color = Color.clear;
            hitImg.raycastTarget = true;

            var tog = row.AddComponent<Toggle>();
            tog.navigation = new Navigation { mode = Navigation.Mode.None };

            var box = CreatePanel("Флажок", row.transform, BgCard, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(20f, 20f));
            WithLayout(box, w: 20f, h: 20f, minW: 20f);
            var check = CreatePanel("Галочка", box.transform, AccentCyan, new Vector2(0.2f, 0.2f), new Vector2(0.8f, 0.8f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var lbl = CreateText("Подпись", row.transform, label, 12, TextMain, TextAnchor.MiddleLeft);
            WithLayout(lbl.gameObject, h: 22f, flexW: 1f);

            tog.targetGraphic = box.GetComponent<Image>();
            tog.graphic = check.GetComponent<Image>();
            tog.SetIsOnWithoutNotify(true);
            tog.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return tog;
        }

        public LabeledSlider CreateLabeledSlider(Transform parent, string label, float min, float max, float defVal, string fmt, Action<float> onChanged, bool wholeNumbers = false)
        {
            var row = new GameObject("Строка_слайдера_" + label);
            row.transform.SetParent(parent, false);
            WithLayout(row, h: 32f);

            var lbl = CreateText("Подпись", row.transform, label, 11, TextMuted, TextAnchor.UpperLeft);
            SetRect(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(-56f, 16f));

            var valText = CreateText("Значение", row.transform, defVal.ToString(fmt), 11, TextMain, TextAnchor.UpperRight);
            SetRect(valText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(54f, 16f));

            var slider = CreateBareSlider("Слайдер", row.transform, min, max, defVal);
            slider.wholeNumbers = wholeNumbers;
            SetRect(slider.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 16f));

            slider.onValueChanged.AddListener(v =>
            {
                valText.text = v.ToString(fmt);
                onChanged?.Invoke(v);
            });
            return new LabeledSlider(slider, valText, fmt);
        }

        public Slider CreateBareSlider(string name, Transform parent, float min, float max, float defVal)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            // Full-track hit area on root so dragging never leaks to ScrollRect or neighbor rows
            var hitArea = go.AddComponent<Image>();
            hitArea.sprite = _whiteSprite;
            hitArea.color = Color.clear;
            hitArea.raycastTarget = true;

            var bg = CreatePanel("Фон", go.transform, BgCard, new Vector2(0f, 0.30f), new Vector2(1f, 0.70f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var bgRt = bg.GetComponent<RectTransform>();
            bgRt.offsetMin = new Vector2(6f, 0f);
            bgRt.offsetMax = new Vector2(-6f, 0f);

            var fillArea = new GameObject("Область_заполнения");
            fillArea.transform.SetParent(go.transform, false);
            var fart = fillArea.AddComponent<RectTransform>();
            SetRect(fart, new Vector2(0f, 0.30f), new Vector2(1f, 0.70f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fart.offsetMin = new Vector2(6f, 0f);
            fart.offsetMax = new Vector2(-6f, 0f);

            var fill = CreatePanel("Заполнение", fillArea.transform, AccentCyan, Vector2.zero, new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var handleArea = new GameObject("Область_ползунка");
            handleArea.transform.SetParent(go.transform, false);
            var hart = handleArea.AddComponent<RectTransform>();
            StretchFill(hart);
            hart.offsetMin = new Vector2(6f, 0f);
            hart.offsetMax = new Vector2(-6f, 0f);

            var handle = CreatePanel("Ползунок", handleArea.transform, TextMain, new Vector2(0f, 0.1f), new Vector2(0f, 0.9f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(12f, 0f));

            var slider = go.AddComponent<Slider>();
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(defVal);
            return slider;
        }

        public Dropdown CreateDropdown(string name, Transform parent, string[] options)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = BgCard;
            img.raycastTarget = true;

            var dd = go.AddComponent<Dropdown>();
            dd.navigation = new Navigation { mode = Navigation.Mode.None };
            var caption = CreateText("Подпись", go.transform, options[0], 13, TextMain, TextAnchor.MiddleLeft);
            SetRect(caption.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), new Vector2(-8f, 0f), new Vector2(-24f, 0f));
            dd.captionText = caption;

            var tpl = CreatePanel("Шаблон_списка", go.transform, BgHeader, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -2f), new Vector2(0f, 132f), raycast: true);
            var scroll = tpl.AddComponent<ScrollRect>();

            var vp = new GameObject("Область_просмотра");
            vp.transform.SetParent(tpl.transform, false);
            var vpImg = vp.AddComponent<Image>();
            vpImg.sprite = _whiteSprite;
            StretchFill(vpImg.rectTransform);
            vp.AddComponent<Mask>().showMaskGraphic = false;

            var content = new GameObject("Содержимое");
            content.transform.SetParent(vp.transform, false);
            var crt = content.AddComponent<RectTransform>();
            SetRect(crt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 30f));

            var itemGo = new GameObject("Пункт");
            itemGo.transform.SetParent(content.transform, false);
            var itemBg = itemGo.AddComponent<Image>();
            itemBg.sprite = _whiteSprite;
            itemBg.color = BgPanel;
            SetRect(itemBg.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 30f));
            var itemToggle = itemGo.AddComponent<Toggle>();
            itemToggle.targetGraphic = itemBg;
            var itemLbl = CreateText("Подпись_пункта", itemGo.transform, "Вариант", 12, TextMain, TextAnchor.MiddleLeft);
            SetRect(itemLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), new Vector2(6f, 0f), new Vector2(-12f, 0f));

            scroll.viewport = vpImg.rectTransform;
            scroll.content = crt;
            dd.template = tpl.GetComponent<RectTransform>();
            dd.itemText = itemLbl;
            tpl.SetActive(false);

            dd.AddOptions(new List<string>(options));
            return dd;
        }
    }
}
