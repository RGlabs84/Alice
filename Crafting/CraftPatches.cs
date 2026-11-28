using System;
using System.Collections.Generic;
using AliceLink;
using Alice.Link;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Alice.Crafting
{
    /// <summary>
    /// Crafting and building from chests, wired into the game. Three groups, applied independently so a failed patch costs only its own feature
    /// (verified against the 1.0.17 client, docs/VERIFIED-CLIENT-FACTS.md section 3):
    ///   EscrowPatches - the consumption hook and the requirement numbers, shared by both features;
    ///   CraftPatches  - the crafting window's check, press, timer and DoCrafting;
    ///   BuildPatches  - the piece check.
    /// None of them touches Inventory.CountItems / RemoveItem, which smelters, doors, stores and fireplaces share, and none does anything unless
    /// the server has switched the feature on. ZERO ITEM LOSS and NO TOP-UP: see Escrow, CraftSession, BuildSession.
    /// </summary>
    internal static class CraftPatches
    {
        /// <summary>Requirement numbers drawn in this colour will come from chests.</summary>
        internal static readonly Color FromChests = new Color(0.55f, 0.8f, 1f);

        internal static bool CraftLive() => LinkClient.Has(Feature.CraftFromChests) && AliceConfig.CraftFromChests.Value && !Escrow.Disabled;

        internal static bool BuildLive() => LinkClient.Has(Feature.BuildFromChests) && AliceConfig.BuildFromChests.Value && !Escrow.Disabled;

        /// <summary>Counting for the crafting window: bag + escrow while a craft is being finished, otherwise bag + what the chests appear to hold.</summary>
        [HarmonyPatch(typeof(Player), "HaveRequirementItems")]
        internal static class CountPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Player __instance, Recipe piece, bool discover, int qualityLevel, int amount, ref bool __result)
            {
                if (__result || discover || !CraftLive() || __instance != Player.m_localPlayer)
                {
                    return;
                }
                if (InventoryGui.instance == null || !InventoryGui.IsVisible())
                {
                    return; // only the crafting window: not building, cooking or the recipe-discovery rescan
                }
                try
                {
                    Ticket? held = CraftSession.Active;
                    bool forThisCraft = held != null && ReferenceEquals(piece.m_resources, held.Source) && qualityLevel == held.Quality && amount == held.Multiplier;
                    if (forThisCraft)
                    {
                        // bag + escrow, exactly - by the very rule the consumption will apply (BagShare), so a "yes" here is never one that
                        // Escrow.BeforeConsume would then refuse. Inside DoCrafting this is the ONLY thing that can make vanilla's re-check pass.
                        List<Need> unit = CraftMath.RequiredNeeds(__instance, held!.Source, qualityLevel, amount);
                        bool covered = held.IsBatch
                            ? EscrowMath.Covers(unit, held.Remaining, CraftMath.Bag(__instance)) // one craft of an AAA batch: bag + what is still reserved
                            : EscrowMath.BagShare(unit, held.Held, CraftMath.Bag(__instance), out _);
                        if (covered)
                        {
                            __result = true;
                        }
                        return;
                    }
                    if (CraftSession.InDoCrafting)
                    {
                        return; // vanilla's re-check with no escrow behind it: the bag alone, so nothing can be crafted for free
                    }
                    // With AAA_Crafting the press makes its amount box's worth, so the button is live only if the chests cover all of them.
                    if (CraftMath.ChestsMakeUpTheDifference(__instance, piece, qualityLevel, amount * AaaCompat.BatchUnits(InventoryGui.instance)))
                    {
                        __result = true; // the craft button becomes available; the reservation at press time is what makes it real
                    }
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("craft count", ex);
                }
            }
        }

        [HarmonyPatch(typeof(InventoryGui), "OnCraftPressed")]
        internal static class PressPatch
        {
            [HarmonyPostfix]
            private static void Postfix(InventoryGui __instance)
            {
                try
                {
                    CraftSession.OnCraftPressed(__instance);
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("craft press", ex);
                }
            }
        }

        /// <summary>Hold the craft timer at zero while the reservation is in flight, so the progress bar starts when the materials are secured.</summary>
        [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe")]
        internal static class ClampPatch
        {
            [HarmonyPostfix]
            private static void Postfix(InventoryGui __instance)
            {
                CraftSession.ClampTimer(__instance);
            }
        }

        /// <summary>Timer end: check the escrow is still good, let vanilla re-check and consume (bent by EscrowPatches.ConsumePatch); a ticket that was not consumed goes back.</summary>
        [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
        internal static class DoCraftingPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(InventoryGui __instance, Player player)
            {
                return CraftSession.BeforeDoCrafting(__instance, player);
            }

            /// <summary>Runs even if vanilla threw or the prefix skipped it.</summary>
            [HarmonyFinalizer]
            private static void Finalizer()
            {
                CraftSession.AfterDoCrafting();
            }
        }
    }

    internal static class BuildPatches
    {
        /// <summary>The piece check at the click: vanilla said the bag lacks materials; if the current escrow ticket covers the rest, say yes.</summary>
        [HarmonyPatch(typeof(Player), nameof(Player.HaveRequirements), typeof(Piece), typeof(Player.RequirementMode))]
        internal static class BuildCountPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Player __instance, Piece piece, Player.RequirementMode mode, ref bool __result)
            {
                if (__result || mode != Player.RequirementMode.CanBuild || __instance != Player.m_localPlayer || !CraftPatches.BuildLive())
                {
                    return;
                }
                try
                {
                    if (BuildSession.TryCover(__instance, piece))
                    {
                        __result = true;
                    }
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("build count", ex);
                }
            }
        }
    }

    internal static class EscrowPatches
    {
        /// <summary>The one place vanilla's consumption is bent: with an escrow ticket reserved for exactly this call, take only the bag's share and settle the ticket.</summary>
        [HarmonyPatch(typeof(Player), nameof(Player.ConsumeResources))]
        internal static class ConsumePatch
        {
            [HarmonyPrefix]
            private static bool Prefix(Player __instance, Piece.Requirement[] requirements, int qualityLevel, int itemQuality, int multiplier)
            {
                return Escrow.BeforeConsume(__instance, requirements, qualityLevel, itemQuality, multiplier);
            }
        }

        /// <summary>Display: a requirement the chests (or the escrow) will cover is drawn blue, and its tooltip says how many are in the chests.</summary>
        [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.SetupRequirement))]
        internal static class DisplayPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Transform elementRoot, Piece.Requirement req, Player player, bool craft, int quality, int craftMultiplier, bool __result)
            {
                if (!__result || req.m_resItem == null || player != Player.m_localPlayer)
                {
                    return;
                }
                try
                {
                    InventoryGui? gui = InventoryGui.instance;
                    bool inCraftWindow = gui != null && elementRoot.IsChildOf(gui.transform);
                    Hud? hud = Hud.instance;
                    bool inBuildPanel = !inCraftWindow && hud != null && elementRoot.IsChildOf(hud.transform);
                    if ((inCraftWindow && (!craft || !CraftPatches.CraftLive())) || (inBuildPanel && !CraftPatches.BuildLive()) || (!inCraftWindow && !inBuildPanel))
                    {
                        return;
                    }
                    Piece? selectedPiece = inCraftWindow ? null : player.GetSelectedPiece();
                    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(inCraftWindow ? GlobalKeys.NoCraftCost : (selectedPiece != null ? selectedPiece.FreeBuildKey() : GlobalKeys.NoBuildCost)))
                    {
                        return;
                    }

                    ItemDrop.ItemData.SharedData shared = req.m_resItem.m_itemData.m_shared;
                    int need = req.GetAmount(quality) * craftMultiplier * (inCraftWindow ? AaaCompat.BatchUnits(gui!) : 1); // AAA shows the batch's total
                    int have = player.GetInventory().CountItems(shared.m_name);
                    if (have >= need || shared.m_maxStackSize <= 1)
                    {
                        return;
                    }
                    int held = 0;
                    if (inCraftWindow)
                    {
                        Ticket? ticket = CraftSession.Active;
                        if (ticket != null && (ticket.IsBatch ? ticket.Remaining : ticket.Held).TryGetValue(shared.m_name, out int n))
                        {
                            held = n;
                        }
                    }
                    else
                    {
                        held = selectedPiece != null ? BuildSession.HeldFor(selectedPiece.gameObject.name, shared.m_name) : 0;
                    }
                    Vector3 center = inCraftWindow ? ChestStock.CenterFor(player, player.GetCurrentCraftingStation()) : player.transform.position;
                    int inChests = ChestStock.Count(shared.m_name, center);
                    if (held + inChests <= 0)
                    {
                        return;
                    }
                    if (have + held + inChests >= need)
                    {
                        elementRoot.Find("res_amount").GetComponent<TMP_Text>().color = CraftPatches.FromChests;
                    }
                    UITooltip tooltip = elementRoot.GetComponent<UITooltip>();
                    if (tooltip != null)
                    {
                        tooltip.m_text += "\n" + (held + inChests) + " in nearby chests";
                    }
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("requirement display", ex);
                }
            }
        }
    }
}
