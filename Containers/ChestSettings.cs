using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Crafting;
using Alice.Link;
using Alice.Production;
using Alice.UI;
using Alice.Vacuum;
using HarmonyLib;
using SharedUI;
using UnityEngine;

namespace Alice.Containers
{
    /// <summary>
    /// A chest's vacuum settings: collect on or off, what it collects (only what it already holds / a chosen list / everything nobody else wants), and its own reach.
    /// The settings live on the server (the chest itself is never written); this window only reads them (QueryContainerPrefs) and changes ONE field at a time
    /// (SetContainerPrefs with a field mask), showing whatever the server answers it stored. It moves no item. Opened with ChestSettingsKey while looking at a chest or with
    /// its window open; modal while open (cursor free, game input stopped).
    /// </summary>
    internal static class ChestSettings
    {
        private const string FocusId = "Alice.ChestSettings";
        private const int GraceFrames = 5;

        /// <summary>The server refuses a whole SetContainerPrefs when one filter token is longer than this (its ContainerPrefs.MaxTokenLength); the wire itself allows 96 bytes.</summary>
        private const int ServerTokenMaxLength = 64;

        private static bool _open;
        private static int _openedFrame;
        private static Rect _rect;
        private static Container? _target;
        private static ZdoRef _id;
        private static string _title = "";
        private static ContainerPrefsMsg? _prefs;
        private static bool _canEdit;
        private static bool _busy;
        private static string _status = "";
        private static float _statusUntil;
        private static Vector2 _scroll;

        public static bool IsOpen => _open;

        private static VacuumFlag ServerFlags => VacuumFeedback.ServerFlags;

        /// <summary>The window can be used: the vacuum feature is negotiated, the server answers chest settings, and the UI plumbing is in.</summary>
        public static bool Available() => PanelKit.Available && LinkClient.Has(Feature.VacuumCoop) && AliceConfig.VacuumCooperation.Value && (ServerFlags & VacuumFlag.Prefs) != 0;

        // ---- open / close / per frame (Update) ---------------------------------------------------------------------------

        public static void Clear()
        {
            if (_open)
            {
                Close();
            }
        }

        public static void Close()
        {
            _open = false;
            _target = null;
            _prefs = null;
            _busy = false;
            PanelKit.Claim(FocusId, false);
        }

        public static void Tick()
        {
            Player? player = Player.m_localPlayer;
            bool usable = Available() && player != null && !player.IsDead();
            if (_open && (!usable || _target == null || (Time.frameCount - _openedFrame > GraceFrames && PanelKit.VanillaUiOpen())))
            {
                Close();
            }
            if (usable && Hotkeys.IsDownExact(AliceConfig.ChestSettingsKey.Value))
            {
                if (_open)
                {
                    Close();
                }
                else
                {
                    TryOpen(player!);
                }
            }
            PanelKit.Claim(FocusId, _open);
        }

        /// <summary>
        /// The container behind what the player looks at. Usually on the hovered object or above it; but a piece that keeps its Container on
        /// a child with no collider (VANILLA-PIECE-INTEROP-FACTS section 5 - Away from Home's Keeper Stone, its store on child AFH_Store) has
        /// it BELOW the networked root, where GetComponentInParent never looks. An active child first; the inactive template only as a last resort.
        /// </summary>
        internal static Container? ContainerOf(GameObject hovered)
        {
            Container? container = hovered.GetComponentInParent<Container>();
            if (container != null)
            {
                return container;
            }
            ZNetView? root = hovered.GetComponentInParent<ZNetView>();
            if (root == null)
            {
                return null;
            }
            container = root.GetComponentInChildren<Container>(false);
            return container != null ? container : root.GetComponentInChildren<Container>(true);
        }

        private static void TryOpen(Player player)
        {
            InventoryGui? gui = InventoryGui.instance;
            Container? container = null;
            bool fromWindow = false;
            if (gui != null && InventoryGui.IsVisible() && gui.IsContainerOpen())
            {
                container = gui.m_currentContainer;
                fromWindow = true;
            }
            else if (!PanelKit.VanillaUiOpen() && player.TakeInput())
            {
                GameObject? hovered = player.GetHoverObject();
                container = hovered != null ? ContainerOf(hovered) : null;
            }
            if (container == null)
            {
                return; // not looking at a chest: the key is not ours to act on
            }
            if (!ChestStock.IsServerContainer(container))
            {
                Toasts.Show(AliceText.L("alice_cs_not_managed_vacuum"));
                return;
            }
            ZNetView? nview = container.m_rootObjectOverride != null ? container.m_rootObjectOverride.GetComponent<ZNetView>() : container.GetComponent<ZNetView>();
            ZdoRef? id = StationHover.IdOf(nview);
            if (id == null)
            {
                return;
            }
            if (fromWindow)
            {
                gui!.Hide(); // the two windows must never be up together: a click on ours would fall through to the inventory beneath it
            }

            _open = true;
            _openedFrame = Time.frameCount;
            _rect = default;
            _target = container;
            _id = id.Value;
            _title = Localization.instance.Localize(container.m_name);
            _prefs = null;
            _canEdit = false;
            _busy = false;
            _status = "";
            _scroll = Vector2.zero;
            Query();
        }

