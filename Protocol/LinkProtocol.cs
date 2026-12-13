#nullable enable
using System;

namespace AliceLink
{
    /// <summary>
    /// The link is TWO routed RPC names and nothing else. Every message - handshake, request, reply, push - is
    /// one ZPackage argument holding a framed message (LinkEnvelope), so a new feature never needs a new
    /// method hash, and the surface Wonderland's vanilla-client enforcement has to understand stays at two.
    ///
    /// Direction matters and is enforced on both ends: the server consumes ALICE_C2S and only ever sends
    /// ALICE_S2C. Wonderland intercepts both at ZRoutedRpc.RPC_RoutedRPC, where it still knows which
    /// connection a packet really came from (the sender id inside the packet is whatever the client wrote),
    /// and never relays them - so a client cannot forge a message "from the server" to another player.
    /// </summary>
    public static class LinkProtocol
    {
        /// <summary>Wire version this build speaks. Bumped only for an INCOMPATIBLE change: additions ride in
        /// the ParamBag, new ops and new trailing fields, which older peers skip.</summary>
        public const ushort Version = 1;

        /// <summary>Oldest wire version this build can still talk.</summary>
        public const ushort MinVersion = 1;

        /// <summary>Server to client.</summary>
        public const string RpcToClient = "ALICE_S2C";

        /// <summary>Client to server.</summary>
        public const string RpcToServer = "ALICE_C2S";

        /// <summary>First byte of every framed message; anything else is not ours.</summary>
        public const byte Magic = 0xA1;

        /// <summary>Highest version both ranges contain, or 0 when they do not overlap.</summary>
        public static int Negotiate(int aMin, int aMax, int bMin, int bMax)
        {
            int lo = Math.Max(aMin, bMin);
            int hi = Math.Min(aMax, bMax);
            return hi >= lo && hi > 0 ? hi : 0;
        }
    }

    /// <summary>Server-to-client kinds are below 0x80, client-to-server at or above it, so a misdirected message is caught by its kind alone.</summary>
    public enum MsgKind : byte
    {
        Advertise = 0x01,
        Welcome = 0x02,
        Reply = 0x03,
        Push = 0x04,

        Hello = 0x81,
        Request = 0x82,
    }

