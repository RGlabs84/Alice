#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Alice
{
    /// <summary>
    /// 9L (0.15.1, libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md, after Njord 2.1.2): every string a player sees, by token, in the player's
    /// game language. Plain C# (no game types), so tests/LinkTests compiles it with the pure text classes (StationText, VacuumText, FillMath)
    /// and their English output is tested unchanged. The game side (embedded languages, player overrides, the language the game is set to)
    /// is AliceLocalization.cs, which calls <see cref="SetCurrent"/>.
    ///
    /// Alice draws IMGUI windows and builds toasts and hover lines itself, so she looks words up here (<see cref="L"/>), never through
    /// Localization.Localize: no cache churn every frame, and a chest's or player's name with a "$" in it is never read as a token.
    /// Values go in as $1, $2 ... so each language may order them freely. Config names and descriptions, the log and key names stay English.
    /// </summary>
    public static class AliceText
    {
        /// <summary>The English source. Translations/English/alice.json must say exactly the same (tools/check_translations.py).</summary>
        public static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            // shared words
            { "alice_on", "ON" },
            { "alice_off", "OFF" },
            { "alice_one_moment", "One moment, then try again" },
            { "alice_wl_one_moment", "Wonderland: one moment, then try again" },
            { "alice_slow_down", "Slow down a moment" },
            { "alice_no_answer", "The server did not answer" },
            { "alice_footer_close", "$1 or Esc closes. Hover a button for help." },
            { "alice_metres", "$1 m" },
            { "alice_unbound", "(unbound)" },
            { "alice_in_use", "In use" },
            { "alice_asking", "Asking the server..." },
            // chest settings
            { "alice_cs_title", "Chest settings" },
            { "alice_cs_not_managed_vacuum", "The server does not manage this container's vacuum" },
            { "alice_cs_saved", "Saved" },
            { "alice_cs_changed_elsewhere", "Changed by someone else" },
            { "alice_cs_denied", "This chest is private or inside a ward you are not on" },
            { "alice_cs_too_far", "Too far from the chest" },
            { "alice_cs_not_managed", "The server does not manage this chest" },
            { "alice_cs_refused", "The server refused those settings" },
            { "alice_cs_disabled", "Chest settings are off on this server" },
            { "alice_cs_failed", "Request failed ($1)" },
            { "alice_cs_no_answer", "No answer" },
            { "alice_cs_read_only", "You can look at this chest's settings but not change them." },
            { "alice_cs_try_again", "Try again" },
            { "alice_cs_try_again_tip", "Ask the server for this chest's settings again." },
            { "alice_cs_collect", "Collect items from the ground" },
            { "alice_cs_collect_tip", "Whether the server's vacuum puts items lying on the ground into this chest. Off: the chest is left alone (everything else the server does for it continues)." },
            { "alice_cs_what", "What it collects" },
            { "alice_cs_mode_match", "Only what it already holds" },
            { "alice_cs_mode_match_tip", "The default: an item type is collected only while this chest already holds some of it." },
            { "alice_cs_mode_filter", "The items listed below" },
            { "alice_cs_mode_filter_tip", "The listed item types are collected even when the chest holds none of them yet." },
            { "alice_cs_mode_all", "Everything nobody else wants" },
            { "alice_cs_mode_all_tip", "A sink: takes whatever no matching chest in reach wants or has room for. It always ranks below every chest that matches." },
            { "alice_cs_reach_server", "the server's own" },
            { "alice_cs_reach_default", "$1 m (the server's own)" },
            { "alice_cs_reach", "Reach:  $1" },
            { "alice_cs_smaller_tip", "Collect from a smaller distance around this chest (2 metres at a time, never below 2)." },
            { "alice_cs_larger_tip", "Collect from a larger distance around this chest, up to the server's own reach." },
            { "alice_cs_default", "Default" },
            { "alice_cs_default_tip", "Use the server's own reach for this chest." },
            { "alice_cs_chosen", "Chosen items  ($1 of $2)" },
            { "alice_cs_none_filter", "Nothing listed: in this mode the chest collects nothing extra. Use \"Learn from contents\"." },
            { "alice_cs_none", "Nothing listed." },
            { "alice_cs_remove", "Remove" },
            { "alice_cs_remove_tip", "Take this item type off the list." },
            { "alice_cs_learn", "Learn from contents" },
            { "alice_cs_learn_tip", "Make the list the item types this chest holds right now (and switch to 'The items listed below'). The chest keeps collecting them after it runs empty." },
            { "alice_cs_clear", "Clear list" },
            { "alice_cs_clear_tip", "Empty the list." },
            { "alice_cs_cannot_see", "Alice cannot see inside this chest yet" },
            { "alice_cs_empty", "The chest is empty: nothing to learn" },
            { "alice_cs_first_n", "Only the first $1 item types fit the list" },
            { "alice_cs_hover", "[$1] vacuum settings" },
            // quick stack
            { "alice_qs_nothing", "Nothing in your bag to stack" },
            { "alice_qs_no_chest", "No nearby chest holds anything from your bag" },
            { "alice_qs_stacked_1_1", "Stacked $1 item into $2 chest" },
            { "alice_qs_stacked_1_n", "Stacked $1 item into $2 chests" },
            { "alice_qs_stacked_n_1", "Stacked $1 items into $2 chest" },
            { "alice_qs_stacked_n_n", "Stacked $1 items into $2 chests" },
            { "alice_qs_none_stacked", "Nothing could be stacked (the chests are full or in use)" },
            // crafting from chests
            { "alice_craft_in_chests", "$1 in nearby chests" },
            { "alice_craft_not_enough", "Not enough materials in your inventory or the nearby chests" },
            { "alice_craft_make_room", "Make room in your inventory for $1 of these first" },
            { "alice_craft_too_long", "This craft takes $1 s but the server holds chest materials for only $2 s" },
            { "alice_craft_late", "Wonderland: the chests did not answer in time - nothing was used" },
            { "alice_craft_ran_out", "The chest reservation ran out - nothing was used" },
            { "alice_craft_bag_changed", "Your inventory changed - nothing was used" },
            { "alice_craft_from_chests", "From chests: $1" },
            { "alice_craft_no_answer", "Wonderland: the chests did not answer - nothing was used" },
            { "alice_craft_insufficient", "Not enough of that in the nearby chests any more" },
            { "alice_craft_busy", "A chest is open - try again in a moment" },
            { "alice_craft_out_of_range", "The chests are too far from the crafting station" },
            { "alice_craft_denied", "Not allowed to use the chests here" },
            { "alice_craft_disabled", "This server has crafting from chests off" },
            { "alice_craft_timed_out", "Wonderland did not answer - nothing was used" },
            { "alice_craft_failed", "Crafting from chests failed ($1) - nothing was used" },
            // the vacuum
            { "alice_vac_toast", "Vacuum: $1" },
            { "alice_vac_a_chest", "a chest" },
            { "alice_vac_more", "+$1 more" },
            { "alice_vac_more_chest_one", "(+$1 more chest)" },
            { "alice_vac_more_chest_many", "(+$1 more chests)" },
            // Shift+E fill
            { "alice_fill_nothing_added", "nothing added" },
            { "alice_fill_split", "($1 from your bag, $2 from chests)" },
            { "alice_fill_from_chests", "(from chests)" },
            { "alice_fill_from_bag", "(from your bag)" },
            { "alice_fill_full_suffix", "- full" },
            { "alice_fill_busy", "$1: still filling - one moment" },
            { "alice_fill_handing_over", "$1: another player's game is handing this over - try again in a moment (nothing was used)" },
            { "alice_fill_already_full", "$1: already full" },
            { "alice_fill_none_anywhere", "$1: no $2 in your bag or the chests near you" },
            { "alice_fill_none_bag", "$1: no $2 in your bag" },
            { "alice_fill_chests_wait", "the chests: one moment" },
            { "alice_fill_unreachable", "$1: the station could not be reached - nothing was used" },
            { "alice_fill_nothing_because", "$1: nothing added ($2)" },
            { "alice_fill_not_taken", "- the station did not take them, nothing was used" },
            { "alice_fill_partial", "- only $1 of $2 arrived; nothing more was used" },
            { "alice_fill_fuel", "fuel" },
            { "alice_fill_insufficient", "the chests hold less than it looked" },
            { "alice_fill_busy_chest", "a chest is open or busy" },
            { "alice_fill_disabled", "this server has taking from chests off" },
            { "alice_fill_slow", "the chests: slow down a moment" },
            { "alice_fill_no_answer", "the chests did not answer" },
            // stations: words shared by the hover line, the panel and the toasts
            { "alice_st_wood", "wood" },
            { "alice_st_ore", "ore" },
            { "alice_st_fed_ago", "fed $1 ago" },
            { "alice_st_full", "full" },
            { "alice_st_no_fuel", "no fuel in reach" },
            { "alice_st_no_wood", "no wood in reach" },
            { "alice_st_no_ore", "no ore in reach" },
            { "alice_st_kiln_filter", "kiln filter: no allowed wood in reach" },
            { "alice_st_waiting_owner", "waiting for its owner's game" },
            { "alice_st_blocked", "blocked" },
            { "alice_st_both_by_hand", "fuel and $1 by hand" },
            { "alice_st_fuel_by_hand", "fuel by hand" },
            { "alice_st_ore_by_hand", "$1 by hand" },
            { "alice_st_never", "never" },
            { "alice_st_seconds", "$1 s" },
            { "alice_st_minutes", "$1 min" },
            { "alice_st_hours", "$1 h" },
            { "alice_st_denied", "not allowed here" },
            { "alice_st_too_far", "too far away" },
            { "alice_st_busy", "busy, try again" },
            { "alice_st_disabled", "this server has station controls off" },
            { "alice_st_slow", "slow down" },
            { "alice_st_not_fed", "the server does not auto-feed this one" },
            { "alice_st_no_answer", "the server did not answer" },
            { "alice_st_failed", "request failed ($1)" },
            { "alice_st_checking", "Auto-supply: checking..." },
            { "alice_st_supply_off", "Auto-supply OFF" },
            { "alice_st_supply_on", "Auto-supply ON" },
            { "alice_st_fuel_hand", "fuel: by hand" },
            { "alice_st_ore_hand", "$1: by hand" },
            { "alice_st_key_switch", "[$1] switch" },
            { "alice_st_key_fuel", "[$1] fuel" },
            { "alice_st_key_ore", "[$1] $2" },
            { "alice_st_key_fill", "[Shift+E] fill" },
            { "alice_st_fire_no_ore", "$1: a fire has no ore to feed" },
            { "alice_st_kiln_no_fuel", "$1: it has no fuel to feed (it is fed wood)" },
            { "alice_st_stations_why", "Stations: $1" },
            { "alice_st_area_none_off", "No station within $1 m needed switching off" },
            { "alice_st_area_none_on", "No station within $1 m needed switching on" },
            { "alice_st_area_off", "$1 station(s) within $2 m switched off" },
            { "alice_st_area_on", "$1 station(s) within $2 m switched on" },
            { "alice_st_verb_on", "auto-supply ON" },
            { "alice_st_verb_off", "auto-supply OFF" },
            { "alice_st_verb_fuel_auto", "fuel is fed automatically" },
            { "alice_st_verb_fuel_hand", "fuel is yours to feed" },
            { "alice_st_verb_ore_auto", "ore is fed automatically" },
            { "alice_st_verb_ore_hand", "ore is yours to feed" },
            { "alice_st_verb_updated", "updated" },
            // the production panel
            { "alice_pp_title", "Production" },
            { "alice_pp_refresh_failed", "Could not refresh: $1" },
            { "alice_pp_area_failed", "Area switch: $1" },
            { "alice_pp_nothing", "Nothing needed switching" },
            { "alice_pp_switched_off", "$1 station(s) switched off" },
            { "alice_pp_switched_on", "$1 station(s) switched on" },
            { "alice_pp_none", "No fireplace, smelter or kiln within $1 m" },
            { "alice_pp_count", "$1 within $2 m:" },
            { "alice_pp_running", "$1 running" },
            { "alice_pp_need", "$1 need something" },
            { "alice_pp_off_count", "$1 off" },
            { "alice_pp_all_off", "All off" },
            { "alice_pp_all_off_tip", "Switch the auto-supply OFF for every station in the list (each keeps any fuel or ore choice you made)." },
            { "alice_pp_all_on", "All on" },
            { "alice_pp_all_on_tip", "Switch the auto-supply back ON for every station in the list. Like the /thumbsup emote this also resets any fuel/ore-by-hand choices to automatic." },
            { "alice_pp_kilns_off", "Kilns off" },
            { "alice_pp_kilns_off_tip", "Switch the auto-supply off for the charcoal kilns only." },
            { "alice_pp_kilns_on", "Kilns on" },
            { "alice_pp_kilns_on_tip", "Switch the auto-supply back on for the charcoal kilns only." },
            { "alice_pp_refresh", "Refresh" },
            { "alice_pp_refresh_tip", "Ask the server again now. The list also refreshes by itself every couple of seconds." },
            { "alice_pp_station", "Station" },
            { "alice_pp_station_tip", "Switch this station's whole auto-supply on or off (the same switch as the H key and the /nonono and /thumbsup emotes)." },
            { "alice_pp_fuel", "Fuel" },
            { "alice_pp_fuel_tip", "Let the server feed this station's fuel, or feed it yourself." },
            { "alice_pp_wood", "Wood" },
            { "alice_pp_wood_tip", "Let the server feed this station's wood, or feed it yourself." },
            { "alice_pp_ore", "Ore" },
            { "alice_pp_ore_tip", "Let the server feed this station's ore, or feed it yourself." },
            { "alice_pp_walk_closer", "(walk closer to switch)" },
            // the sharing window
            { "alice_share_title", "Share with Discord?" },
            { "alice_share_what", "This server can show a few of your numbers to its players through a Discord bot: how many things you have crafted and built, creatures and bosses you have killed, trees you felled, boss last hits and your best skill." },
            { "alice_share_privacy", "It never sees where you are or what you carry, and nothing is sent unless you say yes here. You can change your mind at any time in the BepInEx config (section Sharing); the server then forgets your numbers the next time you join." },
            { "alice_share_yes", "Share on this server" },
            { "alice_share_yes_tip", "Send these numbers to this server's bot, about once a minute." },
            { "alice_share_no", "Not on this server" },
            { "alice_share_no_tip", "Send nothing to this server. You will not be asked here again." },
            { "alice_share_never", "Never share" },
            { "alice_share_never_tip", "Send nothing to any server and never ask again." },
            { "alice_share_footer", "Closing this (Esc) asks again next time." },
            // Wonderland's own words to players (it is server-only and sends English to every client, vanilla ones included).
            // Each English text must equal what Wonderland sends, $1 $2 standing for the values (tools/check_translations.py checks
            // that against ../Wonderland). Alice swaps a matching line for the player's language as it arrives (AliceText.FromWire).
            { "alice_wire_no_station", "Wonderland: no kiln, smelter or fire within $1m" },
            { "alice_wire_supply_off", "$1: auto-supply OFF" },
            { "alice_wire_supply_on", "$1: auto-supply ON" },
            { "alice_wire_cache_empty", "Wonderland: the item cache is empty, nothing to recover" },
            { "alice_wire_cache_recovered", "Wonderland: recovered $1 cached stack(s) at your feet" },
            { "alice_wire_cache_not_dropped", "Wonderland: $1 cached stack(s) ($2 items) could not be dropped here" },
            { "alice_wire_equipment", "Security violation: Unauthorized or high-tier equipment detected" },
            { "alice_wire_mod_kick", "Vanilla enforcement enabled, connect fairly with vanilla only client" },
            { "alice_wire_terrain", "Bulk terrain editing is not allowed on this server." },
        };

        private static List<(string key, System.Text.RegularExpressions.Regex match)>? _wire;

        /// <summary>
        /// A line Wonderland sent in English (a toast or banner, or the text of a "[server]" whisper), in the player's language when it is
        /// one of the alice_wire_* lines; anything else exactly as sent. The 9L recipe's "English on the wire, matched back by template"
        /// (Njord's NjordText.FromWire): each $n in the English template is a group, and the groups go into the translation in its own
        /// order. A text the server owner wrote (a custom kick message) is not a template, so it is shown as written.
        /// </summary>
        public static string FromWire(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            if (_wire == null)
            {
                List<(string, System.Text.RegularExpressions.Regex)> list = new List<(string, System.Text.RegularExpressions.Regex)>();
                foreach (KeyValuePair<string, string> kv in English)
                {
                    if (!kv.Key.StartsWith("alice_wire_", System.StringComparison.Ordinal))
                    {
                        continue;
                    }
                    string pattern = "^" + System.Text.RegularExpressions.Regex.Escape(kv.Value) + "$";
                    for (int i = 1; i <= 9; i++)
                    {
                        pattern = pattern.Replace(System.Text.RegularExpressions.Regex.Escape("$" + i), "(?<w" + i + ">.+?)");
                    }
                    list.Add((kv.Key, new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant)));
                }
                _wire = list;
            }
            foreach ((string key, System.Text.RegularExpressions.Regex match) in _wire)
            {
                System.Text.RegularExpressions.Match m = match.Match(text);
                if (!m.Success)
                {
                    continue;
                }
                List<object> words = new List<object>();
                for (int i = 1; i <= 9 && m.Groups["w" + i].Success; i++)
                {
                    words.Add(m.Groups["w" + i].Value);
                }
                return L(key, words.ToArray());
            }
            return text;
        }

        private static Dictionary<string, string> _current = English;

        /// <summary>The language the words come from now ("English" until the game says otherwise).</summary>
        public static string Language { get; private set; } = "English";

        /// <summary>From AliceLocalization: the merged words of the game's language (English underneath, so no key is ever missing).</summary>
        public static void SetCurrent(string language, Dictionary<string, string> words)
        {
            Language = string.IsNullOrEmpty(language) ? "English" : language;
            _current = words ?? English;
        }

        /// <summary>The word for <paramref name="key"/> in the current language, English when the language lacks it, the key itself
        /// when nobody has it (a bug the checker catches). $1, $2 ... are replaced by <paramref name="args"/>, numbers in invariant form.</summary>
        public static string L(string key, params object[] args)
        {
            if (!_current.TryGetValue(key, out string? text) && !English.TryGetValue(key, out text))
            {
                text = key;
            }
            if (args == null || args.Length == 0 || text.IndexOf('$') < 0)
            {
                return text;
            }
            StringBuilder sb = new StringBuilder(text.Length + 16);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '$' && i + 1 < text.Length && char.IsDigit(text[i + 1]))
                {
                    int j = i + 1;
                    int n = 0;
                    while (j < text.Length && char.IsDigit(text[j]))
                    {
                        n = n * 10 + (text[j] - '0');
                        j++;
                    }
                    if (n >= 1 && n <= args.Length)
                    {
                        object a = args[n - 1];
                        sb.Append(a is System.IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : a?.ToString());
                        i = j - 1;
                        continue;
                    }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