        // ---- the requests ------------------------------------------------------------------------------------------------------

        private static void Query()
        {
            QueryContainerPrefsReq request = new QueryContainerPrefsReq { Id = _id };
            ZdoRef asked = _id;
            _busy = LinkClient.Request(Op.QueryContainerPrefs, request.Write, (status, body) =>
            {
                if (!_open || asked != _id)
                {
                    return;
                }
                _busy = false;
                if (status == Status.Ok && body != null)
                {
                    ContainerPrefsView view = ContainerPrefsView.Read(body);
                    _prefs = view.Prefs;
                    _canEdit = view.CanEdit;
                    _status = "";
                }
                else
                {
                    Say(Why(status));
                }
            });
            if (!_busy)
            {
                Say(AliceText.L("alice_one_moment"));
            }
        }

        /// <summary>Changes the fields named in <paramref name="mask"/> only; the others in <paramref name="change"/> are ignored by the server.</summary>
        private static void Set(PrefsField mask, ContainerPrefsMsg change)
        {
            if (_busy || !_canEdit || !_open)
            {
                return;
            }
            SetContainerPrefsReq request = new SetContainerPrefsReq { Id = _id, Mask = mask, Prefs = change };
            ZdoRef asked = _id;
            _busy = LinkClient.Request(Op.SetContainerPrefs, request.Write, (status, body) =>
            {
                if (!_open || asked != _id)
                {
                    return;
                }
                _busy = false;
                if (status == Status.Ok && body != null)
                {
                    _prefs = ContainerPrefsMsg.Read(body); // exactly what the server stored (clamped, deduplicated)
                    Say(AliceText.L("alice_cs_saved"));
                }
                else
                {
                    Say(Why(status));
                }
            });
            if (!_busy)
            {
                Say(AliceText.L("alice_one_moment"));
            }
        }

        /// <summary>Another player edited this chest's settings while we show them.</summary>
        public static void OnChanged(ContainerPrefsChangedMsg changed)
        {
            if (_open && !_busy && changed.Id == _id)
            {
                _prefs = changed.Prefs;
                Say(AliceText.L("alice_cs_changed_elsewhere"));
            }
        }

        private static void Say(string text)
        {
            _status = text;
            _statusUntil = Time.unscaledTime + 4f;
        }

        private static string Why(Status status)
        {
            switch ((int)status)
            {
                case (int)Status.Denied:
                    return AliceText.L("alice_cs_denied");
                case (int)Status.OutOfRange:
                    return AliceText.L("alice_cs_too_far");
                case (int)Status.NotFound:
                    return AliceText.L("alice_cs_not_managed");
                case (int)Status.BadRequest:
                    return AliceText.L("alice_cs_refused");
                case (int)Status.Disabled:
                    return AliceText.L("alice_cs_disabled");
                case (int)Status.RateLimited:
                    return AliceText.L("alice_slow_down");
                case 255:
                    return AliceText.L("alice_no_answer");
                default:
                    return AliceText.L("alice_cs_failed", status);
            }
        }

        // ---- drawing (OnGUI) --------------------------------------------------------------------------------------------------

        public static void OnGUI()
        {
            if (!_open)
            {
                return;
            }
            PanelKit.Begin();
            Rect wanted = PanelKit.Centred(600f, 600f);
            if (!Mathf.Approximately(_rect.width, wanted.width) || !Mathf.Approximately(_rect.height, wanted.height))
            {
                _rect = wanted;
            }

            GiltFrameTheme.DrawWindow(_rect, AliceText.L("alice_cs_title"));
            Rect body = GiltFrameTheme.Body(_rect);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            GUILayout.Label(_title, GiltFrameTheme.SubTitle);
            GUILayout.Space(GiltFrameTheme.S(6f));

            ContainerPrefsMsg? prefs = _prefs;
            if (prefs == null)
            {
                GUILayout.Label(_busy ? PanelKit.Muted(AliceText.L("alice_asking")) : PanelKit.Warn(_status.Length > 0 ? _status : AliceText.L("alice_cs_no_answer")), GiltFrameTheme.Value);
                GUILayout.Space(GiltFrameTheme.S(8f));
                GUI.enabled = !_busy;
                if (GUILayout.Button(new GUIContent(AliceText.L("alice_cs_try_again"), AliceText.L("alice_cs_try_again_tip")), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(140f))))
                {
                    Query();
                }
                GUI.enabled = true;
            }
            else
            {
                if (!_canEdit)
                {
                    GUILayout.Label(PanelKit.Warn(AliceText.L("alice_cs_read_only")), GiltFrameTheme.Value);
                    GUILayout.Space(GiltFrameTheme.S(4f));
                }
                GUI.enabled = _canEdit && !_busy;
                DrawControls(prefs);
                GUI.enabled = true;
            }