    /// <summary>
    /// What a Request asks for. Ranges are reserved per feature so ops can be added without renumbering.
    ///
    /// Message bytes ARE the raw content of the one ZPackage argument (send with new ZPackage(bytes), read with
    /// pkg.GetArray()); nothing is Write()-wrapped inside it. Reply bodies are present on Status.Ok - and on
    /// CraftReserve's Insufficient, which lists what the chests could supply - and empty on every other status.
    ///
    ///   op                 request body              reply body (Ok)                       other statuses
    ///   QueryStations      QueryStationsReq          StationStatus list, nearest first,    OutOfRange, Disabled
    ///                                                at most ParamKey.AreaMaxRows
    ///   SetStationPrefs    SetStationPrefsReq        StationStatus list, ONE entry: the    Denied (ward), OutOfRange,
    ///                                                station after the change              NotFound, Disabled
    ///   SetStationsInArea  SetStationsInAreaReq      StationStatus list of the stations    Disabled
    ///                                                that actually changed
    ///   OpenContainer      OpenContainerReq          empty. Ok = the server handed the     Stale = the owner can serve
    ///                                                container to the requester            it, so the vanilla open will
    ///                                                                                      work (repeat it); Busy = in
    ///                                                                                      use; Denied = privacy or
    ///                                                                                      ward; OutOfRange; NotFound
    ///   RecoverCache       (none)                    u16: stacks dropped at the player's   NotFound = cache empty
    ///                                                feet
    ///   CraftReserve       CraftReserveReq           CraftReserveReply: ticket id, expiry  Insufficient (body: CraftNeed
    ///                                                and the CraftNeed list TAKEN          list of what the chests could
    ///                                                                                      supply), Busy (a chest is open),
    ///                                                                                      OutOfRange, Denied, Disabled
    ///   CraftCommit        CraftTicketReq            empty. The materials were consumed    NotFound (expired / refunded)
    ///   CraftCancel        CraftTicketReq            empty. The reservation is refunded    NotFound
    ///   ReleaseAnswer      ReleaseAnswerEntry list   empty (ids the server no longer       Disabled, RateLimited, BadRequest
    ///                      (answers one ReleaseOffer push)  knows are not an error)
    ///   VacuumNudge        VacuumNudgeReq            u8: how many ids the server accepted  Disabled, RateLimited, BadRequest
    ///   QueryContainerPrefs QueryContainerPrefsReq   ContainerPrefsView                    Denied, OutOfRange, NotFound, Disabled
    ///   SetContainerPrefs  SetContainerPrefsReq      ContainerPrefsMsg AS STORED           Denied, OutOfRange, NotFound,
    ///                                                                                      BadRequest, Disabled
    ///   ReportStats        ReportStatsReq            empty. Ok = a well-formed report was   Disabled, RateLimited, Busy (no
    ///                                                received (even one the server's       stable player id), BadRequest
    ///                                                plausibility caps then dropped)
    ///   ClearReportedStats (none)                    empty. The player's reported row      Disabled
    ///                                                is dropped
    ///
    /// Player-reported statistics (Feature.ReportedStats; docs/R2-REPORTED-STATS-WIRE.md): what only the client knows (crafts, pieces
    /// built, trees felled, kills, boss kills and last hits, a top skill), as DELTAS since a baseline taken at the Welcome, sent only by
    /// a player who said yes. Kills belong here because the server CANNOT count them: the creature's owner registers its own player's
    /// kill with a local call and sends the routed RPC only for the other attackers (Character.OnDeath). The server never mixes these
    /// into a file it measures itself.
    ///
    /// Vacuum cooperation (Feature.VacuumCoop; layouts and client rules in docs/M3-VACUUM-WIRE.md): the server OFFERS a ground
    /// stack its owner could hand over (Push ReleaseOffer); the owner answers per stack. A stack is only ever moved on the
    /// server's OWN proof (its copy of the ZDO shows the server as owner at a revision no older than the answer's), so the
    /// answer is a hint, never a command. Alice changes nothing but the stack's owner, and refuses (PlayerOnIt) any stack
    /// the local player's own auto-pickup would claim. A refusal or a missing answer leaves the stack to today's claim path.
    ///
    /// Crafting and building from containers are ALL-OR-NOTHING and the server is the only writer of any chest:
    /// CraftReserve takes every need out of the chests in one step and holds it in ESCROW; Commit forgets the escrow
    /// (the escrowed share was used); Cancel, a disconnect or the expiry hands it back. Eligible stacks are the same
    /// on both sides: stackable (max stack above 1), quality 1, no custom data, not cheated unless the server's
    /// ParamKey.CraftRules says so, world level not below the game's (what Inventory.CountItems counts). Who crafted a stack does not
    /// matter (0.15.1 / 1.13.1: the game stamps a crafter on everything made at a station, and vanilla ignores it when counting). The
    /// chests are the server's ParamKey.CraftSources within ParamKey.CraftRange; a request may name the chests to read first (Hints). Needs are named by the item's shared-name token (for
    /// example "$item_wood"), never a localised name.
    ///
    /// NO TOP-UP (the owner): the client NEVER puts reserved items into the player's bag. The check counts bag + escrow;
    /// when vanilla consumes materials the client removes only the bag's share and Commits the rest. So Commit is sent
    /// only after the bag's share has really been consumed, and Cancel in every case where it was not (craft
    /// cancelled, placement refused, piece deselected, anything thrown). Craft/Upgrade tickets live seconds; Build
    /// tickets are taken one placement ahead and held while the piece stays selected, so a client may hold up to a
    /// few open tickets (current + next, plus a replacement while renewing) and re-reserves before an expiry.
    ///
    /// Push StationChanged carries ONE StationStatus (not a list) and goes to every handshaken peer within 128 m
    /// of the station, the one who switched it included. A Welcome received while already welcomed REPLACES the
    /// client's features and params (the server re-sends it when its negotiated feature set changes); a params-only
    /// change is a Push Config with a fresh ParamBag.
    /// </summary>
    public enum Op : byte
    {
        // 1-15: production
        QueryStations = 1,
        SetStationPrefs = 2,
        SetStationsInArea = 3,

        // 16-31: containers
        OpenContainer = 16,
        RecoverCache = 17,

        // 32-47: crafting from containers
        CraftReserve = 32,
        CraftCommit = 33,
        CraftCancel = 34,

        // 48-63: vacuum cooperation (52-63 still reserved).
        ReleaseAnswer = 48,
        VacuumNudge = 49,
        QueryContainerPrefs = 50,
        SetContainerPrefs = 51,

        // 64-79: player-reported statistics (66-79 still reserved).
        ReportStats = 64,
        ClearReportedStats = 65,
    }

    public enum Status : byte
    {
        /// <summary>Done. The reply body, if the op has one, follows.</summary>
        Ok = 0,
        Denied = 1,
        Busy = 2,
        OutOfRange = 3,
        Insufficient = 4,
        RateLimited = 5,
        Disabled = 6,
        BadRequest = 7,
        Stale = 8,
        NotFound = 9,
    }

