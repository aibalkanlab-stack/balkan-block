using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace BalkanBlock.UI
{
    public static class UIFactory
    {
        public static readonly Color Background = new Color(0.035f, 0.065f, 0.10f, 1f);
        public static readonly Color Panel = new Color(0.075f, 0.12f, 0.17f, 0.96f);
        public static readonly Color PanelLight = new Color(0.11f, 0.18f, 0.23f, 0.96f);
        public static readonly Color Gold = new Color(0.96f, 0.68f, 0.16f, 1f);
        public static readonly Color Teal = new Color(0.16f, 0.68f, 0.62f, 1f);
        public static readonly Color Red = new Color(0.88f, 0.25f, 0.22f, 1f);
        public static readonly Color Text = new Color(0.95f, 0.94f, 0.89f, 1f);
        public static readonly Color Muted = new Color(0.58f, 0.67f, 0.72f, 1f);

        private static Font displayFont;
        private static Font bodyFont;
        private static Sprite backdropSprite;
        private static Sprite scrimSprite;

        public static Sprite BackdropSprite
        {
            get
            {
                if (backdropSprite != null)
                {
                    return backdropSprite;
                }

                const int size = 128;
                Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                Color[] pixels = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float nx = x / (float)(size - 1) - 0.5f;
                        float ny = y / (float)(size - 1) - 0.5f;
                        float stain = Mathf.Clamp01(1f - Mathf.Sqrt((nx + 0.18f) * (nx + 0.18f) + (ny - 0.12f) * (ny - 0.12f)) / 0.9f);
                        float grain = Mathf.Abs(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f) % 1f;
                        float fiber = Mathf.Abs(Mathf.Sin(x * 0.9f + y * 2.7f) * 0.5f + 0.5f);
                        float value = 0.055f + stain * 0.012f + grain * 0.010f + fiber * 0.004f;
                        pixels[y * size + x] = new Color(value * 1.06f, value * 1.02f, value * 0.94f, 1f);
                    }
                }

                texture.SetPixels(pixels);
                texture.Apply(false, false);
                backdropSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                return backdropSprite;
            }
        }

        public static Sprite ScrimSprite
        {
            get
            {
                if (scrimSprite != null)
                {
                    return scrimSprite;
                }

                const int height = 128;
                Texture2D texture = new Texture2D(1, height, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                for (int y = 0; y < height; y++)
                {
                    float t = y / (float)(height - 1);
                    float alpha = Mathf.SmoothStep(0f, 1f, 1f - t);
                    texture.SetPixel(0, y, new Color(0f, 0f, 0f, alpha));
                }

                texture.Apply(false, false);
                scrimSprite = Sprite.Create(texture, new Rect(0f, 0f, 1f, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                return scrimSprite;
            }
        }

        public static Font DisplayFont
        {
            get
            {
                if (displayFont == null)
                {
                    displayFont = Resources.Load<Font>("Fonts/BarlowCondensed-Black");
                }

                return displayFont != null ? displayFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
        }

        public static Font BodyFont
        {
            get
            {
                if (bodyFont == null)
                {
                    bodyFont = Resources.Load<Font>("Fonts/BarlowCondensed-Medium");
                }

                return bodyFont != null ? bodyFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
        }

        public static void EnsureEventSystem()
        {
            if (UnityEngine.Object.FindAnyObjectByType<EventSystem>() != null)
            {
                return;
            }

            GameObject go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        public static Image Image(string name, Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size, bool raycast = true)
        {
            RectTransform rect = Rect(name, parent, anchorMin, anchorMax, position, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        public static Image Image(string name, Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size, bool raycast = true)
        {
            Image image = Image(name, parent, color, anchorMin, anchorMax, position, size, raycast);
            image.rectTransform.pivot = pivot;
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = size;
            return image;
        }

        public static Text Label(string name, Transform parent, string value, int fontSize, Color color, TextAnchor alignment, Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size, FontStyle style = FontStyle.Normal)
        {
            RectTransform rect = Rect(name, parent, anchorMin, anchorMax, position, size);
            Text text = rect.gameObject.AddComponent<Text>();
            text.font = style == FontStyle.Bold ? DisplayFont : BodyFont;
            text.text = value;
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            Shadow shadow = rect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.45f);
            shadow.effectDistance = new Vector2(1f, -1f);
            return text;
        }

        public static Text Label(string name, Transform parent, string value, int fontSize, Color color, TextAnchor alignment, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size, FontStyle style = FontStyle.Normal)
        {
            Text text = Label(name, parent, value, fontSize, color, alignment, anchorMin, anchorMax, position, size, style);
            text.rectTransform.pivot = pivot;
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = size;
            return text;
        }

        public static Button Button(string name, Transform parent, string caption, Vector2 position, Vector2 size, Action onClick, Color? color = null, int fontSize = 22)
        {
            Image background = Image(name, parent, color ?? PanelLight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), position, size);
            Button button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            colors.selectedColor = new Color(1.05f, 1.05f, 1.05f, 1f);
            colors.fadeDuration = 0.12f;
            button.colors = colors;
            Label("Caption", background.transform, caption, fontSize, Text, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, FontStyle.Bold);
            button.onClick.AddListener(() => onClick?.Invoke());
            return button;
        }

        public static UnityEngine.UI.InputField InputField(string name, Transform parent, string value, int maxLength, Vector2 position, Vector2 size, int fontSize = 20)
        {
            Image background = Image(name, parent, new Color(0.025f, 0.05f, 0.075f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), position, size);
            RectTransform textArea = Rect("Text Area", background.transform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-20f, 0f));
            RectTransform textRect = Rect("Text", textArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Text text = textRect.gameObject.AddComponent<Text>();
            text.font = BodyFont;
            text.fontSize = fontSize;
            text.color = Text;
            text.supportRichText = false;
            text.alignment = TextAnchor.MiddleLeft;
            text.raycastTarget = false;
            UnityEngine.UI.InputField input = background.gameObject.AddComponent<UnityEngine.UI.InputField>();
            input.textComponent = text;
            input.placeholder = Label("Placeholder", textArea, value, fontSize, Muted, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            input.characterLimit = maxLength;
            input.contentType = UnityEngine.UI.InputField.ContentType.Alphanumeric;
            input.lineType = UnityEngine.UI.InputField.LineType.SingleLine;
            input.text = value;
            return input;
        }

        public static Slider Slider(string name, Transform parent, Vector2 position, float value, float min, float max, Action<float> onChanged)
        {
            RectTransform rect = Rect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), position, new Vector2(330f, 22f));
            Slider slider = rect.gameObject.AddComponent<Slider>();
            Image background = Image("Background", rect, new Color(0.04f, 0.07f, 0.09f, 1f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Image fill = Image("Fill", rect, Teal, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(80f, 0f), new Vector2(160f, 12f), false);
            Image handle = Image("Handle", rect, Text, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-145f, 0f), new Vector2(18f, 18f), false);
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = false;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.SetValueWithoutNotify(value);
            slider.onValueChanged.AddListener(changed =>
            {
                float normalized = Mathf.InverseLerp(min, max, changed);
                fill.rectTransform.sizeDelta = new Vector2(Mathf.Max(1f, normalized * 312f), 12f);
                fill.rectTransform.anchoredPosition = new Vector3(-156f + fill.rectTransform.sizeDelta.x * 0.5f, 0f, 0f);
                handle.rectTransform.anchoredPosition = new Vector2(-156f + normalized * 312f, 0f);
                onChanged?.Invoke(changed);
            });
            slider.onValueChanged.Invoke(value);
            return slider;
        }
    }
}