            GUILayout.EndVertical();
            GUILayout.EndArea();

            string footer = Time.unscaledTime < _statusUntil && _status.Length > 0
                ? _status
                : AliceText.L("alice_footer_close", Hotkeys.Describe(AliceConfig.ChestSettingsKey.Value));
            GUI.Label(GiltFrameTheme.FooterLine(_rect), footer, GiltFrameTheme.Footer);
            PanelKit.DrawTooltip(_rect);
        }

        private static void DrawControls(ContainerPrefsMsg prefs)
        {
            float wide = GiltFrameTheme.S(170f);

            // Collect on or off.
            GUILayout.BeginHorizontal();
            GUILayout.Label(AliceText.L("alice_cs_collect"), GiltFrameTheme.Value, GUILayout.Width(GiltFrameTheme.S(300f)));
            string onOff = prefs.VacuumOn ? PanelKit.On(AliceText.L("alice_on")) : PanelKit.Off(AliceText.L("alice_off"));
            if (GUILayout.Button(new GUIContent(onOff, AliceText.L("alice_cs_collect_tip")), GiltFrameTheme.Button, GUILayout.Width(wide)))
            {
                Set(PrefsField.Vacuum, new ContainerPrefsMsg { VacuumOn = !prefs.VacuumOn });
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(GiltFrameTheme.S(8f));

            // What it collects.
            GUILayout.Label(AliceText.L("alice_cs_what"), GiltFrameTheme.Header);
            ModeButton(prefs, VacuumMode.MatchOnly, AliceText.L("alice_cs_mode_match"), AliceText.L("alice_cs_mode_match_tip"));
            ModeButton(prefs, VacuumMode.Filter, AliceText.L("alice_cs_mode_filter"), AliceText.L("alice_cs_mode_filter_tip"));
            ModeButton(prefs, VacuumMode.CatchAll, AliceText.L("alice_cs_mode_all"), AliceText.L("alice_cs_mode_all_tip"));
            GUILayout.Space(GiltFrameTheme.S(8f));

            // Reach.
            DrawReach(prefs);
            GUILayout.Space(GiltFrameTheme.S(8f));

            // The list.
            DrawFilter(prefs);
        }

        private static void ModeButton(ContainerPrefsMsg prefs, VacuumMode mode, string label, string tooltip)
        {
            bool selected = prefs.Mode == mode;
            string text = selected ? PanelKit.On("[x]  " + label) : "[   ]  " + label;
            if (GUILayout.Button(new GUIContent(text, tooltip), GiltFrameTheme.Button) && !selected)
            {
                Set(PrefsField.Mode, new ContainerPrefsMsg { Mode = mode });
            }
        }

        private static void DrawReach(ContainerPrefsMsg prefs)
        {
            float admin = LinkClient.Params.GetF32(ParamKey.VacuumRadius, 0f);
            // A radius stored while the server's own was larger still applies at most up to today's server radius: show what is really in force.
            float effective = prefs.Radius > 0f ? (admin > 0f ? Mathf.Min(prefs.Radius, admin) : prefs.Radius) : admin;
            string reach = admin <= 0f
                ? AliceText.L("alice_cs_reach_server")
                : prefs.Radius > 0f ? AliceText.L("alice_metres", effective.ToString("0")) : AliceText.L("alice_cs_reach_default", effective.ToString("0"));

            GUILayout.BeginHorizontal();
            GUILayout.Label(AliceText.L("alice_cs_reach", reach), GiltFrameTheme.Value, GUILayout.Width(GiltFrameTheme.S(300f)));
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && admin > 0f;
            float small = GiltFrameTheme.S(44f);
            if (GUILayout.Button(new GUIContent("-", AliceText.L("alice_cs_smaller_tip")), GiltFrameTheme.Button, GUILayout.Width(small)))
            {
                Set(PrefsField.Radius, new ContainerPrefsMsg { Radius = Mathf.Max(2f, Mathf.Round(effective) - 2f) });
            }
            if (GUILayout.Button(new GUIContent("+", AliceText.L("alice_cs_larger_tip")), GiltFrameTheme.Button, GUILayout.Width(small)))
            {
                float next = Mathf.Round(effective) + 2f;
                Set(PrefsField.Radius, new ContainerPrefsMsg { Radius = next >= admin ? 0f : next });
            }
            if (GUILayout.Button(new GUIContent(AliceText.L("alice_cs_default"), AliceText.L("alice_cs_default_tip")), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(100f))))
            {
                Set(PrefsField.Radius, new ContainerPrefsMsg { Radius = 0f });
            }
            GUI.enabled = wasEnabled;
            GUILayout.EndHorizontal();
        }

