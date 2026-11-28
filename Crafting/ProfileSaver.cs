using System;
using Alice.Link;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>
    /// ZERO ITEM LOSS, the one part no server can see. When a craft used chest materials the server forgets them at Commit, but the
    /// crafted item lives in this client's memory until the game next writes the character to disk (an autosave every 30 minutes). If the
    /// game crashed in between, the character would come back without the product while the chests stay short. That is the same exposure
    /// as moving the items out of the chest by hand, but Alice should not make it easy to hit, so a save is requested a few seconds after
    /// such a craft (SaveSchedule bounds how often). It is the game's own SavePlayerProfile - exactly what its autosave and the logout save
    /// call - and does nothing Valheim does not already do. Building needs none: the placed piece belongs to the world, which the server owns.
    /// </summary>
    internal static class ProfileSaver
    {
        private const float SettleSeconds = 3f;
        private const float MinGapSeconds = 20f;

        private static readonly SaveSchedule Schedule = new SaveSchedule(SettleSeconds, MinGapSeconds);

        /// <summary>Called when a craft that used chest materials has been committed.</summary>
        public static void Request()
        {
            if (AliceConfig.SaveAfterChestCraft.Value)
            {
                Schedule.Request(Time.unscaledTime);
            }
        }

        public static void Update()
        {
            if (!Schedule.Pending)
            {
                return;
            }
            float now = Time.unscaledTime;
            if (!Schedule.Due(now))
            {
                return;
            }
            Schedule.Done(now);
            if (Game.instance == null || Player.m_localPlayer == null)
            {
                return; // logging out, dead or still loading: the game saves the character itself on the way out
            }
            try
            {
                // The game's own autosave (Game.UpdateSaving) and its sleep save ask this first and skip the save when the disk is full, so a
                // save of ours must never be the one that writes into a full disk. The next committed chest craft asks again.
                if (ZNet.instance != null && !ZNet.instance.EnoughDiskSpaceAvailable(out _))
                {
                    LinkClient.Verbose("skipped the save after a craft from chests: not enough disk space");
                    return;
                }
                Game.instance.SavePlayerProfile(false);
                LinkClient.Verbose("saved the character after a craft from chests");
            }
            catch (Exception ex)
            {
                AlicePlugin.Instance.Report("save after craft", ex);
            }
        }
    }
}
