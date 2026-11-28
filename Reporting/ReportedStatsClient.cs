using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using Alice.UI;
using UnityEngine;

namespace Alice.Reporting
{
    /// <summary>
    /// Shares a few of the player's numbers with a server's Discord bot (docs/R2-REPORTED-STATS-WIRE.md) - and only ever with the player's yes. Nothing is sent before it,
    /// the answer is kept per server in Alice's own config where the player can read and change it, and a change to "no" makes Alice ask exactly the servers it has reported
    /// to to forget the player. What is shared: deltas of the game's own per-character counters for crafts, pieces built, trees felled, kills, boss kills and boss last hits (read-only), and the
    /// best skill with the sum of all skill levels. Never a position, an item, a name or anything else. Reports go out at most once per the server's interval (60 s) and only when
    /// something changed; a crash loses at most one interval, which the server's notes say.
    /// </summary>
    internal static class ReportedStatsClient
    {
        /// <summary>Alice never reports faster than this, whatever the server says its minimum is.</summary>
        private const float IntervalFloorSeconds = 30f;

        /// <summary>How long after joining the consent window waits, so it does not greet the player in the middle of loading in.</summary>
        private const float AskDelaySeconds = 8f;

        private const float ClearRetrySeconds = 10f;

        private static readonly StatTracker Tracker = new StatTracker();

        private static string _server = "";
        private static float _seenAt;
        private static float _nextLook;
        private static bool _tracking;
        private static bool _active;
        private static bool _disabled;
        private static bool _asked;
        private static float _nextReport;
        private static bool _reportInFlight;
        private static bool _clearInFlight;
        private static float _nextClear;
        private static SkillSummary _lastSkills;
        private static bool _skillsSent;

        public static void OnLinkDeactivated()
        {
            _server = "";
            _nextLook = 0f;
            _tracking = false;
            _active = false;
            _disabled = false;
            _asked = false;
            _reportInFlight = false;
            _clearInFlight = false;
            _skillsSent = false;
        }

        private static float Interval() => Mathf.Max(LinkClient.Params.GetU16(ParamKey.ReportMinSeconds, 60), IntervalFloorSeconds);

        /// <summary>Per frame from the plugin. Cheap when the server does not offer the feature.</summary>
        public static void Update()
        {
            if (!LinkClient.Has(Feature.ReportedStats) || _disabled)
            {
                _active = false;
                return;
            }
            Player? player = Player.m_localPlayer;
            if (player == null || Game.instance == null)
            {
                return;
            }
            float now = Time.unscaledTime;
            if (_server.Length == 0)
            {
                _server = ConsentBook.Clean(ZNet.GetServerString());
                _seenAt = now;
            }
            if (!_tracking)
            {
                Tracker.Reset(ReadCounters()); // the baseline: everything on this server from now on counts, including before the player says yes
                _tracking = true;
            }
            if (now < _nextLook)
            {
                return; // the answer is read from config text; twice a second is plenty (and keeps a long session free of per-frame garbage)
            }
            _nextLook = now + 0.5f;

            ConsentAnswer effective = ConsentBook.Effective(AliceConfig.ShareStats.Value, ConsentBook.Get(AliceConfig.ReportedStatsServers.Value, _server));
            if (effective == ConsentAnswer.No)
            {
                _active = false;
                MaybeForget(now);
                return;
            }
            if (effective == ConsentAnswer.Unknown)
            {
                _active = false;
                MaybeAsk(player, now);
                return;
            }
            if (!_active)
            {
                _active = true;
                _nextReport = now + Interval();
            }
            if (now >= _nextReport)
            {
                Report(now);
            }
        }

        // ---- asking ----------------------------------------------------------------------------------------------------

        private static void MaybeAsk(Player player, float now)
        {
            if (_asked || !PanelKit.Available || now - _seenAt < AskDelaySeconds)
            {
                return;
            }
            if (player.IsDead() || PanelKit.VanillaUiOpen() || !player.TakeInput())
            {
                return;
            }
            _asked = true; // once per session: closing the window without an answer means ask again next time
            string server = _server;
            ConsentWindow.Show(server, (answer, never) =>
            {
                if (never)
                {
                    AliceConfig.ShareStats.Value = ShareMode.Never;
                }
                else
                {
                    AliceConfig.ReportedStatsServers.Value = ConsentBook.Set(AliceConfig.ReportedStatsServers.Value, server, answer);
                }
                LinkClient.Verbose("sharing statistics with this server: " + (never ? "never" : answer.ToString()));
            });
        }

