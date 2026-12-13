#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace Alice
{
    /// <summary>
    /// 9L (0.15.1): the game side of <see cref="AliceText"/>. Copied from Njord 2.1.2's NjordLocalization (the studio's no-Jotunn loader,
    /// libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md) and trimmed: Alice draws every word herself through AliceText.L, so nothing is written
    /// into the game's own dictionary; a postfix on Localization.SetupLanguage only tells AliceText which language is on.
    ///
    /// Where a word comes from (later wins, key by key):
    ///   1. English, compiled in (AliceText.English): always there, so a key can never show as itself.
    ///   2. Translations/&lt;Language&gt;/alice.json, embedded in the DLL (the English file is the source for translators).
    ///   3. BepInEx/config/Alice/Translations/&lt;Language&gt;/*.json on the player's machine: fix a word or add a language with no rebuild.
    ///      A broken file is a warning and is skipped; unknown keys are ignored; an empty value means "not translated yet" (English shows).
    /// TEMPLATE-English.json beside the override folders holds the current English, rewritten only when it changed.
    /// Config names and descriptions, the log and key names stay English (9L trap 6).
    /// </summary>
    internal static class AliceLocalization
    {
        public const string ResourcePrefix = "Alice.Translations.";
        public const string TemplateFile = "TEMPLATE-English.json";

        public static string OverrideDir => Path.Combine(Paths.ConfigPath, "Alice", "Translations");

        /// <summary>Every language Alice knows and its words: English, the built-in nine, and the player's overrides.</summary>
        public static readonly Dictionary<string, Dictionary<string, string>> Languages = new Dictionary<string, Dictionary<string, string>>();

        private static bool _setUp;

        /// <summary>From Plugin.Awake: reads the built-in and the override files once, then follows the language the game already has.</summary>
        public static void Setup()
        {
            if (_setUp)
            {
                return;
            }
            _setUp = true;
            Languages.Clear();
            Languages["English"] = new Dictionary<string, string>(AliceText.English);
            try
            {
                LoadEmbedded();
            }
            catch (Exception e)
            {
                AlicePlugin.Log.LogWarning($"Built-in translations not loaded (English stays): {e.Message}");
            }
            try
            {
                LoadOverrides();
            }
            catch (Exception e)
            {
                AlicePlugin.Log.LogWarning($"Translation overrides not loaded: {e.Message}");
            }
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, Dictionary<string, string>> kv in Languages)
            {
                parts.Add($"{kv.Key} {kv.Value.Count}");
            }
            AlicePlugin.Log.LogInfo($"Localization: {Languages.Count} languages ({string.Join(", ", parts)}) of {AliceText.English.Count} tokens.");
            WriteTemplate();

            // A Localization already built before this patch was applied: read its language now. The private m_instance, never the
            // public getter, which BUILDS a Localization when there is none (9L recipe, "do not touch Localization.instance on a server").
            try
            {
                Localization? live = AccessTools.Field(typeof(Localization), "m_instance")?.GetValue(null) as Localization;
                if (live != null)
                {
                    Use(live.GetSelectedLanguage());
                }
            }
            catch (Exception e)
            {
                AlicePlugin.Log.LogWarning($"The game's language could not be read (English stays): {e.Message}");
            }
        }

        /// <summary>The words for <paramref name="language"/>: English underneath, the language (built-in, then overrides) on top.</summary>
        public static Dictionary<string, string> WordsFor(string language)
        {
            Dictionary<string, string> words = new Dictionary<string, string>(AliceText.English);
            if (!string.IsNullOrEmpty(language) && Languages.TryGetValue(language, out Dictionary<string, string> lang))
            {
                foreach (KeyValuePair<string, string> kv in lang)
                {
                    words[kv.Key] = kv.Value;
                }
            }
            return words;
        }

        public static void Use(string language)
        {
            if (!_setUp)
            {
                Setup();
            }
            AliceText.SetCurrent(language, WordsFor(language));
        }

        private static void LoadEmbedded()
        {
            Assembly asm = typeof(AliceLocalization).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal))
                {
                    continue;
                }
                string lang = name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ".json".Length);
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                    {
                        Merge(lang, r.ReadToEnd(), "built-in " + lang);
                    }
                }
                catch (Exception e)
                {
                    AlicePlugin.Log.LogWarning($"Built-in {lang} translation skipped: {e.Message}");
                }
            }
        }

        private static void LoadOverrides()
        {
            string root = OverrideDir;
            if (!Directory.Exists(root))
            {
                return;
            }
            foreach (string dir in Directory.GetDirectories(root))
            {
                string lang = Path.GetFileName(dir);
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        Merge(lang, File.ReadAllText(file, Encoding.UTF8), lang + "/" + Path.GetFileName(file));
                        AlicePlugin.Log.LogInfo($"Translation override loaded: {lang}/{Path.GetFileName(file)}");
                    }
                    catch (Exception e)
                    {
                        AlicePlugin.Log.LogWarning($"Translation override {lang}/{Path.GetFileName(file)} skipped: {e.Message}");
                    }
                }
            }
        }

        private static void Merge(string lang, string json, string source)
        {
            if (string.IsNullOrEmpty(lang) || !char.IsUpper(lang[0]))
            {
                AlicePlugin.Log.LogWarning($"{source}: '{lang}' is not a Valheim language name (e.g. German, Portuguese_Brazilian); skipped.");
                return;
            }
            Dictionary<string, string> parsed = FlatJson.Parse(json);
            if (!Languages.TryGetValue(lang, out Dictionary<string, string> words))
            {
                Languages[lang] = words = new Dictionary<string, string>();
            }
            int unknown = 0;
            foreach (KeyValuePair<string, string> kv in parsed)
            {
                string key = kv.Key.TrimStart('$');
                if (string.IsNullOrEmpty(kv.Value))
                {
                    continue; // empty = "not translated yet": English shows
                }
                if (!AliceText.English.ContainsKey(key))
                {
                    unknown++;
                    continue;
                }
                words[key] = kv.Value;
            }
            if (unknown > 0)
            {
                AlicePlugin.Log.LogWarning($"{source}: {unknown} unknown key(s) ignored.");
            }
        }

        private static void WriteTemplate()
        {
            try
            {
                string text = FlatJson.Write(AliceText.English);
                string path = Path.Combine(OverrideDir, TemplateFile);
                if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == text)
                {
                    return;
                }
                Directory.CreateDirectory(OverrideDir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                AlicePlugin.Log.LogWarning($"Translation template not written (non-fatal): {e.Message}");
            }
        }
    }

    /// <summary>Localization.SetupLanguage runs at start and on every language change (SetLanguage clears and calls it): follow it.</summary>
    internal static class LocalizationPatches
    {
        [HarmonyPatch(typeof(Localization), nameof(Localization.SetupLanguage))]
        internal static class SetupLanguage
        {
            [HarmonyPostfix]
            private static void Postfix(string language)
            {
                try
                {
                    AliceLocalization.Use(language);
                }
                catch (Exception e)
                {
                    AlicePlugin.Log.LogWarning($"Could not switch Alice's words to {language}: {e.Message}");
                }
            }
        }
    }

    /// <summary>
    /// Wonderland's English lines to players, in the player's language (9L recipe: "anything sent to other peers stays English on the
    /// wire with a receive-side swap"; Wonderland is server-only, so Alice is its receive side, and a player without Alice keeps the
    /// English). Two ways in: Player.RPC_Message hands a toast or banner to MessageHud.ShowMessage (1.0.32 assembly_valheim
    /// :14907-14913, :56169), and Wonderland's "[server]" whisper arrives in Chat.OnNewChatMessage (:41910). A prefix swaps a line that
    /// matches an alice_wire_* template (AliceText.FromWire) before the game shows it; vanilla then localizes any $token inside.
    /// </summary>
    internal static class WirePatches
    {
        private const string ServerWhisper = "[server] ";

        [HarmonyPatch(typeof(MessageHud), nameof(MessageHud.ShowMessage))]
        internal static class Banner
        {
            [HarmonyPrefix]
            private static void Prefix(ref string text)
            {
                try
                {
                    text = AliceText.FromWire(text);
                }
                catch (Exception e)
                {
                    AlicePlugin.Log.LogWarning($"A server message was shown as sent: {e.Message}");
                }
            }
        }

        [HarmonyPatch(typeof(Chat), nameof(Chat.OnNewChatMessage))]
        internal static class Whisper
        {
            [HarmonyPrefix]
            private static void Prefix(Talker.Type type, ref string text)
            {
                try
                {
                    if (type == Talker.Type.Whisper && text != null && text.StartsWith(ServerWhisper, StringComparison.Ordinal))
                    {
                        text = ServerWhisper + AliceText.FromWire(text.Substring(ServerWhisper.Length));
                    }
                }
                catch (Exception e)
                {
                    AlicePlugin.Log.LogWarning($"A server whisper was shown as sent: {e.Message}");
                }
            }
        }
    }

    /// <summary>
    /// A JSON object of string values, nothing more: what a translation file is. Copied from Njord's FlatJson (Alice carries no JSON
    /// library). Anything else (a nested object, a number, a trailing comma) is an error, and the file is skipped with a warning.
    /// </summary>
    internal static class FlatJson
    {
        public static Dictionary<string, string> Parse(string json)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            int i = 0;
            if (json == null)
            {
                throw new FormatException("empty file");
            }
            if (json.Length > 0 && json[0] == '﻿')
            {
                i++; // a BOM is tolerated here; check_translations refuses it in the repo
            }
            Skip(json, ref i);
            Expect(json, ref i, '{');
            Skip(json, ref i);
            if (Peek(json, i) == '}')
            {
                i++;
                return End(json, i, result);
            }
            while (true)
            {
                Skip(json, ref i);
                string key = ReadString(json, ref i);
                Skip(json, ref i);
                Expect(json, ref i, ':');
                Skip(json, ref i);
                string value = ReadString(json, ref i);
                result[key] = value;
                Skip(json, ref i);
                char c = Peek(json, i);
                if (c == ',')
                {
                    i++;
                    continue;
                }
                if (c == '}')
                {
                    i++;
                    return End(json, i, result);
                }
                throw new FormatException($"',' or '}}' expected at character {i}");
            }
        }

        private static Dictionary<string, string> End(string json, int i, Dictionary<string, string> result)
        {
            Skip(json, ref i);
            if (i < json.Length)
            {
                throw new FormatException($"text after the closing '}}' at character {i}");
            }
            return result;
        }

        private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i]))
            {
                i++;
            }
        }

        private static void Expect(string s, ref int i, char c)
        {
            if (Peek(s, i) != c)
            {
                throw new FormatException($"'{c}' expected at character {i}");
            }
            i++;
        }

        private static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length)
                {
                    throw new FormatException("a string never ends");
                }
                char c = s[i++];
                if (c == '"')
                {
                    return sb.ToString();
                }
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (i >= s.Length)
                {
                    throw new FormatException("a string never ends");
                }
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length)
                        {
                            throw new FormatException("a \\u escape is cut short");
                        }
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default:
                        throw new FormatException($"unknown escape \\{e} at character {i - 1}");
                }
            }
        }

        public static string Write(Dictionary<string, string> words)
        {
            StringBuilder sb = new StringBuilder("{\n");
            int n = 0;
            foreach (KeyValuePair<string, string> kv in words)
            {
                sb.Append("  ").Append(Quote(kv.Key)).Append(": ").Append(Quote(kv.Value));
                sb.Append(++n < words.Count ? ",\n" : "\n");
            }
            return sb.Append("}\n").ToString();
        }

        private static string Quote(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
