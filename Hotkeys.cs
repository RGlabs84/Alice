using BepInEx.Configuration;
using UnityEngine;

namespace Alice
{
    internal static class Hotkeys
    {
        /// <summary>
        /// True on the frame the shortcut's main key goes down while EXACTLY its modifiers are held.
        /// BepInEx's KeyboardShortcut.IsDown() is satisfied by extra modifiers, so a plain "H" would also fire on
        /// Shift+H and Ctrl+H - and the three station keys share H.
        /// </summary>
        public static bool IsDownExact(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None || !Input.GetKeyDown(shortcut.MainKey))
            {
                return false;
            }

            bool wantShift = false;
            bool wantCtrl = false;
            bool wantAlt = false;
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                switch (modifier)
                {
                    case KeyCode.LeftShift:
                    case KeyCode.RightShift:
                        wantShift = true;
                        break;
                    case KeyCode.LeftControl:
                    case KeyCode.RightControl:
                        wantCtrl = true;
                        break;
                    case KeyCode.LeftAlt:
                    case KeyCode.RightAlt:
                        wantAlt = true;
                        break;
                }
            }

            return HeldShift() == wantShift && HeldCtrl() == wantCtrl && HeldAlt() == wantAlt;
        }

        /// <summary>A shortcut as a player reads it: "Ctrl+Shift+H", modifiers first.</summary>
        public static string Describe(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None)
            {
                return AliceText.L("alice_unbound");
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                switch (modifier)
                {
                    case KeyCode.LeftShift:
                    case KeyCode.RightShift:
                        sb.Append("Shift+");
                        break;
                    case KeyCode.LeftControl:
                    case KeyCode.RightControl:
                        sb.Append("Ctrl+");
                        break;
                    case KeyCode.LeftAlt:
                    case KeyCode.RightAlt:
                        sb.Append("Alt+");
                        break;
                    default:
                        sb.Append(modifier).Append('+');
                        break;
                }
            }
            return sb.Append(shortcut.MainKey).ToString();
        }

        private static bool HeldShift() => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        private static bool HeldCtrl() => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

        private static bool HeldAlt() => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
    }
}
