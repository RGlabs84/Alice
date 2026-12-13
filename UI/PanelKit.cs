using SharedUI;
using UnityEngine;

namespace Alice.UI
{
    /// <summary>
    /// What Alice's two IMGUI windows share: building the theme, a few derived text styles, a floating tooltip, and the input-focus claim.
    /// The theme and focus code are the author's shared sources (libs-Tools/SharedUI); the rules below come from their notes:
    ///   - EnsureBuilt at the top of EVERY OnGUI (it is a handful of compares once built).
    ///   - UIFocus tokens are raised from Update, never from OnGUI (Unity runs every Update before any OnGUI, and the game has read the mouse by then).
    /// A window of Alice's is modal while it is open: it frees the cursor and stops the game reading the keyboard and mouse, like the inventory does.
    /// </summary>
    internal static class PanelKit
    {
        /// <summary>True once UIFocus's Harmony patches applied. Without them an IMGUI window cannot free the cursor, so no window opens.</summary>
        public static bool Available;

        private static GUIStyle? _cell;
        private static GUIStyle? _wrap;
        private static GUIStyle? _tooltip;
        private static GUIStyle? _builtFrom;
        private static Texture2D? _tooltipBackground;

        /// <summary>A left-aligned, non-bold table cell.</summary>
        public static GUIStyle Cell
        {
            get
            {
                Ensure();
                return _cell!;
            }
        }

        /// <summary>A wrapping paragraph.</summary>
        public static GUIStyle Wrap
        {
            get
            {
                Ensure();
                return _wrap!;
            }
        }

        /// <summary>What DrawTooltip drew last, and in which frame (Repaint only): read by the live test (phase U, U06 and U07).</summary>
        internal static string LastTipDrawn = "";
        internal static int LastTipFrame = -1;

        /// <summary>Call first thing in every window's OnGUI.</summary>
        public static void Begin()
        {
            // 0.15.1 (Menus schema rule 7 as amended 2026-12-13, the same fix as Away from Home's f164d54): GUI.tooltip is IMGUI's ONE global
            // string, not the window's, and nothing cleared it. With the mouse still, a closed window's tip was drawn by the next window. Each
            // window clears it first, here, so a tip is drawn only when a control set it in this window's own pass; DrawTooltip comes last.
            GUI.tooltip = string.Empty;
            GiltFrameTheme.EnsureBuilt(GiltFrameTheme.Gold, AliceConfig.PanelScale.Value);
            Ensure();
        }

        private static void Ensure()
        {
            // The derived styles hang off the theme's own; a theme rebuild replaces those objects, so rebuild ours when they change.
            if (_cell != null && ReferenceEquals(_builtFrom, GiltFrameTheme.Value))
            {
                return;
            }
            _builtFrom = GiltFrameTheme.Value;
            _cell = new GUIStyle(GiltFrameTheme.Value) { fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            _wrap = new GUIStyle(GiltFrameTheme.Value) { fontStyle = FontStyle.Normal, alignment = TextAnchor.UpperLeft, wordWrap = true, clipping = TextClipping.Overflow };

            if (_tooltipBackground == null)
            {
                _tooltipBackground = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; // HideAndDontSave: Unity must not collect it on the next scene load
                _tooltipBackground.SetPixel(0, 0, new Color(0.10f, 0.08f, 0.05f, 0.97f));
                _tooltipBackground.Apply();
            }
            _tooltip = new GUIStyle(GiltFrameTheme.Note)
            {
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(9, 9, 7, 7),
                normal = { background = _tooltipBackground, textColor = new Color(0.92f, 0.87f, 0.74f, 1f) },
            };
        }

        /// <summary>Raise (or drop) a window's claim on the cursor and the game's input. Call from Update.</summary>
        public static void Claim(string windowId, bool open)
        {
            UIFocus.SetWantsCursor(windowId, open);
            UIFocus.SetBlocksGameInput(windowId, open);
        }

        /// <summary>A coloured fragment for the theme's rich-text styles.</summary>
        public static string Tint(string text, string hex) => "<color=" + hex + ">" + text + "</color>";

        public static string On(string text) => Tint(text, GiltFrameTheme.HexOpen);

        public static string Off(string text) => Tint(text, GiltFrameTheme.HexLocked);

        public static string Muted(string text) => Tint(text, GiltFrameTheme.HexMuted);

        public static string Warn(string text) => Tint(text, "#E0C060");

        /// <summary>Draws the hovered control's tooltip next to the mouse. Call last in OnGUI, after every control.</summary>
        public static void DrawTooltip(Rect bounds)
        {
            string text = GUI.tooltip;
            if (string.IsNullOrEmpty(text) || _tooltip == null)
            {
                return;
            }
            if (Event.current.type == EventType.Repaint)
            {
                LastTipDrawn = text;
                LastTipFrame = Time.frameCount;
            }
            GUIContent content = new GUIContent(text);
            float width = Mathf.Min(GiltFrameTheme.S(300f), bounds.width - 24f);
            float height = _tooltip.CalcHeight(content, width);
            Vector2 mouse = Event.current.mousePosition;
            Rect box = new Rect(mouse.x + 16f, mouse.y + 22f, width, height);
            if (box.xMax > bounds.xMax - 8f)
            {
                box.x = Mathf.Max(bounds.x + 8f, bounds.xMax - 8f - width);
            }
            if (box.yMax > bounds.yMax - 8f)
            {
                box.y = Mathf.Max(bounds.y + 8f, mouse.y - height - 8f);
            }
            GUI.Label(box, content, _tooltip);
        }

        /// <summary>A window rectangle of the wanted size, centred on the screen, shrunk to fit small screens.</summary>
        public static Rect Centred(float wantedWidth, float wantedHeight)
        {
            float w = Mathf.Min(GiltFrameTheme.S(wantedWidth), Screen.width - 40f);
            float h = Mathf.Min(GiltFrameTheme.S(wantedHeight), Screen.height - 40f);
            return new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        }

        /// <summary>True when a vanilla full-screen UI that would fight an IMGUI window for the mouse is up.</summary>
        public static bool VanillaUiOpen() => InventoryGui.IsVisible() || Menu.IsVisible() || Minimap.IsOpen() || StoreGui.IsVisible() || TextInput.IsVisible() || Console.IsVisible();
    }
}
