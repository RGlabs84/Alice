namespace Alice
{
    /// <summary>One place for the short on-screen messages (the top-left pickup-style toast).</summary>
    internal static class Toasts
    {
        public static void Show(string text)
        {
            Player? player = Player.m_localPlayer;
            if (player != null)
            {
                player.Message(MessageHud.MessageType.TopLeft, text);
            }
        }
    }
}