        private static void DrawFilter(ContainerPrefsMsg prefs)
        {
            int max = LinkClient.Params.GetU16(ParamKey.PrefsFilterMax, 16);
            GUILayout.Label(AliceText.L("alice_cs_chosen", prefs.Filter.Count, max), GiltFrameTheme.Header);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(GiltFrameTheme.S(120f)));
            if (prefs.Filter.Count == 0)
            {
                GUILayout.Label(PanelKit.Muted(prefs.Mode == VacuumMode.Filter ? AliceText.L("alice_cs_none_filter") : AliceText.L("alice_cs_none")), PanelKit.Wrap);
            }
            int remove = -1;
            for (int i = 0; i < prefs.Filter.Count; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(Localization.instance.Localize(prefs.Filter[i]), PanelKit.Cell, GUILayout.Width(GiltFrameTheme.S(300f)));
                if (GUILayout.Button(new GUIContent(AliceText.L("alice_cs_remove"), AliceText.L("alice_cs_remove_tip")), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(100f))))
                {
                    remove = i;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            if (remove >= 0)
            {
                List<string> rest = new List<string>(prefs.Filter);
                rest.RemoveAt(remove);
                Set(PrefsField.Filter, new ContainerPrefsMsg { Filter = rest });
            }

            GUILayout.Space(GiltFrameTheme.S(6f));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent(AliceText.L("alice_cs_learn"), AliceText.L("alice_cs_learn_tip")), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(220f))))
            {
                Learn(max);
            }
            if (GUILayout.Button(new GUIContent(AliceText.L("alice_cs_clear"), AliceText.L("alice_cs_clear_tip")), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(140f))))
            {
                Set(PrefsField.Filter, new ContainerPrefsMsg { Filter = new List<string>() });
            }
            GUILayout.EndHorizontal();
        }

        /// <summary>The list becomes the distinct item types the chest holds. Nothing is read from or written to the chest beyond looking at what it shows.</summary>
        private static void Learn(int max)
        {
            Inventory? inventory = _target != null ? _target.GetInventory() : null;
            if (inventory == null)
            {
                Say(AliceText.L("alice_cs_cannot_see"));
                return;
            }
            List<string> tokens = new List<string>();
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
            {
                string name = item.m_shared.m_name;
                if (name.StartsWith("$") && name.Length <= ServerTokenMaxLength && !tokens.Contains(name))
                {
                    tokens.Add(name);
                }
            }
            if (tokens.Count == 0)
            {
                Say(AliceText.L("alice_cs_empty"));
                return;
            }
            if (tokens.Count > max)
            {
                tokens.RemoveRange(max, tokens.Count - max);
                Say(AliceText.L("alice_cs_first_n", max));
            }
            Set(PrefsField.Mode | PrefsField.Filter, new ContainerPrefsMsg { Mode = VacuumMode.Filter, Filter = tokens });
        }
    }

    /// <summary>Tells the player the key exists: one grey line under a managed chest's own hover text. Cosmetic; the window works without it.</summary>
    internal static class ChestHoverPatches
    {
        [HarmonyPatch(typeof(Container), nameof(Container.GetHoverText))]
        internal static class HoverText
        {
            [HarmonyPostfix]
            private static void Postfix(Container __instance, ref string __result)
            {
                try
                {
                    if (!ChestSettings.Available() || string.IsNullOrEmpty(__result) || !ChestStock.IsServerContainer(__instance))
                    {
                        return;
                    }
                    __result += "\n<color=#9a9a9a>" + AliceText.L("alice_cs_hover", Hotkeys.Describe(AliceConfig.ChestSettingsKey.Value)) + "</color>";
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("chest hover", ex);
                }
            }
        }
    }
}
