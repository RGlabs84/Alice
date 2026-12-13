using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using Alice.UI;
using SharedUI;
using UnityEngine;

namespace Alice.Production
{
    /// <summary>
    /// The production panel: every fireplace, smelter and kiln around the player, what the server's auto-supply last did for each, and the switches the hover keys already
    /// have (station / fuel / ore) plus the area buttons. It adds no new server ability: every click is the same SetStationPrefs or SetStationsInArea request the keys send,
    /// built by the same idempotent StationLogic, so the panel can never leave a station in a state nobody asked for. Opened with ProductionPanelKey; modal while open
    /// (cursor free, game input stopped, like the inventory); closed by the same key, by the game menu, or when the link goes.
    /// </summary>
    internal static class ProductionPanel
    {
        private const string FocusId = "Alice.ProductionPanel";
        private const float PollSeconds = 2f;
        private const float DefaultStationRange = 12f;

        private static bool _open;
        private static Rect _rect;
        private static Vector2 _scroll;
        private static List<StationStatus> _rows = new List<StationStatus>();
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>();
        private static float _nextPoll;
        private static bool _asking;
        private static bool _answered;
        private static string _note = "";
        private static float _noteUntil;

        public static bool IsOpen => _open;

        // ---- open / close / per frame (Update) ---------------------------------------------------------------------------

        public static void Open()
        {
            _open = true;
            _scroll = Vector2.zero;
            _rows = new List<StationStatus>();
            _answered = false;
            _note = "";
            _nextPoll = 0f;
            _rect = default;
        }

        public static void Close()
        {
            _open = false;
            _asking = false;
            PanelKit.Claim(FocusId, false);
        }

        public static void Clear()
        {
            if (_open)
            {
                Close();
            }
            _rows = new List<StationStatus>();
            Names.Clear();
        }

        /// <summary>Driven from Plugin.Update: the key, the reasons to close, the refresh, and the input claim (which must be raised here, never from OnGUI).</summary>
        public static void Tick()
        {
            Player? player = Player.m_localPlayer;
            bool usable = PanelKit.Available && LinkClient.Has(Feature.Production) && AliceConfig.ProductionEnabled.Value && player != null && !player.IsDead();
            if (_open && (!usable || PanelKit.VanillaUiOpen()))
            {
                Close();
            }
            if (usable && Hotkeys.IsDownExact(AliceConfig.ProductionPanelKey.Value))
            {
                if (_open)
                {
                    Close();
                }
                else if (player!.TakeInput() && !PanelKit.VanillaUiOpen())
                {
                    Open();
                }
            }
            if (_open && !_asking && Time.unscaledTime >= _nextPoll)
            {
                Poll();
            }
            PanelKit.Claim(FocusId, _open);
        }

        private static float Radius() => Mathf.Min(AliceConfig.PanelRadius.Value, LinkClient.Params.GetF32(ParamKey.AreaRadiusMax, 32f));

        private static void Poll()
        {
            _nextPoll = Time.unscaledTime + PollSeconds;
            QueryStationsReq query = new QueryStationsReq { Mode = QueryStationsReq.ModeAround, Radius = Radius() };
            _asking = LinkClient.Request(Op.QueryStations, query.Write, (status, body) =>
            {
                _asking = false;
                if (!_open)
                {
                    return;
                }
                if (status != Status.Ok || body == null)
                {
                    Note(AliceText.L("alice_pp_refresh_failed", StationText.Why(status)));
                    return;
                }
                List<StationStatus> list = StationStatus.ReadList(body);
                foreach (StationStatus s in list)
                {
                    StationCache.Put(s);
                }
                _rows = list;
                _answered = true;
            });
            if (!_asking)
            {
                _nextPoll = Time.unscaledTime + 0.5f; // could not even send (rate limit): soon, not now
            }
        }

        private static void Note(string text)
        {
            _note = text;
            _noteUntil = Time.unscaledTime + 4f;
        }

        // ---- the requests a click makes -------------------------------------------------------------------------------

        private static void Toggle(StationStatus s, StationFlags key)
        {
            SetStationPrefsReq request = StationLogic.Decide(s.Id, key, StationCache.Get(s.Id) ?? s);
            if (!LinkClient.Request(Op.SetStationPrefs, request.Write, (status, body) =>
            {
                if (status == Status.Ok && body != null)
                {
                    foreach (StationStatus changed in StationStatus.ReadList(body))
                    {
                        Apply(changed);
                    }
                    _nextPoll = Time.unscaledTime + 0.3f; // read the whole list again shortly
                }
                else
                {
                    Note(NameOf(s) + ": " + StationText.Why(status));
                }
            }))
            {
                Note(AliceText.L("alice_one_moment"));
            }
        }

