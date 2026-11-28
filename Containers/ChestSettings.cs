using System;
using System.Collections.Generic;
using AliceLink;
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
                container = hovered != null ? hovered.GetComponentInParent<Container>() : null;
            }
            if (container == null)
            {
                return; // not looking at a chest: the key is not ours to act on
            }
            if (!ContainerSpecs.IsListed(container))
            {
                Toasts.Show("The server does not manage this container's vacuum");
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
                Say("One moment, then try again");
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
                    Say("Saved");
                }
                else
                {
                    Say(Why(status));
                }
            });
            if (!_busy)
            {
                Say("One moment, then try again");
            }
        }

        /// <summary>Another player edited this chest's settings while we show them.</summary>
        public static void OnChanged(ContainerPrefsChangedMsg changed)
        {
            if (_open && !_busy && changed.Id == _id)
            {
                _prefs = changed.Prefs;
                Say("Changed by someone else");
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
                    return "This chest is private or inside a ward you are not on";
                case (int)Status.OutOfRange:
                    return "Too far from the chest";
                case (int)Status.NotFound:
                    return "The server does not manage this chest";
                case (int)Status.BadRequest:
                    return "The server refused those settings";
                case (int)Status.Disabled:
                    return "Chest settings are off on this server";
                case (int)Status.RateLimited:
                    return "Slow down a moment";
                case 255:
                    return "The server did not answer";
                default:
                    return "Request failed (" + status + ")";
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

            GiltFrameTheme.DrawWindow(_rect, "Chest settings");
            Rect body = GiltFrameTheme.Body(_rect);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            GUILayout.Label(_title, GiltFrameTheme.SubTitle);
            GUILayout.Space(GiltFrameTheme.S(6f));

            ContainerPrefsMsg? prefs = _prefs;
            if (prefs == null)
            {
                GUILayout.Label(_busy ? PanelKit.Muted("Asking the server...") : PanelKit.Warn(_status.Length > 0 ? _status : "No answer"), GiltFrameTheme.Value);
                GUILayout.Space(GiltFrameTheme.S(8f));
                GUI.enabled = !_busy;
                if (GUILayout.Button(new GUIContent("Try again", "Ask the server for this chest's settings again."), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(140f))))
                {
                    Query();
                }
                GUI.enabled = true;
            }
            else
            {
                if (!_canEdit)
                {
                    GUILayout.Label(PanelKit.Warn("You can look at this chest's settings but not change them."), GiltFrameTheme.Value);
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
                : Hotkeys.Describe(AliceConfig.ChestSettingsKey.Value) + " or Esc closes. Hover a button for help.";
            GUI.Label(GiltFrameTheme.FooterLine(_rect), footer, GiltFrameTheme.Footer);
            PanelKit.DrawTooltip(_rect);
        }

        private static void DrawControls(ContainerPrefsMsg prefs)
        {
            float wide = GiltFrameTheme.S(170f);

            // Collect on or off.
            GUILayout.BeginHorizontal();
            GUILayout.Label("Collect items from the ground", GiltFrameTheme.Value, GUILayout.Width(GiltFrameTheme.S(300f)));
            string onOff = prefs.VacuumOn ? PanelKit.On("ON") : PanelKit.Off("OFF");
            if (GUILayout.Button(new GUIContent(onOff, "Whether the server's vacuum puts items lying on the ground into this chest. Off: the chest is left alone (everything else the server does for it continues)."), GiltFrameTheme.Button, GUILayout.Width(wide)))
            {
                Set(PrefsField.Vacuum, new ContainerPrefsMsg { VacuumOn = !prefs.VacuumOn });
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(GiltFrameTheme.S(8f));

            // What it collects.
            GUILayout.Label("What it collects", GiltFrameTheme.Header);
            ModeButton(prefs, VacuumMode.MatchOnly, "Only what it already holds", "The default: an item type is collected only while this chest already holds some of it.");
            ModeButton(prefs, VacuumMode.Filter, "The items listed below", "The listed item types are collected even when the chest holds none of them yet.");
            ModeButton(prefs, VacuumMode.CatchAll, "Everything nobody else wants", "A sink: takes whatever no matching chest in reach wants or has room for. It always ranks below every chest that matches.");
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
                ? "the server's own"
                : effective.ToString("0") + " m" + (prefs.Radius > 0f ? "" : " (the server's own)");

            GUILayout.BeginHorizontal();
            GUILayout.Label("Reach:  " + reach, GiltFrameTheme.Value, GUILayout.Width(GiltFrameTheme.S(300f)));
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && admin > 0f;
            float small = GiltFrameTheme.S(44f);
            if (GUILayout.Button(new GUIContent("-", "Collect from a smaller distance around this chest (2 metres at a time, never below 2)."), GiltFrameTheme.Button, GUILayout.Width(small)))
            {
                Set(PrefsField.Radius, new ContainerPrefsMsg { Radius = Mathf.Max(2f, Mathf.Round(effective) - 2f) });
            }
            if (GUILayout.Button(new GUIContent("+", "Collect from a larger distance around this chest, up to the server's own reach."), GiltFrameTheme.Button, GUILayout.Width(small)))
            {
                float next = Mathf.Round(effective) + 2f;
                Set(PrefsField.Radius, new ContainerPrefsMsg { Radius = next >= admin ? 0f : next });
            }
            if (GUILayout.Button(new GUIContent("Default", "Use the server's own reach for this chest."), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(100f))))
            {
                Set(PrefsField.Radius, new ContainerPrefsMsg { Radius = 0f });
            }
            GUI.enabled = wasEnabled;
            GUILayout.EndHorizontal();
        }

        private static void DrawFilter(ContainerPrefsMsg prefs)
        {
            int max = LinkClient.Params.GetU16(ParamKey.PrefsFilterMax, 16);
            GUILayout.Label("Chosen items  (" + prefs.Filter.Count + " of " + max + ")", GiltFrameTheme.Header);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(GiltFrameTheme.S(120f)));
            if (prefs.Filter.Count == 0)
            {
                GUILayout.Label(PanelKit.Muted(prefs.Mode == VacuumMode.Filter ? "Nothing listed: in this mode the chest collects nothing extra. Use \"Learn from contents\"." : "Nothing listed."), PanelKit.Wrap);
            }
            int remove = -1;
            for (int i = 0; i < prefs.Filter.Count; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(Localization.instance.Localize(prefs.Filter[i]), PanelKit.Cell, GUILayout.Width(GiltFrameTheme.S(300f)));
                if (GUILayout.Button(new GUIContent("Remove", "Take this item type off the list."), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(100f))))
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
            if (GUILayout.Button(new GUIContent("Learn from contents", "Make the list the item types this chest holds right now (and switch to 'The items listed below'). The chest keeps collecting them after it runs empty."), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(220f))))
            {
                Learn(max);
            }
            if (GUILayout.Button(new GUIContent("Clear list", "Empty the list."), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(140f))))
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
                Say("Alice cannot see inside this chest yet");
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
                Say("The chest is empty: nothing to learn");
                return;
            }
            if (tokens.Count > max)
            {
                tokens.RemoveRange(max, tokens.Count - max);
                Say("Only the first " + max + " item types fit the list");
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
                    if (!ChestSettings.Available() || string.IsNullOrEmpty(__result) || !ContainerSpecs.IsListed(__instance))
                    {
                        return;
                    }
                    __result += "\n<color=#9a9a9a>[" + Hotkeys.Describe(AliceConfig.ChestSettingsKey.Value) + "] vacuum settings</color>";
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("chest hover", ex);
                }
            }
        }
    }
}
