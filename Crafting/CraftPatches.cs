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

        /// <summary>
        /// Counting for the crafting window: bag + escrow while a craft is being finished, otherwise bag + what the chests appear to hold.
        ///
        /// The game asks this question in three places, and they need different answers:
        ///   - the recipe LIST (InventoryGui.UpdateRecipeList, marked by MenuView.RecipeList): drawing only - greyed or not, sorted to the top or
        ///     not. Answered with the chests whenever the list is built. The list is first built from InventoryGui.Show BEFORE the window counts
        ///     as visible (Show calls SetupCrafting, then sets m_hiddenFrames = 0), and rebuilt from inside DoCrafting after every craft, so
        ///     neither the visibility test nor the DoCrafting test below may apply to it - with them the list showed the bag alone while the
        ///     craft button, asked every frame, said yes;
        ///   - the craft BUTTON (UpdateRecipe, every frame the window is visible): bag + chests, for as many crafts as the press will make;
        ///   - vanilla's RE-CHECK at the end of the timer (DoCrafting): the bag, or bag + a granted reservation, never the chests' appearance.
        /// </summary>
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
                bool listing = MenuView.RecipeList.Open(Time.frameCount);
                if (!listing && (InventoryGui.instance == null || !InventoryGui.IsVisible()))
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
                            if (listing)
                            {
                                MenuView.NoteFromChests(piece);
                            }
                        }
                        return;
                    }
                    if (CraftSession.InDoCrafting && !listing)
                    {
                        return; // vanilla's re-check with no escrow behind it: the bag alone, so nothing can be crafted for free
                    }
                    // With AAA_Crafting the press makes its amount box's worth, so the button is live only if the chests cover all of them.
                    // The list asks about ONE craft, as vanilla's list does whatever the multi-craft amount is.
                    int units = listing ? 1 : AaaCompat.BatchUnits(InventoryGui.instance);
                    if (CraftMath.ChestsMakeUpTheDifference(__instance, piece, qualityLevel, amount * units))
                    {
                        __result = true; // the entry is drawn as craftable / the button becomes available; the reservation at press time is what makes it real
                        if (listing)
                        {
                            MenuView.NoteFromChests(piece);
                        }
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
                        return;
                    }
                    // The build menu colouring its icons (and nothing else: MenuView.PieceIcons is open only inside those three game methods)
                    // gets the answer "your bag plus the chests would pay for this". The click (Player.UpdatePlacement) is never inside that
                    // scope, so it still needs the granted reservation above - an advisory yes there would place a piece for the bag's part only.
                    if (MenuView.PieceIcons.Open(Time.frameCount) && BuildSession.MenuShows(__instance, piece))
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

    /// <summary>
    /// Which menu the game is drawing right now, for the two checks above. A scope is opened by a prefix and closed by a finalizer on the game
    /// method that draws (see CraftMenuPatches, BuildMenuPatches, BuildListPatches); if those patches are not applied the scopes never open
    /// and the menus show the bag alone, as before 0.14.1.
    /// </summary>
    internal static class MenuView
    {
        /// <summary>Open while InventoryGui.UpdateRecipeList builds the crafting window's list.</summary>
        internal static readonly MenuScope RecipeList = new MenuScope();

        /// <summary>Open while the build menu colours a piece icon (BuildUiPieceButton.UpdateRequirements, Hud.UpdatePieceBuildStatus / All).</summary>
        internal static readonly MenuScope PieceIcons = new MenuScope();

        private static Recipe? _fromChests;

        /// <summary>The list was just told "craftable" for this recipe because of the chests; the entry about to be added is the one to mark.</summary>
        internal static void NoteFromChests(Recipe recipe) => _fromChests = recipe;

        /// <summary>True once for the recipe noted last; always forgets the note, so it can never mark a later entry.</summary>
        internal static bool TakeFromChests(Recipe recipe)
        {
            bool hit = _fromChests != null && ReferenceEquals(_fromChests, recipe);
            _fromChests = null;
            return hit;
        }

        internal static void ForgetNote() => _fromChests = null;
    }

    /// <summary>
    /// The crafting window's recipe LIST shows what the chests make possible (0.14.1). Optional and for drawing only: applied after CraftPatches,
    /// and a failure here costs the list's colours, never crafting from chests itself.
    /// (1.0.32: InventoryGui.UpdateRecipeList asks Player.HaveRequirements per recipe and hands the answer to AddRecipeToList as canCraft, which
    /// greys the icon and the name when false and sorts such entries below the craftable ones.)
    /// </summary>
    internal static class CraftMenuPatches
    {
        [HarmonyPatch(typeof(InventoryGui), "UpdateRecipeList")]
        internal static class ListScopePatch
        {
            [HarmonyPrefix]
            private static void Prefix()
            {
                MenuView.ForgetNote();
                MenuView.RecipeList.Enter(Time.frameCount);
            }

            /// <summary>Runs even if the game threw, so the scope cannot stay open past the list.</summary>
            [HarmonyFinalizer]
            private static void Finalizer()
            {
                MenuView.RecipeList.Exit();
                MenuView.ForgetNote();
            }
        }

        /// <summary>An entry that is craftable only thanks to the chests gets its name in the blue of the requirement numbers.</summary>
        [HarmonyPatch(typeof(InventoryGui), "AddRecipeToList")]
        internal static class ListEntryPatch
        {
            [HarmonyPostfix]
            private static void Postfix(InventoryGui __instance, Recipe recipe, bool canCraft)
            {
                try
                {
                    if (!MenuView.TakeFromChests(recipe) || !canCraft)
                    {
                        return;
                    }
                    // AddRecipeToList instantiates the entry under m_recipeListRoot, which appends it: the entry just made is the last child.
                    RectTransform root = __instance.m_recipeListRoot;
                    if (root == null || root.childCount == 0)
                    {
                        return;
                    }
                    Transform name = root.GetChild(root.childCount - 1).Find("name");
                    TMP_Text? text = name != null ? name.GetComponent<TMP_Text>() : null;
                    if (text != null)
                    {
                        text.color = CraftPatches.FromChests;
                    }
                }
                catch (Exception ex)
                {
                    AlicePlugin.Instance.Report("recipe list entry", ex);
                }
            }
        }
    }

    /// <summary>
    /// The build menu's piece icons show what the chests make possible (0.14.1). Optional and for drawing only, like CraftMenuPatches.
    /// (1.0.32: each BuildUiPieceButton colours its icon in UpdateRequirements from Player.HaveRequirements(piece, CanBuild), once, when the
    /// menu builds its buttons - on opening, and on changing tab, tag or search.)
    /// </summary>
    internal static class BuildMenuPatches
    {
        [HarmonyPatch(typeof(BuildUiPieceButton), nameof(BuildUiPieceButton.UpdateRequirements))]
        internal static class ButtonScopePatch
        {
            [HarmonyPrefix]
            private static void Prefix() => MenuView.PieceIcons.Enter(Time.frameCount);

            [HarmonyFinalizer]
            private static void Finalizer() => MenuView.PieceIcons.Exit();
        }
    }

    /// <summary>
    /// The same for the older icon grid the HUD still keeps (Hud.UpdatePieceList colours its icons through these two). Its own group, so that
    /// a game update removing the old grid costs nothing else.
    /// </summary>
    internal static class BuildListPatches
    {
        [HarmonyPatch(typeof(Hud), "UpdatePieceBuildStatus")]
        internal static class OneIconScopePatch
        {
            [HarmonyPrefix]
            private static void Prefix() => MenuView.PieceIcons.Enter(Time.frameCount);

            [HarmonyFinalizer]
            private static void Finalizer() => MenuView.PieceIcons.Exit();
        }

        [HarmonyPatch(typeof(Hud), "UpdatePieceBuildStatusAll")]
        internal static class AllIconsScopePatch
        {
            [HarmonyPrefix]
            private static void Prefix() => MenuView.PieceIcons.Enter(Time.frameCount);

            [HarmonyFinalizer]
            private static void Finalizer() => MenuView.PieceIcons.Exit();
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
                        // Everything the hammer's reservations hold, whichever piece the panel is showing (the one in hand, or one hovered in the
                        // build menu): the same figure the menu's icons use (BuildSession.MenuShows), so a white icon and its numbers agree.
                        held = BuildSession.HeldTotal(shared.m_name);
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
                        tooltip.m_text += "\n" + AliceText.L("alice_craft_in_chests", held + inChests);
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