        // ---- reporting -------------------------------------------------------------------------------------------------

        private static void Report(float now)
        {
            if (_reportInFlight || !LinkClient.CanRequest())
            {
                return;
            }
            _nextReport = now + Interval();

            List<ReportedStatDelta> deltas = Tracker.Pending(ReadCounters());
            SkillSummary skills = ReadSkills();
            if (deltas.Count == 0 && _skillsSent && skills.Equals(_lastSkills))
            {
                return; // nothing to say
            }

            ReportStatsReq request = new ReportStatsReq { Deltas = deltas, TopSkill = skills.Top, TopSkillLevel = skills.TopLevel, SkillLevelsSum = skills.Sum };
            string server = _server;
            _reportInFlight = LinkClient.Request(Op.ReportStats, request.Write, (status, body) =>
            {
                _reportInFlight = false;
                if (status == Status.Ok || status == Status.BadRequest)
                {
                    // Ok: the server has it. BadRequest: it will never accept this report as written - move on rather than resend it for ever.
                    Tracker.Acknowledge(deltas);
                    _lastSkills = skills;
                    _skillsSent = true;
                    if (status == Status.Ok && !ConsentBook.Contains(AliceConfig.ReportedStatsSent.Value, server))
                    {
                        AliceConfig.ReportedStatsSent.Value = ConsentBook.Add(AliceConfig.ReportedStatsSent.Value, server);
                    }
                }
                else if (status == Status.Disabled)
                {
                    _disabled = true; // the server switched it off: stop for the rest of this connection
                }
                // anything else (timeout, rate limit, busy): the baseline stays and the next report carries the sum
            });
        }

        // ---- withdrawing -------------------------------------------------------------------------------------------------

        /// <summary>The player's answer for this server is no: if Alice has ever reported to it, ask it to forget the player (once it has said so, the server leaves the list).</summary>
        private static void MaybeForget(float now)
        {
            if (_clearInFlight || now < _nextClear || !ConsentBook.Contains(AliceConfig.ReportedStatsSent.Value, _server) || !LinkClient.CanRequest())
            {
                return;
            }
            string server = _server;
            _clearInFlight = LinkClient.Request(Op.ClearReportedStats, null, (status, body) =>
            {
                _clearInFlight = false;
                if (status == Status.Ok || status == Status.Disabled)
                {
                    AliceConfig.ReportedStatsSent.Value = ConsentBook.Remove(AliceConfig.ReportedStatsSent.Value, server);
                    LinkClient.Verbose("asked the server to forget the reported statistics");
                }
                else
                {
                    _nextClear = Time.unscaledTime + ClearRetrySeconds;
                }
            });
        }

        // ---- reading the game ----------------------------------------------------------------------------------------

        /// <summary>The raw counters (bucket 0: PlayerProfile.IncrementStat always adds there, whether or not the character may earn achievements).</summary>
        private static Dictionary<ReportedStat, long> ReadCounters()
        {
            Dictionary<ReportedStat, long> map = new Dictionary<ReportedStat, long>();
            PlayerProfile? profile = Game.instance != null ? Game.instance.GetPlayerProfile() : null;
            PlayerProfile.PlayerStats? raw = profile != null && profile.m_playerStats.Length > 0 ? profile.m_playerStats[0] : null;
            if (raw == null)
            {
                return map;
            }
            map[ReportedStat.Crafts] = Read(raw, PlayerStatType.CraftsOrUpgrades);
            map[ReportedStat.Builds] = Read(raw, PlayerStatType.Builds);
            map[ReportedStat.Trees] = Read(raw, PlayerStatType.Tree);
            map[ReportedStat.BossLastHits] = Read(raw, PlayerStatType.BossLastHits);
            map[ReportedStat.Kills] = Read(raw, PlayerStatType.EnemyKills);
            map[ReportedStat.BossKills] = Read(raw, PlayerStatType.BossKills);
            return map;
        }

        private static long Read(PlayerProfile.PlayerStats stats, PlayerStatType type) => stats.m_stats.TryGetValue(type, out float value) ? (long)value : 0L;