    /// <summary>Capabilities. The client says what it implements in Hello; the server answers with the intersection it has switched on.</summary>
    [Flags]
    public enum Feature : uint
    {
        None = 0,
        Production = 1u << 0,
        ContainerRows = 1u << 1,
        ReliableOpen = 1u << 2,
        CraftFromChests = 1u << 3,
        VacuumCoop = 1u << 4,
        ReportedStats = 1u << 5,
        EnhancedChests = 1u << 6,

        /// <summary>Placing pieces with materials from nearby chests (a reservation per placement, held while the piece is selected).</summary>
        BuildFromChests = 1u << 7,

        /// <summary>Beehives work in the biomes of ParamKey.HiveBiomes. No op: the client answers the hive's own biome test. Without it the server makes the honey.</summary>
        BeesAnywhere = 1u << 8,

        /// <summary>The server gives every bag at least ParamKey.BagRows rows. No op: the client calls the game's own Player.SetInventorySize, and only to grow.</summary>
        BagRows = 1u << 9,
    }

    /// <summary>Why a reservation is being made. Lets the server gate, audit and time them separately. Absent on the wire = Craft.</summary>
    public enum CraftPurpose : byte
    {
        Craft = 0,
        Upgrade = 1,

        /// <summary>One placement's missing materials, taken ahead of the click so placing stays instant; held while the piece stays selected.</summary>
        Build = 2,
    }

    public enum PushEvent : byte
    {
        /// <summary>A fresh ParamBag - the server's settings changed while the player is connected.</summary>
        Config = 1,

        /// <summary>A StationStatus - a station changed hands in the settings sense (someone switched it).</summary>
        StationChanged = 2,

        /// <summary>ReleaseOfferEntry list (at most 16): ground stacks the receiving owner may hand over. Answered with Op.ReleaseAnswer.</summary>
        ReleaseOffer = 3,

        /// <summary>VacuumMovedEntry list (at most 8): what really moved into a chest near the receiver. Sent only after the chest write.</summary>
        VacuumMoved = 4,

        /// <summary>A chest's prefs changed (someone else edited them): ZdoRef + ContainerPrefsMsg. Optional for a server to send.</summary>
        ContainerPrefsChanged = 5,
    }

    /// <summary>Keys of the ParamBag that carries the server's settings to the client. Unknown keys are skipped.</summary>
    public enum ParamKey : byte
    {
        /// <summary>f32 - furthest, in metres, a player may be from one station and still control it.</summary>
        StationRange = 1,

        /// <summary>f32 - largest radius an area query or bulk switch may use.</summary>
        AreaRadiusMax = 2,

        /// <summary>u16 - most stations one query returns.</summary>
        AreaMaxRows = 3,

        /// <summary>blob - the container size table: count, then (prefab, width, height) each.</summary>
        ContainerSpecs = 4,

        /// <summary>f32 - furthest a player may be from a container and ask the server to open it for them.</summary>
        OpenRange = 5,

        /// <summary>f32 - how far from the crafting station (or the player, when the recipe has none) chests are searched for materials.</summary>
        CraftRange = 6,

        /// <summary>u16 - VacuumFlag bits: which vacuum functions this server will really perform (a client uses one only if its bit is set).</summary>
        VacuumFlags = 7,

        /// <summary>f32 - the admin's vacuum radius in metres: the ceiling for a chest's own radius, and the radius of the ring a client may draw.</summary>
        VacuumRadius = 8,

        /// <summary>u16 - most filter tokens one chest may carry (16 by default; the codec's own ceiling is ContainerPrefsMsg.MaxFilterTokens).</summary>
        PrefsFilterMax = 9,

        /// <summary>u16 - the least seconds between two ReportStats from one client (60 by default). A client never reports faster than this.</summary>
        ReportMinSeconds = 10,

        /// <summary>i32 - Heightmap.Biome bits of the biomes beehives are unlocked in (-1 = every biome, modded ones too). Sent with Feature.BeesAnywhere.</summary>
        HiveBiomes = 11,

        /// <summary>u16 - least rows a player's bag has (the game: 4, at most 9). Sent with Feature.BagRows.</summary>
        BagRows = 12,

        /// <summary>u16 - CraftRules bits: which stacks this server takes from chests beyond the fixed rules. Sent with CraftFromChests or
        /// BuildFromChests (Wonderland 1.13.1+). Absent (an older server): treat as 0, the server's default.</summary>
        CraftRules = 13,

        /// <summary>blob - count, then i32 prefab hashes: every container prefab the server takes crafting and building materials from
        /// (player-built, ship holds and carts included, row-growth exclusions too). Sent with CraftFromChests or BuildFromChests
        /// (Wonderland 1.13.1+). Absent (an older server): the client falls back to the ContainerSpecs table.</summary>
        CraftSources = 14,
    }