        private static void Area(AreaAction action)
        {
            SetStationsInAreaReq request = new SetStationsInAreaReq { Action = action, Radius = Radius() };
            if (!LinkClient.Request(Op.SetStationsInArea, request.Write, (status, body) =>
            {
                if (status != Status.Ok || body == null)
                {
                    Note(AliceText.L("alice_pp_area_failed", StationText.Why(status)));
                    return;
                }
                List<StationStatus> changed = StationStatus.ReadList(body);
                foreach (StationStatus s in changed)
                {
                    Apply(s);
                }
                bool turnedOff = action == AreaAction.AllOff || action == AreaAction.KilnsOff;
                Note(changed.Count == 0 ? AliceText.L("alice_pp_nothing") : AliceText.L(turnedOff ? "alice_pp_switched_off" : "alice_pp_switched_on", changed.Count));
                _nextPoll = Time.unscaledTime + 0.3f;
            }))
            {
                Note(AliceText.L("alice_one_moment"));
            }
        }

        /// <summary>A station's fresh status goes into the cache and replaces its row in the list (the order stays put until the next full refresh).</summary>
        private static void Apply(StationStatus s)
        {
            StationCache.Put(s);
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Id == s.Id)
                {
                    _rows[i] = s;
                    return;
                }
            }
        }

        // ---- drawing (OnGUI) --------------------------------------------------------------------------------------------------

        public static void OnGUI()
        {
            if (!_open)
            {
                return;
            }
            Player? player = Player.m_localPlayer;
            if (player == null)
            {
                return;
            }
            PanelKit.Begin();
            Rect wanted = PanelKit.Centred(900f, 640f);   // wide enough for the status text beside three full-width switches
            if (!Mathf.Approximately(_rect.width, wanted.width) || !Mathf.Approximately(_rect.height, wanted.height))
            {
                _rect = wanted;
            }

            GiltFrameTheme.DrawWindow(_rect, AliceText.L("alice_pp_title"));
            Rect body = GiltFrameTheme.Body(_rect);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            DrawHeader();
            GUILayout.Space(GiltFrameTheme.S(6f));

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            DrawRows(player);
            GUILayout.EndScrollView();

            GUILayout.EndVertical();
            GUILayout.EndArea();

            string footer = Time.unscaledTime < _noteUntil
                ? _note
                : AliceText.L("alice_footer_close", Hotkeys.Describe(AliceConfig.ProductionPanelKey.Value));
            GUI.Label(GiltFrameTheme.FooterLine(_rect), footer, GiltFrameTheme.Footer);
            PanelKit.DrawTooltip(_rect);
        }

        private static void DrawHeader()
        {
            StationText.Count(_rows, out int total, out int running, out int off, out int attention);
            string summary = !_answered
                ? PanelKit.Muted(AliceText.L("alice_asking"))
                : total == 0
                    ? PanelKit.Muted(AliceText.L("alice_pp_none", Radius().ToString("0")))
                    : AliceText.L("alice_pp_count", total, Radius().ToString("0")) + "  " + PanelKit.On(AliceText.L("alice_pp_running", running))
                      + (attention > 0 ? "   " + PanelKit.Warn(AliceText.L("alice_pp_need", attention)) : "")
                      + (off > 0 ? "   " + PanelKit.Off(AliceText.L("alice_pp_off_count", off)) : "");
            GUILayout.Label(summary, GiltFrameTheme.Value);

            GUILayout.Space(GiltFrameTheme.S(4f));
            GUILayout.BeginHorizontal();
            if (AreaButton(AliceText.L("alice_pp_all_off"), AliceText.L("alice_pp_all_off_tip")))
            {
                Area(AreaAction.AllOff);
            }
            if (AreaButton(AliceText.L("alice_pp_all_on"), AliceText.L("alice_pp_all_on_tip")))
            {
                Area(AreaAction.AllOn);
            }
            if (AreaButton(AliceText.L("alice_pp_kilns_off"), AliceText.L("alice_pp_kilns_off_tip")))
            {
                Area(AreaAction.KilnsOff);
            }
            if (AreaButton(AliceText.L("alice_pp_kilns_on"), AliceText.L("alice_pp_kilns_on_tip")))
            {
                Area(AreaAction.KilnsOn);
            }
            GUILayout.FlexibleSpace();
            if (AreaButton(AliceText.L("alice_pp_refresh"), AliceText.L("alice_pp_refresh_tip")))
            {
                _nextPoll = 0f;
            }
            GUILayout.EndHorizontal();
        }

        private static bool AreaButton(string label, string tooltip)
        {
            return GUILayout.Button(new GUIContent(label, tooltip), GiltFrameTheme.Button, GUILayout.Width(GiltFrameTheme.S(104f)));
        }

        private static void DrawRows(Player player)
        {
            if (_rows.Count == 0)
            {
                return;
            }
            float range = LinkClient.Params.GetF32(ParamKey.StationRange, DefaultStationRange);
            Vector3 here = player.transform.position;
            foreach (StationStatus listed in _rows)
            {
                StationStatus s = StationCache.Get(listed.Id) ?? listed;
                float distance = Vector3.Distance(here, new Vector3(s.X, s.Y, s.Z));
                DrawRow(s, distance, distance <= range + 1f, range);
            }
        }

        private static void DrawRow(StationStatus s, float distance, bool near, float range)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(GiltFrameTheme.S(30f)));
            GUILayout.Label(NameOf(s), GiltFrameTheme.Value, GUILayout.Width(GiltFrameTheme.S(170f)));
            GUILayout.Label(distance.ToString("0") + " m", PanelKit.Cell, GUILayout.Width(GiltFrameTheme.S(54f)));
            GUILayout.Label(StatusText(s, near), PanelKit.Cell, GUILayout.ExpandWidth(true));

            GUI.enabled = near;
            float width = SwitchWidth();
            if (Switch(AliceText.L("alice_pp_station"), s.Enabled, AliceText.L("alice_pp_station_tip"), width))
            {
                Toggle(s, StationFlags.Enabled);
            }
            if (StationLogic.HasFuelHalf(s.Kind))
            {
                if (Switch(AliceText.L("alice_pp_fuel"), s.FuelOn, AliceText.L("alice_pp_fuel_tip"), width))
                {
                    Toggle(s, StationFlags.FuelOn);
                }
            }
            else
            {
                GUILayout.Space(width + 4f); // a kiln has no fuel
            }
            if (StationLogic.HasOreHalf(s.Kind))
            {
                string word = s.Kind == StationKind.Kiln ? "alice_pp_wood" : "alice_pp_ore";
                if (Switch(AliceText.L(word), s.OreOn, AliceText.L(word + "_tip"), width))
                {
                    Toggle(s, StationFlags.OreOn);
                }
            }
            else
            {
                GUILayout.Space(width + 4f);
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// One width for every switch button in a column of rows: the widest label in its widest state. A fixed 96 px fitted "Station  ON" but clipped "Station  OFF" to "itation OF"
        /// (seen in the graphics run of the live test): the text is measured with the game's own button style instead of guessed, so another font or a longer word cannot clip it again.
        /// </summary>
        private static float SwitchWidth()
        {
            float need = GiltFrameTheme.Button.CalcSize(new GUIContent(AliceText.L("alice_pp_station") + "  " + AliceText.L("alice_off"))).x + GiltFrameTheme.S(8f);
            return Mathf.Max(GiltFrameTheme.S(96f), need);
        }

        private static bool Switch(string label, bool on, string tooltip, float width)
        {
            string text = label + "  " + (on ? PanelKit.On(AliceText.L("alice_on")) : PanelKit.Off(AliceText.L("alice_off")));
            return GUILayout.Button(new GUIContent(text, tooltip), GiltFrameTheme.Button, GUILayout.Width(width));
        }

        private static string StatusText(StationStatus s, bool near)
        {
            string text;
            switch (StationText.HealthOf(s))
            {
                case StationText.Health.Off:
                    text = PanelKit.Off(AliceText.L("alice_off"));
                    break;
                case StationText.Health.NeedsAttention:
                    text = PanelKit.Warn(AliceText.L("alice_on") + "  " + StationText.Reason(s));
                    break;
                default:
                    string reason = StationText.Reason(s);
                    text = PanelKit.On(AliceText.L("alice_on")) + (reason.Length > 0 ? "  " + PanelKit.Muted(reason) : "");
                    break;
            }
            string byHand = StationText.ByHand(s);
            if (byHand.Length > 0)
            {
                text += "  " + PanelKit.Warn(byHand);
            }
            if (!near)
            {
                text += "  " + PanelKit.Muted(AliceText.L("alice_pp_walk_closer"));
            }
            return text;
        }

        /// <summary>The station's name in the player's language, from its prefab's own piece name.</summary>
        private static string NameOf(StationStatus s)
        {
            if (Names.TryGetValue(s.Prefab, out string cached))
            {
                return cached;
            }
            string name = s.Prefab;
            GameObject? prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(s.Prefab) : null;
            Piece? piece = prefab != null ? prefab.GetComponent<Piece>() : null;
            if (piece != null && !string.IsNullOrEmpty(piece.m_name))
            {
                name = Localization.instance.Localize(piece.m_name);
            }
            Names[s.Prefab] = name;
            return name;
        }
    }
}