        private static SkillSummary ReadSkills()
        {
            Player? player = Player.m_localPlayer;
            if (player == null)
            {
                return default;
            }
            List<KeyValuePair<string, float>> levels = new List<KeyValuePair<string, float>>();
            foreach (Skills.Skill skill in player.GetSkills().GetSkillList())
            {
                Skills.SkillType type = skill.m_info != null ? skill.m_info.m_skill : Skills.SkillType.None;
                if (type == Skills.SkillType.None || type == Skills.SkillType.All)
                {
                    continue;
                }
                levels.Add(new KeyValuePair<string, float>(type.ToString(), skill.m_level));
            }
            return SkillText.Summarise(levels);
        }
    }

    /// <summary>The one-time question: share my numbers with this server's Discord bot? Modal while open (cursor free, game input stopped); closed by an answer, the game menu or the link ending.</summary>
    internal static class ConsentWindow
    {
        private const string FocusId = "Alice.ConsentWindow";

        private static bool _open;
        private static string _server = "";
        private static Action<ConsentAnswer, bool>? _answer;

        public static bool IsOpen => _open;

        public static void Show(string server, Action<ConsentAnswer, bool> answer)
        {
            _open = true;
            _server = server;
            _answer = answer;
        }

        public static void Clear()
        {
            _open = false;
            _answer = null;
            PanelKit.Claim(FocusId, false);
        }

        public static void Tick()
        {
            Player? player = Player.m_localPlayer;
            if (_open && (!PanelKit.Available || !LinkClient.Has(Feature.ReportedStats) || player == null || player.IsDead() || PanelKit.VanillaUiOpen()))
            {
                Clear(); // closed without an answer: it will ask again next session
            }
            PanelKit.Claim(FocusId, _open);
        }

        public static void OnGUI()
        {
            if (!_open)
            {
                return;
            }
            PanelKit.Begin();
            Rect rect = PanelKit.Centred(560f, 440f);
            SharedUI.GiltFrameTheme.DrawWindow(rect, "Share with Discord?"); // the title strip holds about 22 capitals: "Share with the Discord bot?" was clipped at both ends (seen in the first graphics run)
            Rect body = SharedUI.GiltFrameTheme.Body(rect);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            GUILayout.Label("This server can show a few of your numbers to its players through a Discord bot: how many things you have crafted and built, creatures and bosses you have killed, trees you felled, boss last hits and your best skill.", PanelKit.Wrap);
            GUILayout.Space(SharedUI.GiltFrameTheme.S(6f));
            GUILayout.Label("It never sees where you are or what you carry, and nothing is sent unless you say yes here. You can change your mind at any time in the BepInEx config (section Sharing); the server then forgets your numbers the next time you join.", PanelKit.Wrap);
            GUILayout.FlexibleSpace();

            Action<ConsentAnswer, bool>? answer = _answer;
            if (GUILayout.Button(new GUIContent("Share on this server", "Send these numbers to this server's bot, about once a minute."), SharedUI.GiltFrameTheme.Button))
            {
                Answer(answer, ConsentAnswer.Yes, false);
            }
            if (GUILayout.Button(new GUIContent("Not on this server", "Send nothing to this server. You will not be asked here again."), SharedUI.GiltFrameTheme.Button))
            {
                Answer(answer, ConsentAnswer.No, false);
            }
            if (GUILayout.Button(new GUIContent("Never share", "Send nothing to any server and never ask again."), SharedUI.GiltFrameTheme.Button))
            {
                Answer(answer, ConsentAnswer.No, true);
            }
            GUILayout.EndVertical();
            GUILayout.EndArea();

            GUI.Label(SharedUI.GiltFrameTheme.FooterLine(rect), "Closing this (Esc) asks again next time.", SharedUI.GiltFrameTheme.Footer);
            PanelKit.DrawTooltip(rect);
        }

        private static void Answer(Action<ConsentAnswer, bool>? answer, ConsentAnswer value, bool never)
        {
            // The window closes in the same call; the stored answer is changed by the callback, which only edits Alice's own config.
            _open = false;
            try
            {
                answer?.Invoke(value, never);
            }
            catch (Exception ex)
            {
                AlicePlugin.Instance.Report("sharing answer", ex);
            }
        }
    }
}