    /// <summary>The value of ParamKey.CraftRules.</summary>
    [Flags]
    public enum CraftRules : ushort
    {
        None = 0,

        /// <summary>Cheated stacks are taken like clean ones (the server's AliceLinkCraftCheated).</summary>
        CheatedCounts = 1,
    }

    /// <summary>A counter the game keeps per character that only the client can read. Unknown numbers from a newer client are ignored by the server.</summary>
    public enum ReportedStat : byte
    {
        /// <summary>Finished crafts and upgrades (PlayerStatType.CraftsOrUpgrades).</summary>
        Crafts = 1,

        /// <summary>Pieces placed (PlayerStatType.Builds).</summary>
        Builds = 2,

        /// <summary>Trees felled by the local player (PlayerStatType.Tree - not TreeChops, which counts every hit).</summary>
        Trees = 3,

        /// <summary>Last hits on bosses (PlayerStatType.BossLastHits).</summary>
        BossLastHits = 4,

        /// <summary>Creatures killed, for every attacker credited (PlayerStatType.EnemyKills, raised by RPC_RegisterKill).</summary>
        Kills = 5,

        /// <summary>Bosses defeated, for every attacker credited (PlayerStatType.BossKills, raised by RPC_RegisterKill).</summary>
        BossKills = 6,
    }

    /// <summary>The value of ParamKey.VacuumFlags: what the server will do for a client that negotiated Feature.VacuumCoop.</summary>
    [Flags]
    public enum VacuumFlag : ushort
    {
        None = 0,

        /// <summary>It makes ReleaseOffers.</summary>
        Release = 1,

        /// <summary>It accepts VacuumNudge.</summary>
        Nudge = 2,

        /// <summary>It answers Query/SetContainerPrefs.</summary>
        Prefs = 4,

        /// <summary>It sends VacuumMoved.</summary>
        Toasts = 8,
    }

    /// <summary>Why an owner did NOT release an offered stack. The server uses it only to decide when to offer again.</summary>
    public enum ReleaseReason : byte
    {
        /// <summary>Used when the stack WAS released.</summary>
        None = 0,

        /// <summary>The local player's own pickup is about to take it (or is waiting for it): it is theirs.</summary>
        PlayerOnIt = 1,

        /// <summary>No such stack on this client any more (picked up, merged, destroyed).</summary>
        Gone = 2,

        /// <summary>This client does not own it (any more).</summary>
        NotOwner = 3,

        /// <summary>This client cannot judge it right now (not loaded, no player, link not ready).</summary>
        Busy = 4,
    }

    /// <summary>How a chest decides what to collect from the ground.</summary>
    public enum VacuumMode : byte
    {
        /// <summary>Only item types the chest already holds (today's behaviour, and the default).</summary>
        MatchOnly = 0,

        /// <summary>The listed item types even when the chest holds none of them yet.</summary>
        Filter = 1,

        /// <summary>Anything no matching chest in reach wants: a sink. Ranks below every match.</summary>
        CatchAll = 2,
    }

    /// <summary>Which fields of a SetContainerPrefs body to apply. The others are ignored (and sent as defaults).</summary>
    [Flags]
    public enum PrefsField : byte
    {
        None = 0,
        Vacuum = 1,
        Mode = 2,
        Radius = 4,
        Filter = 8,
        All = Vacuum | Mode | Radius | Filter,
    }

    public enum StationKind : byte
    {
        Fireplace = 0,
        Smelter = 1,
        Kiln = 2,
    }

    [Flags]
    public enum StationFlags : byte
    {
        None = 0,

        /// <summary>The auto-supply feeds this station at all (the emote switch). A station nobody has switched
        /// is StationFlags.All - that default IS today's behaviour, so Alice-only state starts out as a no-op.</summary>
        Enabled = 1,

        /// <summary>Fuel is fed automatically.</summary>
        FuelOn = 2,

        /// <summary>Ore / process material is fed automatically.</summary>
        OreOn = 4,

        All = Enabled | FuelOn | OreOn,
    }

    /// <summary>The last thing the auto-supply decided about a station, as a code the client words in the player's language.</summary>
    public enum StationReason : byte
    {
        Unknown = 0,
        Off = 1,
        Fed = 2,
        Full = 3,
        NoFuelSource = 4,
        NoInputSource = 5,
        KilnFilter = 6,
        OwnerBusy = 7,
        Blocked = 8,
    }

    public enum AreaAction : byte
    {
        AllOff = 0,
        AllOn = 1,
        KilnsOff = 2,
        KilnsOn = 3,
    }
}
