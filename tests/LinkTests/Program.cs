using System;
using System.Collections.Generic;
using System.Linq;
using Alice;
using Alice.Crafting;
using Alice.Production;
using Alice.Reporting;
using Alice.Vacuum;

namespace AliceLink.Tests
{
    /// <summary>
    /// A deliberately tiny test runner (no NuGet, so it runs anywhere the SDK does). Exit code 0 = every check passed.
    /// </summary>
    public static class Program
    {
        private static int _checks;
        private static int _failures;

        private static void Check(bool condition, string what)
        {
            _checks++;
            if (!condition)
            {
                _failures++;
                Console.WriteLine("  FAIL: " + what);
            }
        }

        private static void Section(string name) => Console.WriteLine(name);

        private static bool Throws<T>(Action a) where T : Exception
        {
            try
            {
                a();
                return false;
            }
            catch (T)
            {
                return true;
            }
        }

        private static string Hex(byte[] b) => string.Join(" ", b.Select(x => x.ToString("X2")));

        public static int Main()
        {
            Primitives();
            Limits();
            Envelopes();
            GoldenLayouts();
            ParamBags();
            Stations();
            Crafting();
            ChestRules();
            Words();
            Vacuum();
            ReportedStats();
            ReportArithmetic();
            ReleaseDecisions();
            ToastText();
            StationWords();
            KeyPresses();
            Escrow();
            EscrowBatch();
            Menus();
            Fill();
            Pacing();
            Hives();
            Rows();
            Negotiation();
            Truncation();
            Fuzz();
            ForwardCompatibility();

            Console.WriteLine();
            Console.WriteLine(_failures == 0
                ? "OK - " + _checks + " checks passed"
                : "FAILED - " + _failures + " of " + _checks + " checks failed");
            return _failures == 0 ? 0 : 1;
        }

        private static void Primitives()
        {
            Section("primitives round-trip");
            byte[] data = new LinkWriter()
                .U8(0).U8(255).Bool(true).Bool(false)
                .U16(0).U16(65535).U32(0).U32(uint.MaxValue)
                .I32(int.MinValue).I32(int.MaxValue).I32(-1)
                .I64(long.MinValue).I64(long.MaxValue).I64(-123456789012345L)
                .F32(0f).F32(-1.5f).F32(float.MaxValue).F32(float.NaN)
                .Str("").Str("hello").Str("héllo wörld ☃ 🔥")
                .Ref(new ZdoRef(-77, 4242)).Vec3(1f, -2f, 3.25f)
                .ToArray();

            LinkReader r = new LinkReader(data);
            Check(r.U8() == 0 && r.U8() == 255, "u8");
            Check(r.Bool() && !r.Bool(), "bool");
            Check(r.U16() == 0 && r.U16() == 65535, "u16");
            Check(r.U32() == 0 && r.U32() == uint.MaxValue, "u32");
            Check(r.I32() == int.MinValue && r.I32() == int.MaxValue && r.I32() == -1, "i32");
            Check(r.I64() == long.MinValue && r.I64() == long.MaxValue && r.I64() == -123456789012345L, "i64");
            Check(r.F32() == 0f && r.F32() == -1.5f && r.F32() == float.MaxValue && float.IsNaN(r.F32()), "f32");
            Check(r.Str() == "" && r.Str() == "hello" && r.Str() == "héllo wörld ☃ 🔥", "strings incl. unicode");
            Check(r.Ref().Equals(new ZdoRef(-77, 4242)), "ZdoRef");
            r.Vec3(out float x, out float y, out float z);
            Check(x == 1f && y == -2f && z == 3.25f, "vec3");
            Check(r.Remaining == 0, "nothing left over");
        }

        private static void Limits()
        {
            Section("limits");
            string max = new string('a', LinkLimits.MaxString);
            Check(new LinkReader(new LinkWriter().Str(max).ToArray()).Str() == max, "a string exactly at the limit survives");
            Check(Throws<ArgumentException>(() => new LinkWriter().Str(new string('a', LinkLimits.MaxString + 1))), "writer refuses an over-long string");

            byte[] forged = new LinkWriter().U16(LinkLimits.MaxString + 1).ToArray();
            Check(Throws<LinkFormatException>(() => new LinkReader(forged).Str()), "reader refuses a forged string length");

            byte[] hugeBlob = new LinkWriter().U32(uint.MaxValue).ToArray();
            Check(Throws<LinkFormatException>(() => new LinkReader(hugeBlob).Bytes(1024)), "a 4 GB blob length is rejected before allocating");

            Check(Throws<ArgumentException>(() => new LinkWriter().Count(LinkLimits.MaxList + 1)), "writer refuses an over-long list");
            byte[] forgedCount = new LinkWriter().U16(LinkLimits.MaxList + 1).ToArray();
            Check(Throws<LinkFormatException>(() => new LinkReader(forgedCount).Count()), "reader refuses a forged list count");

            Check(Throws<LinkFormatException>(() => new LinkReader(new byte[LinkLimits.MaxPacket + 1])), "reader refuses a message over the packet limit");
            byte[] badUtf8 = new byte[] { 2, 0, 0xC3, 0x28 };
            Check(Throws<LinkFormatException>(() => new LinkReader(badUtf8).Str()), "invalid UTF-8 is a format error");
            Check(Throws<LinkFormatException>(() => new LinkReader(null!)), "a null buffer is a format error");
        }

        private static void Envelopes()
        {
            Section("envelopes");
            Check(((byte)MsgKind.Advertise) < 0x80 && ((byte)MsgKind.Welcome) < 0x80 && ((byte)MsgKind.Reply) < 0x80 && ((byte)MsgKind.Push) < 0x80, "server-to-client kinds are below 0x80");
            Check(((byte)MsgKind.Hello) >= 0x80 && ((byte)MsgKind.Request) >= 0x80, "client-to-server kinds are 0x80 and up");

            AdvertiseMsg adv = AdvertiseMsg.Read(Open(LinkEnvelope.EncodeAdvertise(new AdvertiseMsg { ServerVersion = "0.12.0", Nonce = 0xDEADBEEF }), MsgKind.Advertise));
            Check(adv.ProtoMin == 1 && adv.ProtoMax == 1 && adv.ServerVersion == "0.12.0" && adv.Nonce == 0xDEADBEEF, "advertise");

            HelloMsg hello = HelloMsg.Read(Open(LinkEnvelope.EncodeHello(new HelloMsg { ClientVersion = "0.1.0", Features = Feature.Production | Feature.ContainerRows, Nonce = 7 }), MsgKind.Hello));
            Check(hello.ClientVersion == "0.1.0" && hello.Features == (Feature.Production | Feature.ContainerRows) && hello.Nonce == 7, "hello");

            WelcomeMsg welcome = new WelcomeMsg { Proto = 1, Features = Feature.Production };
            welcome.Params.SetF32(ParamKey.StationRange, 12f).SetU16(ParamKey.AreaMaxRows, 128);
            WelcomeMsg back = WelcomeMsg.Read(Open(LinkEnvelope.EncodeWelcome(welcome), MsgKind.Welcome));
            Check(back.Proto == 1 && back.Features == Feature.Production && back.Params.GetF32(ParamKey.StationRange, 0) == 12f && back.Params.GetU16(ParamKey.AreaMaxRows, 0) == 128, "welcome");

            LinkReader req = Open(LinkEnvelope.EncodeRequest(99, Op.SetStationPrefs, w => new SetStationPrefsReq { Id = new ZdoRef(5, 6), Mask = StationFlags.FuelOn, Values = StationFlags.None, Toggle = false }.Write(w)), MsgKind.Request);
            Check(req.U32() == 99 && (Op)req.U8() == Op.SetStationPrefs, "request header");
            SetStationPrefsReq prefs = SetStationPrefsReq.Read(req);
            Check(prefs.Id.Equals(new ZdoRef(5, 6)) && prefs.Mask == StationFlags.FuelOn && prefs.Values == StationFlags.None && !prefs.Toggle, "request body (set)");

            LinkReader treq = Open(LinkEnvelope.EncodeRequest(100, Op.SetStationPrefs, w => new SetStationPrefsReq { Id = new ZdoRef(5, 6), Mask = StationFlags.Enabled | StationFlags.OreOn, Toggle = true }.Write(w)), MsgKind.Request);
            treq.U32();
            treq.U8();
            SetStationPrefsReq toggled = SetStationPrefsReq.Read(treq);
            Check(toggled.Toggle && toggled.Mask == (StationFlags.Enabled | StationFlags.OreOn), "request body (toggle)");

            LinkReader reply = Open(LinkEnvelope.EncodeReply(99, Status.Busy), MsgKind.Reply);
            Check(reply.U32() == 99 && (Status)reply.U8() == Status.Busy && reply.Remaining == 0, "reply with no body");

            LinkReader push = Open(LinkEnvelope.EncodePush(PushEvent.Config, w => new ParamBag().SetF32(ParamKey.OpenRange, 9f).Write(w)), MsgKind.Push);
            Check((PushEvent)push.U8() == PushEvent.Config && ParamBag.Read(push).GetF32(ParamKey.OpenRange, 0) == 9f, "push");

            Check(Throws<LinkFormatException>(() => LinkEnvelope.Open(new byte[] { 0x00, 0x01 }, out _)), "wrong magic is rejected");
            Check(Throws<LinkFormatException>(() => LinkEnvelope.Open(new byte[] { 0xA1 }, out _)), "one-byte message is rejected");
            Check(Throws<LinkFormatException>(() => LinkEnvelope.Open(new byte[0], out _)), "empty message is rejected");
        }

        private static LinkReader Open(byte[] data, MsgKind expected)
        {
            LinkReader r = LinkEnvelope.Open(data, out MsgKind kind);
            Check(kind == expected, "kind " + expected);
            return r;
        }

        /// <summary>
        /// Locks the byte layout. If one of these changes the wire changed: either bump LinkProtocol.Version
        /// (incompatible) or make the change additive, then update the expectation on purpose.
        /// </summary>
        private static void GoldenLayouts()
        {
            Section("golden byte layouts (the wire format)");
            byte[] adv = LinkEnvelope.EncodeAdvertise(new AdvertiseMsg { ServerVersion = "0.12.0", Nonce = 0x01020304 });
            Check(Hex(adv) == "A1 01 01 00 01 00 06 00 30 2E 31 32 2E 30 04 03 02 01", "advertise: " + Hex(adv));

            byte[] hello = LinkEnvelope.EncodeHello(new HelloMsg { ClientVersion = "0.1.0", Features = Feature.Production | Feature.ReliableOpen, Nonce = 0x0A0B0C0D });
            Check(Hex(hello) == "A1 81 01 00 01 00 05 00 30 2E 31 2E 30 05 00 00 00 0D 0C 0B 0A", "hello: " + Hex(hello));

            byte[] req = LinkEnvelope.EncodeRequest(1, Op.OpenContainer, w => new OpenContainerReq { Id = new ZdoRef(2, 3) }.Write(w));
            Check(Hex(req) == "A1 82 01 00 00 00 10 02 00 00 00 00 00 00 00 03 00 00 00", "request: " + Hex(req));

            byte[] rep = LinkEnvelope.EncodeReply(0x01020304, Status.Denied);
            Check(Hex(rep) == "A1 03 04 03 02 01 01", "reply: " + Hex(rep));

            Check((byte)Op.QueryStations == 1 && (byte)Op.SetStationPrefs == 2 && (byte)Op.SetStationsInArea == 3 && (byte)Op.OpenContainer == 16 && (byte)Op.RecoverCache == 17, "op numbers are stable");
            Check((byte)Status.Ok == 0 && (byte)Status.NotFound == 9, "status numbers are stable");
            Check((uint)Feature.Production == 1 && (uint)Feature.ContainerRows == 2 && (uint)Feature.ReliableOpen == 4, "feature bits are stable");
            Check(LinkProtocol.RpcToClient == "ALICE_S2C" && LinkProtocol.RpcToServer == "ALICE_C2S", "rpc names are stable");
        }

        private static void Hives()
        {
            Check((uint)Feature.BeesAnywhere == 256 && (byte)ParamKey.HiveBiomes == 11, "the hive feature bit and param key are stable");
            ParamBag bag = ParamBag.Read(new LinkReader(WriteBytes(new ParamBag().SetI32(ParamKey.HiveBiomes, -1).Write)));
            Check(bag.GetI32(ParamKey.HiveBiomes, 0) == -1 && new ParamBag().GetI32(ParamKey.HiveBiomes, 0) == 0, "every biome survives the wire; a server that never sent it unlocks nothing");

            var unknown = new List<string>();
            Check(HiveRules.ParseBiomes(" swamp, Mountain ,,Swmp", unknown) == 6 && unknown.Count == 1 && unknown[0] == "Swmp", "names in any case; a typo is reported and unlocks nothing");
            Check(HiveRules.ParseBiomes("All") == -1 && HiveRules.ParseBiomes("") == 0 && HiveRules.ParseBiomes(null) == 0 && HiveRules.ParseBiomes("1024") == 1024, "All, empty, and a modded biome by number");
            Check(HiveRules.Allows(-1, 1024) && HiveRules.Allows(6, 2) && !HiveRules.Allows(6, 1) && !HiveRules.Allows(-1, 0), "unknown ground is never allowed");

            Check(!HiveRules.Tick(59, 1199f, 0, 4, 1200f, 60).Write, "a hive some game ticked under a minute ago is left alone, even when a honey is due");
            Check(!HiveRules.Tick(1199, 0f, 0, 4, 1200f, 60).Write && !HiveRules.Tick(-50, 0f, 0, 4, 1200f, 60).Write, "not due yet; a clock in the future");
            HiveRules.Credit one = HiveRules.Tick(1300, 0f, 0, 4, 1200f, 60);
            Check(one.Write && one.Level == 1 && Math.Abs(one.ClockBack - 100) < 0.001, "one honey, and the 100 s over is kept");
            HiveRules.Credit carried = HiveRules.Tick(700, 600f, 1, 4, 1200f, 60);
            Check(carried.Write && carried.Level == 2 && Math.Abs(carried.ClockBack - 100) < 0.001, "what a player's game had already counted is used once");
            HiveRules.Credit full = HiveRules.Tick(1e9, 0f, 3, 4, 1200f, 60);
            Check(full.Write && full.Level == 4 && full.ClockBack == 0, "the cap holds and a full hive's clock moves on");
            Check(HiveRules.Tick(5000, 0f, 9, 4, 1200f, 60).Level == 9, "honey already there is never taken away");
            Check(!HiveRules.Tick(5000, 0f, 0, 4, 0f, 60).Write && !HiveRules.Tick(double.NaN, 0f, 0, 4, 1200f, 60).Write, "a broken rate or clock does nothing");

            int level = 0; double clock = 0, made = 0;
            for (double now = 0; now <= 4700; now += 7)
            {
                HiveRules.Credit c = HiveRules.Tick(now - clock, 0f, level, 100, 1200f, 60);
                if (c.Write) { made += c.Level - level; level = c.Level; clock = now - c.ClockBack; }
            }
            Check(made == 3, "4,700 s at 1,200 s a honey is three, however often it is looked at");
        }

        private static void Rows()
        {
            Check((uint)Feature.BagRows == 512 && (byte)ParamKey.BagRows == 12, "the bag feature bit and param key are stable");
            Check(Alice.Containers.RowMath.CloseGaps(new[] { 0, 1, 1, 2 }) == null && Alice.Containers.RowMath.CloseGaps(new int[0]) == null, "a tidy or empty chest is not written");
            Dictionary<int, int> map = Alice.Containers.RowMath.CloseGaps(new[] { 11, 0, 5, 5 })!;
            Check(map.Count == 3 && map[0] == 0 && map[5] == 1 && map[11] == 2, "empty rows close, order kept");
            Check(Alice.Containers.RowMath.CloseGaps(new[] { 3, -1 }) == null, "a bad position leaves the chest alone");
            var random = new Random(7);
            bool distinct = true;
            for (int n = 0; n < 2000; n++)
            {
                List<int> rows = Enumerable.Range(0, random.Next(1, 20)).Select(_ => random.Next(0, 32)).ToList();
                Dictionary<int, int>? m = Alice.Containers.RowMath.CloseGaps(rows);
                if (m != null) distinct &= m.Values.Distinct().Count() == rows.Distinct().Count() && m.All(kv => kv.Value <= kv.Key) && m.Values.Max() == m.Count - 1;
            }
            Check(distinct, "2,000 random chests: no two rows ever land on one another, and none moves down");
            Check(Alice.Containers.RowMath.Extra(12, 70, 280, 1000) == 560 && Alice.Containers.RowMath.Extra(12, 70, 280, 200) == 200 && Alice.Containers.RowMath.Extra(4, 70, 280, 1000) == 0 && Alice.Containers.RowMath.Extra(12, 70, 280, -30) == 0, "the window takes what it needs, never more than the room");
            Check(Alice.Containers.BagMath.Target("4", 6) == 6 && Alice.Containers.BagMath.Target("7", 6) == 0 && Alice.Containers.BagMath.Target("6", 6) == 0 && Alice.Containers.BagMath.Target("4", 4) == 0 && Alice.Containers.BagMath.Target("4", 40) == 9 && Alice.Containers.BagMath.Target("junk", 6) == 0 && Alice.Containers.BagMath.Target(null, 6) == 6 && Alice.Containers.BagMath.Target(null, 4) == 0, "a bag only ever grows, to 9 at most; no stored count is the game's 4; an unreadable one is left alone");
        }

        private static void ParamBags()
        {
            Section("param bag");
            ParamBag bag = new ParamBag();
            Check(bag.GetF32(ParamKey.StationRange, 5f) == 5f && !bag.Has(ParamKey.StationRange), "missing key reads as its default");

            bag.SetBlob(ParamKey.OpenRange, new byte[] { 1 });
            Check(bag.GetF32(ParamKey.OpenRange, 3f) == 3f, "a too-short f32 entry reads as its default");

            List<ContainerSpec> specs = new List<ContainerSpec>();
            for (int i = 0; i < 40; i++)
            {
                specs.Add(new ContainerSpec("piece_chest_" + i, (byte)(i % 9 + 1), (byte)(i % 7 + 1)));
            }
            bag.SetSpecs(specs);
            List<ContainerSpec> got = bag.GetSpecs();
            Check(got.Count == 40 && got[39].Prefab == "piece_chest_39" && got[39].Width == 39 % 9 + 1 && got[39].Height == 39 % 7 + 1, "container spec table round-trips");

            // An unknown key (a newer server) rides through a reader that has never heard of it.
            LinkWriter w = new LinkWriter().U16(2).U8(250).Bytes(new byte[] { 9, 9, 9 }).U8((byte)ParamKey.AreaMaxRows).Bytes(new LinkWriter().U16(77).ToArray());
            ParamBag read = ParamBag.Read(new LinkReader(w.ToArray()));
            Check(read.GetU16(ParamKey.AreaMaxRows, 0) == 77 && read.Count == 2, "an unknown key is carried and the known one still reads");

            ParamBag damaged = new ParamBag().SetBlob(ParamKey.ContainerSpecs, new byte[] { 5, 0, 1 });
            Check(damaged.GetSpecs().Count == 0, "a damaged spec table reads as empty, not as an exception");

            Check(Throws<ArgumentException>(() => new ParamBag().SetBlob(ParamKey.ContainerSpecs, new byte[LinkLimits.MaxParamBlob + 1])), "writer refuses an oversized entry");
        }

        private static void Stations()
        {
            Section("station messages");
            StationStatus s = new StationStatus
            {
                Id = new ZdoRef(1234567890123L, 99),
                Prefab = "charcoal_kiln",
                Kind = StationKind.Kiln,
                Flags = StationFlags.Enabled | StationFlags.OreOn,
                Reason = StationReason.NoInputSource,
                NoteAgeSeconds = 31,
                X = 10.5f,
                Y = 2f,
                Z = -300f,
            };
            LinkWriter w = new LinkWriter();
            StationStatus.WriteList(w, new List<StationStatus> { s, s });
            List<StationStatus> back = StationStatus.ReadList(new LinkReader(w.ToArray()));
            Check(back.Count == 2 && back[1].Id.Equals(s.Id) && back[1].Prefab == "charcoal_kiln" && back[1].Kind == StationKind.Kiln, "identity and kind");
            Check(back[0].Enabled && !back[0].FuelOn && back[0].OreOn && back[0].Reason == StationReason.NoInputSource && back[0].NoteAgeSeconds == 31, "flags, reason, age");
            Check(back[0].X == 10.5f && back[0].Y == 2f && back[0].Z == -300f, "position");

            QueryStationsReq q = new QueryStationsReq { Mode = QueryStationsReq.ModeIds, Radius = 0f };
            q.Ids.Add(new ZdoRef(1, 2));
            q.Ids.Add(new ZdoRef(3, 4));
            LinkWriter qw = new LinkWriter();
            q.Write(qw);
            QueryStationsReq qb = QueryStationsReq.Read(new LinkReader(qw.ToArray()));
            Check(qb.Mode == QueryStationsReq.ModeIds && qb.Ids.Count == 2 && qb.Ids[1].Equals(new ZdoRef(3, 4)), "station query by ids");

            SetStationsInAreaReq area = new SetStationsInAreaReq { Action = AreaAction.KilnsOff, Radius = 24f };
            LinkWriter aw = new LinkWriter();
            area.Write(aw);
            SetStationsInAreaReq ab = SetStationsInAreaReq.Read(new LinkReader(aw.ToArray()));
            Check(ab.Action == AreaAction.KilnsOff && ab.Radius == 24f, "bulk switch");

            Check(Throws<ArgumentException>(() => StationStatus.WriteList(new LinkWriter(), Enumerable.Repeat(s, LinkLimits.MaxList + 1).ToList())), "writer refuses a list over the limit");
        }

        private static void Crafting()
        {
            Section("crafting messages");
            CraftReserveReq req = new CraftReserveReq { Station = new ZdoRef(9, 77) };
            req.Needs.Add(new CraftNeed { Item = "$item_wood", Amount = 40 });
            req.Needs.Add(new CraftNeed { Item = "$item_ironscrap", Amount = 7 });
            LinkReader rr = Open(LinkEnvelope.EncodeRequest(5, Op.CraftReserve, req.Write), MsgKind.Request);
            rr.U32();
            Check((Op)rr.U8() == Op.CraftReserve, "craft reserve op");
            CraftReserveReq back = CraftReserveReq.Read(rr);
            Check(back.Station.Equals(new ZdoRef(9, 77)) && back.Needs.Count == 2 && back.Needs[1].Item == "$item_ironscrap" && back.Needs[1].Amount == 7, "reserve request round-trips");

            Check(back.Purpose == CraftPurpose.Craft, "purpose defaults to craft");
            CraftReserveReq building = new CraftReserveReq { Purpose = CraftPurpose.Build };
            building.Needs.Add(new CraftNeed { Item = "$item_wood", Amount = 2 });
            LinkWriter bw = new LinkWriter();
            building.Write(bw);
            Check(CraftReserveReq.Read(new LinkReader(bw.ToArray())).Purpose == CraftPurpose.Build, "purpose round-trips");
            // An older writer with no trailing purpose byte reads as a plain craft.
            LinkWriter oldWriter = new LinkWriter().Ref(new ZdoRef(1, 2)).Count(1).Str("$item_wood", 96).U16(3);
            CraftReserveReq old = CraftReserveReq.Read(new LinkReader(oldWriter.ToArray()));
            Check(old.Purpose == CraftPurpose.Craft && old.Needs.Count == 1 && old.Needs[0].Amount == 3, "a request without the purpose byte is a craft");
            Check((uint)Feature.BuildFromChests == 128 && (byte)CraftPurpose.Build == 2 && (byte)CraftPurpose.Upgrade == 1, "build feature bit and purpose numbers are stable");

            CraftReserveReq noStation = new CraftReserveReq();
            noStation.Needs.Add(new CraftNeed { Item = "$item_stone", Amount = 1 });
            LinkWriter nw = new LinkWriter();
            noStation.Write(nw);
            Check(CraftReserveReq.Read(new LinkReader(nw.ToArray())).Station.IsNone, "a recipe with no station sends a none station");

            LinkWriter tw = new LinkWriter();
            CraftReserveReply sent = new CraftReserveReply { Id = 123456, ExpiresSeconds = 20 };
            sent.Taken.Add(new CraftNeed { Item = "$item_wood", Amount = 40 });
            sent.Taken.Add(new CraftNeed { Item = "$item_ironscrap", Amount = 7 });
            sent.Write(tw);
            CraftReserveReply ticket = CraftReserveReply.Read(new LinkReader(tw.ToArray()));
            Check(ticket.Id == 123456 && ticket.ExpiresSeconds == 20, "reserve reply (the ticket)");
            Check(ticket.Taken.Count == 2 && ticket.Taken[0].Item == "$item_wood" && ticket.Taken[0].Amount == 40 && ticket.Taken[1].Amount == 7, "reserve reply echoes what was taken");

            LinkWriter cw = new LinkWriter();
            new CraftTicketReq { Id = 99 }.Write(cw);
            Check(CraftTicketReq.Read(new LinkReader(cw.ToArray())).Id == 99, "commit / cancel body");

            LinkWriter lw = new LinkWriter();
            CraftNeed.WriteList(lw, new List<CraftNeed> { new CraftNeed { Item = "$item_wood", Amount = 12 } });
            Check(CraftNeed.ReadList(new LinkReader(lw.ToArray())).Count == 1, "the Insufficient body is a need list");

            Check(Throws<ArgumentException>(() => CraftNeed.WriteList(new LinkWriter(), Enumerable.Repeat(new CraftNeed { Item = "x", Amount = 1 }, CraftNeed.MaxLines + 1).ToList())), "writer refuses an over-long recipe");
            byte[] forged = new LinkWriter().U16(CraftNeed.MaxLines + 1).ToArray();
            Check(Throws<LinkFormatException>(() => CraftNeed.ReadList(new LinkReader(forged))), "reader refuses a forged recipe length");
            Check((byte)Op.CraftReserve == 32 && (byte)Op.CraftCommit == 33 && (byte)Op.CraftCancel == 34, "craft op numbers are stable");
            Check((byte)ParamKey.CraftRange == 6, "craft range param key is stable");

            byte[] golden = LinkEnvelope.EncodeRequest(1, Op.CraftCancel, w => new CraftTicketReq { Id = 0x0A0B0C0D }.Write(w));
            Check(Hex(golden) == "A1 82 01 00 00 00 22 0D 0C 0B 0A", "cancel request: " + Hex(golden));
        }

        private static ContainerPrefsMsg SamplePrefs() => new ContainerPrefsMsg
        {
            VacuumOn = true,
            Mode = VacuumMode.CatchAll,
            Radius = 10f,
            Filter = new List<string> { "$a" },
        };

        private static void Vacuum()
        {
            Section("vacuum cooperation messages (M3)");

            // The numbers are the contract: docs/M3-VACUUM-WIRE.md section 1.
            Check((byte)Op.ReleaseAnswer == 48 && (byte)Op.VacuumNudge == 49 && (byte)Op.QueryContainerPrefs == 50 && (byte)Op.SetContainerPrefs == 51, "vacuum op numbers are stable");
            Check((byte)PushEvent.ReleaseOffer == 3 && (byte)PushEvent.VacuumMoved == 4 && (byte)PushEvent.ContainerPrefsChanged == 5, "vacuum push event numbers are stable");
            Check((byte)ParamKey.VacuumFlags == 7 && (byte)ParamKey.VacuumRadius == 8 && (byte)ParamKey.PrefsFilterMax == 9, "vacuum param keys are stable");
            Check((uint)Feature.VacuumCoop == 16, "the vacuum feature bit is stable");
            Check((byte)ReleaseReason.None == 0 && (byte)ReleaseReason.PlayerOnIt == 1 && (byte)ReleaseReason.Gone == 2 && (byte)ReleaseReason.NotOwner == 3 && (byte)ReleaseReason.Busy == 4, "release reasons are stable");
            Check((byte)VacuumMode.MatchOnly == 0 && (byte)VacuumMode.Filter == 1 && (byte)VacuumMode.CatchAll == 2, "vacuum modes are stable");
            Check((byte)PrefsField.Vacuum == 1 && (byte)PrefsField.Mode == 2 && (byte)PrefsField.Radius == 4 && (byte)PrefsField.Filter == 8 && (byte)PrefsField.All == 15, "prefs field bits are stable");
            Check((ushort)VacuumFlag.Release == 1 && (ushort)VacuumFlag.Nudge == 2 && (ushort)VacuumFlag.Prefs == 4 && (ushort)VacuumFlag.Toasts == 8, "vacuum flag bits are stable");

            // Golden layouts.
            byte[] offer = LinkEnvelope.EncodePush(PushEvent.ReleaseOffer, w => ReleaseOfferEntry.WriteList(w, new List<ReleaseOfferEntry> { new ReleaseOfferEntry { OfferId = 0x0A0B0C0D, Id = new ZdoRef(2, 3) } }));
            Check(Hex(offer) == "A1 04 03 01 00 0D 0C 0B 0A 02 00 00 00 00 00 00 00 03 00 00 00", "release offer push: " + Hex(offer));

            ReleaseAnswerEntry released = new ReleaseAnswerEntry { OfferId = 1, Id = new ZdoRef(2, 3), Released = true, OwnerRevision = 0x0102, DataRevision = 0x0A0B0C0D, Reason = ReleaseReason.None };
            byte[] answer = LinkEnvelope.EncodeRequest(7, Op.ReleaseAnswer, w => ReleaseAnswerEntry.WriteList(w, new List<ReleaseAnswerEntry> { released }));
            Check(Hex(answer) == "A1 82 07 00 00 00 30 01 00 01 00 00 00 02 00 00 00 00 00 00 00 03 00 00 00 01 02 01 0D 0C 0B 0A 00", "release answer (released): " + Hex(answer));
            ReleaseAnswerEntry refused = new ReleaseAnswerEntry { OfferId = 1, Id = new ZdoRef(2, 3), Released = false, Reason = ReleaseReason.PlayerOnIt };
            byte[] refusal = LinkEnvelope.EncodeRequest(7, Op.ReleaseAnswer, w => ReleaseAnswerEntry.WriteList(w, new List<ReleaseAnswerEntry> { refused }));
            // ... Ref(2,3) = 02 00 00 00 00 00 00 00 03 00 00 00, then released 00, ownerRev 00 00, dataRev 00 00 00 00, reason 01.
            Check(Hex(refusal) == "A1 82 07 00 00 00 30 01 00 01 00 00 00 02 00 00 00 00 00 00 00 03 00 00 00 00 00 00 00 00 00 00 01", "release answer (refused): " + Hex(refusal));

            byte[] nudge = LinkEnvelope.EncodeRequest(1, Op.VacuumNudge, w => new VacuumNudgeReq { Ids = new List<ZdoRef> { new ZdoRef(5, 6) } }.Write(w));
            Check(Hex(nudge) == "A1 82 01 00 00 00 31 01 00 05 00 00 00 00 00 00 00 06 00 00 00", "vacuum nudge: " + Hex(nudge));

            byte[] set = LinkEnvelope.EncodeRequest(9, Op.SetContainerPrefs, w => new SetContainerPrefsReq { Id = new ZdoRef(1, 2), Mask = PrefsField.All, Prefs = SamplePrefs() }.Write(w));
            Check(Hex(set) == "A1 82 09 00 00 00 33 01 00 00 00 00 00 00 00 02 00 00 00 0F 01 02 00 00 20 41 01 00 02 00 24 61", "set container prefs: " + Hex(set));

            byte[] view = LinkEnvelope.EncodeReply(5, Status.Ok, w => new ContainerPrefsView { CanEdit = true }.Write(w));
            Check(Hex(view) == "A1 03 05 00 00 00 00 01 01 00 00 00 00 00 00 00", "container prefs view of the defaults: " + Hex(view));

            byte[] moved = LinkEnvelope.EncodePush(PushEvent.VacuumMoved, w => VacuumMovedEntry.WriteList(w, new List<VacuumMovedEntry> { new VacuumMovedEntry { Item = "$w", Amount = 12, ChestPrefab = -2, DistanceMetres = 3 } }));
            Check(Hex(moved) == "A1 04 04 01 00 02 00 24 77 0C 00 FE FF FF FF 03", "vacuum moved push: " + Hex(moved));

            // Round trips.
            List<ReleaseOfferEntry> offers = Enumerable.Range(0, ReleaseOfferEntry.MaxPerMessage).Select(i => new ReleaseOfferEntry { OfferId = (uint)(1000 + i), Id = new ZdoRef(-(i + 1), (uint)(7 * i)) }).ToList();
            LinkReader offerReader = Open(LinkEnvelope.EncodePush(PushEvent.ReleaseOffer, w => ReleaseOfferEntry.WriteList(w, offers)), MsgKind.Push);
            Check((PushEvent)offerReader.U8() == PushEvent.ReleaseOffer, "offer push event");
            List<ReleaseOfferEntry> offersBack = ReleaseOfferEntry.ReadList(offerReader);
            Check(offersBack.Count == 16 && offersBack[15].OfferId == 1015 && offersBack[15].Id.Equals(new ZdoRef(-16, 105)) && offersBack[0].Id.Equals(new ZdoRef(-1, 0)) && offerReader.Remaining == 0, "16 offers round-trip in order");

            List<ReleaseAnswerEntry> answers = new List<ReleaseAnswerEntry>
            {
                released,
                refused,
                new ReleaseAnswerEntry { OfferId = uint.MaxValue, Id = new ZdoRef(long.MinValue, uint.MaxValue), Released = true, OwnerRevision = ushort.MaxValue, DataRevision = uint.MaxValue },
                new ReleaseAnswerEntry { OfferId = 4, Id = new ZdoRef(1, 1), Released = false, Reason = ReleaseReason.Busy },
            };
            LinkReader ar = Open(LinkEnvelope.EncodeRequest(3, Op.ReleaseAnswer, w => ReleaseAnswerEntry.WriteList(w, answers)), MsgKind.Request);
            ar.U32();
            Check((Op)ar.U8() == Op.ReleaseAnswer, "answer op");
            List<ReleaseAnswerEntry> answersBack = ReleaseAnswerEntry.ReadList(ar);
            Check(answersBack.Count == 4 && ar.Remaining == 0, "answers round-trip");
            Check(answersBack[0].Released && answersBack[0].OwnerRevision == 0x0102 && answersBack[0].DataRevision == 0x0A0B0C0D && answersBack[0].Reason == ReleaseReason.None, "a release carries both revisions");
            Check(!answersBack[1].Released && answersBack[1].Reason == ReleaseReason.PlayerOnIt && answersBack[1].OwnerRevision == 0 && answersBack[1].DataRevision == 0, "a refusal carries its reason and no revisions");
            Check(answersBack[2].OfferId == uint.MaxValue && answersBack[2].Id.Equals(new ZdoRef(long.MinValue, uint.MaxValue)) && answersBack[2].OwnerRevision == ushort.MaxValue && answersBack[2].DataRevision == uint.MaxValue, "extreme ids and revisions survive");
            Check(answersBack[3].Reason == ReleaseReason.Busy, "busy refusal");

            VacuumNudgeReq nudgeIds = new VacuumNudgeReq { Ids = Enumerable.Range(0, VacuumNudgeReq.MaxIds).Select(i => new ZdoRef(i, (uint)i + 1)).ToList() };
            LinkWriter nw = new LinkWriter();
            nudgeIds.Write(nw);
            VacuumNudgeReq nudgeBack = VacuumNudgeReq.Read(new LinkReader(nw.ToArray()));
            Check(nudgeBack.Ids.Count == 16 && nudgeBack.Ids[15].Equals(new ZdoRef(15, 16)), "16 nudge ids round-trip");
            LinkWriter nrw = new LinkWriter();
            new VacuumNudgeReply { Accepted = 7 }.Write(nrw);
            Check(VacuumNudgeReply.Read(new LinkReader(nrw.ToArray())).Accepted == 7, "nudge reply");

            ContainerPrefsMsg full = new ContainerPrefsMsg { VacuumOn = false, Mode = VacuumMode.Filter, Radius = 7.5f, Filter = Enumerable.Range(0, 32).Select(i => "$item_" + i).ToList() };
            full.Filter[3] = "$itém_ünicode ☃";
            LinkWriter pw = new LinkWriter();
            full.Write(pw);
            ContainerPrefsMsg pb = ContainerPrefsMsg.Read(new LinkReader(pw.ToArray()));
            Check(!pb.VacuumOn && pb.Mode == VacuumMode.Filter && pb.Radius == 7.5f && pb.Filter.Count == 32 && pb.Filter[3] == "$itém_ünicode ☃" && pb.Filter[31] == "$item_31", "prefs with a full filter (incl. unicode) round-trip");
            ContainerPrefsMsg defaults = new ContainerPrefsMsg();
            Check(defaults.VacuumOn && defaults.Mode == VacuumMode.MatchOnly && defaults.Radius == 0f && defaults.Filter.Count == 0, "the default prefs ARE today's behaviour: vacuum on, match only, the server's radius, no filter");
            LinkWriter nanw = new LinkWriter();
            new ContainerPrefsMsg { Radius = float.NaN }.Write(nanw);
            Check(float.IsNaN(ContainerPrefsMsg.Read(new LinkReader(nanw.ToArray())).Radius), "the codec carries a NaN radius; judging it is the server's job (BadRequest)");

            LinkWriter vw = new LinkWriter();
            new ContainerPrefsView { CanEdit = false, Prefs = SamplePrefs() }.Write(vw);
            ContainerPrefsView viewBack = ContainerPrefsView.Read(new LinkReader(vw.ToArray()));
            Check(!viewBack.CanEdit && viewBack.Prefs.Mode == VacuumMode.CatchAll && viewBack.Prefs.Radius == 10f && viewBack.Prefs.Filter.Count == 1 && viewBack.Prefs.Filter[0] == "$a", "prefs view round-trips");

            SetContainerPrefsReq setBack = SetContainerPrefsReq.Read(new LinkReader(new LinkWriter().Raw(set.Skip(7).ToArray()).ToArray()));
            Check(setBack.Id.Equals(new ZdoRef(1, 2)) && setBack.Mask == PrefsField.All && setBack.Prefs.Mode == VacuumMode.CatchAll && setBack.Prefs.Filter[0] == "$a", "set request round-trips");
            LinkWriter mw = new LinkWriter();
            new SetContainerPrefsReq { Id = new ZdoRef(9, 9), Mask = PrefsField.Filter | PrefsField.Mode, Prefs = new ContainerPrefsMsg { Mode = VacuumMode.Filter, Filter = new List<string> { "$item_wood", "$item_stone" } } }.Write(mw);
            SetContainerPrefsReq masked = SetContainerPrefsReq.Read(new LinkReader(mw.ToArray()));
            Check(masked.Mask == (PrefsField.Filter | PrefsField.Mode) && masked.Prefs.Filter.Count == 2 && masked.Prefs.Filter[1] == "$item_stone", "a masked set round-trips its mask");

            LinkWriter qw = new LinkWriter();
            new QueryContainerPrefsReq { Id = new ZdoRef(3, 4) }.Write(qw);
            Check(QueryContainerPrefsReq.Read(new LinkReader(qw.ToArray())).Id.Equals(new ZdoRef(3, 4)), "query body");
            LinkWriter cw = new LinkWriter();
            new ContainerPrefsChangedMsg { Id = new ZdoRef(5, 6), Prefs = SamplePrefs() }.Write(cw);
            ContainerPrefsChangedMsg changed = ContainerPrefsChangedMsg.Read(new LinkReader(cw.ToArray()));
            Check(changed.Id.Equals(new ZdoRef(5, 6)) && changed.Prefs.Radius == 10f, "prefs-changed push body");

            List<VacuumMovedEntry> movedList = Enumerable.Range(0, VacuumMovedEntry.MaxPerMessage).Select(i => new VacuumMovedEntry { Item = "$item_" + i, Amount = (ushort)(i * 1000), ChestPrefab = -i * 100000, DistanceMetres = (byte)(i * 30) }).ToList();
            LinkWriter mvw = new LinkWriter();
            VacuumMovedEntry.WriteList(mvw, movedList);
            List<VacuumMovedEntry> movedBack = VacuumMovedEntry.ReadList(new LinkReader(mvw.ToArray()));
            Check(movedBack.Count == 8 && movedBack[7].Item == "$item_7" && movedBack[7].Amount == 7000 && movedBack[7].ChestPrefab == -700000 && movedBack[7].DistanceMetres == 210, "8 moved entries round-trip");

            // Ceilings: the writer refuses (a bug), the reader rejects (hostile input) - each list on its own limit.
            Check(Throws<ArgumentException>(() => ReleaseOfferEntry.WriteList(new LinkWriter(), Enumerable.Repeat(new ReleaseOfferEntry(), 17).ToList())), "writer refuses 17 offers");
            Check(Throws<ArgumentException>(() => ReleaseAnswerEntry.WriteList(new LinkWriter(), Enumerable.Repeat(new ReleaseAnswerEntry(), 17).ToList())), "writer refuses 17 answers");
            Check(Throws<ArgumentException>(() => new VacuumNudgeReq { Ids = Enumerable.Repeat(new ZdoRef(1, 1), 17).ToList() }.Write(new LinkWriter())), "writer refuses a nudge of 17 ids");
            Check(Throws<ArgumentException>(() => new ContainerPrefsMsg { Filter = Enumerable.Range(0, 33).Select(i => "$i" + i).ToList() }.Write(new LinkWriter())), "writer refuses 33 filter tokens");
            Check(Throws<ArgumentException>(() => new ContainerPrefsMsg { Filter = new List<string> { "$" + new string('a', 96) } }.Write(new LinkWriter())), "writer refuses a 97-byte token");
            Check(new LinkReader(WriteBytes(w => new ContainerPrefsMsg { Filter = new List<string> { "$" + new string('a', 95) } }.Write(w))).Remaining > 0, "a 96-byte token is writable");
            Check(Throws<ArgumentException>(() => VacuumMovedEntry.WriteList(new LinkWriter(), Enumerable.Repeat(new VacuumMovedEntry(), 9).ToList())), "writer refuses 9 moved entries");
            Check(Throws<LinkFormatException>(() => ReleaseOfferEntry.ReadList(new LinkReader(new LinkWriter().U16(17).ToArray()))), "reader rejects a forged count of 17 offers");
            Check(Throws<LinkFormatException>(() => ReleaseAnswerEntry.ReadList(new LinkReader(new LinkWriter().U16(17).ToArray()))), "reader rejects a forged count of 17 answers");
            Check(Throws<LinkFormatException>(() => VacuumNudgeReq.Read(new LinkReader(new LinkWriter().U16(17).ToArray()))), "reader rejects a forged nudge of 17 ids");
            Check(Throws<LinkFormatException>(() => ContainerPrefsMsg.Read(new LinkReader(new LinkWriter().Bool(true).U8(0).F32(0f).U16(33).ToArray()))), "reader rejects a forged filter of 33 tokens");
            Check(Throws<LinkFormatException>(() => ContainerPrefsMsg.Read(new LinkReader(new LinkWriter().Bool(true).U8(0).F32(0f).U16(1).U16(97).ToArray()))), "reader rejects a forged 97-byte token length");
            Check(Throws<LinkFormatException>(() => VacuumMovedEntry.ReadList(new LinkReader(new LinkWriter().U16(9).ToArray()))), "reader rejects a forged count of 9 moved entries");

            // The meaning of the flag set a server sends in ParamKey.VacuumFlags.
            ParamBag bag = new ParamBag().SetU16(ParamKey.VacuumFlags, (ushort)(VacuumFlag.Release | VacuumFlag.Toasts)).SetF32(ParamKey.VacuumRadius, 12f).SetU16(ParamKey.PrefsFilterMax, 16);
            ParamBag bagBack = ParamBag.Read(new LinkReader(WriteBytes(bag.Write)));
            VacuumFlag flags = (VacuumFlag)bagBack.GetU16(ParamKey.VacuumFlags, 0);
            Check((flags & VacuumFlag.Release) != 0 && (flags & VacuumFlag.Toasts) != 0 && (flags & VacuumFlag.Nudge) == 0 && (flags & VacuumFlag.Prefs) == 0, "the server's vacuum flags read back");
            Check(bagBack.GetF32(ParamKey.VacuumRadius, 0) == 12f && bagBack.GetU16(ParamKey.PrefsFilterMax, 0) == 16, "vacuum radius and filter limit read back");
            Check((VacuumFlag)new ParamBag().GetU16(ParamKey.VacuumFlags, 0) == VacuumFlag.None, "a server that never sent the flags reads as 'it does none of it'");
        }

        private static byte[] WriteBytes(Action<LinkWriter> write)
        {
            LinkWriter w = new LinkWriter();
            write(w);
            return w.ToArray();
        }

        private static ReportStatsReq SampleReport() => new ReportStatsReq
        {
            Deltas = new List<ReportedStatDelta> { new ReportedStatDelta { Stat = ReportedStat.Crafts, Delta = 5 }, new ReportedStatDelta { Stat = ReportedStat.Trees, Delta = 2 } },
            TopSkill = "Swords",
            TopSkillLevel = 54,
            SkillLevelsSum = 321,
        };

        private static void ReportedStats()
        {
            Section("player-reported statistics (R2)");
            Check((byte)Op.ReportStats == 64 && (byte)Op.ClearReportedStats == 65, "report op numbers are stable");
            Check((byte)ParamKey.ReportMinSeconds == 10, "the report interval param key is stable");
            Check((uint)Feature.ReportedStats == 32, "the reported-stats feature bit is stable");
            Check((byte)ReportedStat.Crafts == 1 && (byte)ReportedStat.Builds == 2 && (byte)ReportedStat.Trees == 3 && (byte)ReportedStat.BossLastHits == 4 && (byte)ReportedStat.Kills == 5 && (byte)ReportedStat.BossKills == 6, "reported stat numbers are stable");

            byte[] report = LinkEnvelope.EncodeRequest(1, Op.ReportStats, w => SampleReport().Write(w));
            Check(Hex(report) == "A1 82 01 00 00 00 40 02 01 05 00 00 00 03 02 00 00 00 06 00 53 77 6F 72 64 73 36 00 41 01", "report stats: " + Hex(report));
            byte[] clear = LinkEnvelope.EncodeRequest(2, Op.ClearReportedStats);
            Check(Hex(clear) == "A1 82 02 00 00 00 41", "clear reported stats: " + Hex(clear));

            ReportStatsReq back = ReportStatsReq.Read(new LinkReader(report, 7, report.Length - 7));
            Check(back.Deltas.Count == 2 && back.Deltas[0].Stat == ReportedStat.Crafts && back.Deltas[0].Delta == 5 && back.Deltas[1].Stat == ReportedStat.Trees && back.Deltas[1].Delta == 2, "deltas round-trip");
            Check(back.TopSkill == "Swords" && back.TopSkillLevel == 54 && back.SkillLevelsSum == 321, "skills round-trip");

            ReportStatsReq empty = new ReportStatsReq();
            ReportStatsReq emptyBack = ReportStatsReq.Read(new LinkReader(WriteBytes(empty.Write)));
            Check(emptyBack.Deltas.Count == 0 && emptyBack.TopSkill == "" && emptyBack.TopSkillLevel == 0 && emptyBack.SkillLevelsSum == 0, "a report with only skills (or nothing) round-trips");

            ReportStatsReq extreme = new ReportStatsReq { Deltas = Enumerable.Range(0, ReportStatsReq.MaxStats).Select(i => new ReportedStatDelta { Stat = (ReportedStat)(i + 1), Delta = uint.MaxValue - (uint)i }).ToList(), TopSkill = new string('x', 32), TopSkillLevel = ushort.MaxValue, SkillLevelsSum = ushort.MaxValue };
            ReportStatsReq extremeBack = ReportStatsReq.Read(new LinkReader(WriteBytes(extreme.Write)));
            Check(extremeBack.Deltas.Count == 8 && extremeBack.Deltas[7].Delta == uint.MaxValue - 7 && extremeBack.TopSkill.Length == 32 && extremeBack.TopSkillLevel == ushort.MaxValue, "eight deltas, a 32-byte skill name and extreme values round-trip");

            Check(Throws<ArgumentException>(() => new ReportStatsReq { Deltas = Enumerable.Repeat(new ReportedStatDelta(), 9).ToList() }.Write(new LinkWriter())), "writer refuses nine stats");
            Check(Throws<ArgumentException>(() => new ReportStatsReq { TopSkill = new string('x', 33) }.Write(new LinkWriter())), "writer refuses a 33-byte skill name");
            Check(Throws<LinkFormatException>(() => ReportStatsReq.Read(new LinkReader(new LinkWriter().U8(9).ToArray()))), "reader rejects a forged count of nine stats");
            Check(Throws<LinkFormatException>(() => ReportStatsReq.Read(new LinkReader(new LinkWriter().U8(0).U16(33).ToArray()))), "reader rejects a forged 33-byte skill name");
        }

        private static Dictionary<ReportedStat, long> Counters(long crafts = 0, long builds = 0, long trees = 0, long boss = 0, long kills = 0, long bossKills = 0) => new Dictionary<ReportedStat, long>
        {
            { ReportedStat.Crafts, crafts },
            { ReportedStat.Builds, builds },
            { ReportedStat.Trees, trees },
            { ReportedStat.BossLastHits, boss },
            { ReportedStat.Kills, kills },
            { ReportedStat.BossKills, bossKills },
        };

        private static string Pretty(IEnumerable<ReportedStatDelta> deltas) => string.Join(",", deltas.Select(d => d.Stat + "=" + d.Delta));

        private static void ReportArithmetic()
        {
            Section("what is reported, and what the player agreed to");

            // Deltas from a baseline.
            StatTracker tracker = new StatTracker();
            Check(tracker.Pending(Counters(10, 5, 2, 0)).Count == 0, "without a baseline the first look reports nothing (it just starts there)");
            tracker.Reset(Counters(10, 5, 2, 0));
            Check(tracker.Pending(Counters(10, 5, 2, 0)).Count == 0, "nothing changed: nothing to report");
            List<ReportedStatDelta> first = tracker.Pending(Counters(13, 5, 3, 0));
            Check(Pretty(first) == "Crafts=3,Trees=1", "what rose is reported, in a fixed order: " + Pretty(first));
            Check(Pretty(tracker.Pending(Counters(13, 5, 3, 0))) == "Crafts=3,Trees=1", "a report that was not acknowledged stays pending");
            // More happens while the report is in flight; the acknowledgement moves the baseline by exactly what was sent.
            tracker.Acknowledge(first);
            Check(tracker.Pending(Counters(13, 5, 3, 0)).Count == 0, "acknowledged: nothing pending");
            Check(Pretty(tracker.Pending(Counters(14, 5, 3, 1))) == "Crafts=1,BossLastHits=1", "what happened after the acknowledged report is the next report");
            StatTracker inFlight = new StatTracker();
            inFlight.Reset(Counters(0, 0, 0, 0));
            List<ReportedStatDelta> sent = inFlight.Pending(Counters(crafts: 4));
            inFlight.Acknowledge(sent);
            Check(Pretty(inFlight.Pending(Counters(crafts: 9))) == "Crafts=5", "increments that arrived while the report was in flight are not lost or counted twice");

            // Kills cannot be counted by the server (the creature's owner registers its own player's kill locally), so they are reported like the rest.
            StatTracker kills = new StatTracker();
            kills.Reset(Counters(kills: 100, bossKills: 3));
            Check(Pretty(kills.Pending(Counters(kills: 107, bossKills: 4))) == "Kills=7,BossKills=1", "kills and boss kills are reported, after the other stats in a fixed order");
            Check(StatTracker.Tracked.Count == 6, "six counters are tracked");

            // A counter that goes down (a character file swapped) rebaselines silently.
            StatTracker down = new StatTracker();
            down.Reset(Counters(crafts: 10));
            Check(down.Pending(Counters(crafts: 4)).Count == 0, "a counter below its baseline reports nothing");
            Check(Pretty(down.Pending(Counters(crafts: 6))) == "Crafts=2", "and counts from where it now is");
            StatTracker missing = new StatTracker();
            missing.Reset(Counters(crafts: 10));
            Check(missing.Pending(new Dictionary<ReportedStat, long>()).Count == 0 && Pretty(missing.Pending(Counters(crafts: 3))) == "Crafts=3", "a counter that vanished counts as zero and rebaselines");

            // The server rejects a delta above a million; a bigger jump goes out in pieces and still adds up.
            StatTracker big = new StatTracker();
            big.Reset(Counters());
            long target = 2500000;
            long total = 0;
            int rounds = 0;
            while (true)
            {
                List<ReportedStatDelta> piece = big.Pending(Counters(crafts: target));
                if (piece.Count == 0)
                {
                    break;
                }
                Check(piece[0].Delta <= StatTracker.MaxDelta, "no single delta is above the server's ceiling");
                total += piece[0].Delta;
                big.Acknowledge(piece);
                rounds++;
            }
            Check(total == target && rounds == 3, "2.5 million goes out as 1,000,000 + 1,000,000 + 500,000 and adds up exactly");

            // Skills.
            Check(SkillText.Humanize("WoodCutting") == "Wood Cutting" && SkillText.Humanize("Swords") == "Swords" && SkillText.Humanize("ElementalMagic") == "Elemental Magic" && SkillText.Humanize("") == "", "skill names are spaced like a person writes them");
            Check(SkillText.Sanitize("Sw0rds!") == "Swrds" && SkillText.Sanitize("O'Brien-Smith") == "O'Brien-Smith" && SkillText.Sanitize("  Hi  ") == "Hi" && SkillText.Sanitize("<b>x</b>") == "bxb", "only what the server accepts survives: letters, spaces, apostrophes, hyphens");
            Check(SkillText.Sanitize(new string('a', 100)).Length == 32, "a skill name is cut at 32 bytes");
            SkillSummary s = SkillText.Summarise(new[]
            {
                new KeyValuePair<string, float>("Swords", 54.9f),
                new KeyValuePair<string, float>("Run", 20f),
                new KeyValuePair<string, float>("WoodCutting", 54f),
            });
            Check(s.Top == "Swords" && s.TopLevel == 54 && s.Sum == 128, "top skill is the highest (the first on a tie); levels are floored: " + s.Top + " " + s.TopLevel + " " + s.Sum);
            Check(SkillText.Summarise(new[] { new KeyValuePair<string, float>("A", 10f), new KeyValuePair<string, float>("B", 10f) }).Top == "A", "a tie goes to the first");
            SkillSummary none = SkillText.Summarise(new[] { new KeyValuePair<string, float>("Run", 0.9f) });
            Check(none.Top == "" && none.TopLevel == 0 && none.Sum == 0, "below level 1 is no skill at all");
            SkillSummary silly = SkillText.Summarise(new[] { new KeyValuePair<string, float>("Run", 150f), new KeyValuePair<string, float>("Jump", float.NaN), new KeyValuePair<string, float>("Sneak", -4f) });
            Check(silly.TopLevel == 100 && silly.Sum == 100, "levels are clamped to 0-100 and NaN counts as 0");
            Check(SkillText.Summarise(Enumerable.Range(0, 1000).Select(i => new KeyValuePair<string, float>("S" + i, 100f))).Sum == ushort.MaxValue, "the sum cannot overflow its u16");
            Check(SkillText.Summarise(new KeyValuePair<string, float>[0]).Equals(new SkillSummary("", 0, 0)), "no skills: an empty summary");

            // Consent.
            const string server = "steam/76561198000000000/203.0.113.7:2456";
            Check(ConsentBook.Get("", server) == ConsentAnswer.Unknown, "never asked: unknown");
            string book = ConsentBook.Set("", server, ConsentAnswer.Yes);
            Check(ConsentBook.Get(book, server) == ConsentAnswer.Yes && ConsentBook.Get(book, "socket/other:1") == ConsentAnswer.Unknown, "a yes is kept for that server only");
            book = ConsentBook.Set(book, "socket/other:1", ConsentAnswer.No);
            book = ConsentBook.Set(book, server, ConsentAnswer.No);
            Check(ConsentBook.Get(book, server) == ConsentAnswer.No && ConsentBook.Get(book, "socket/other:1") == ConsentAnswer.No && book.Split(';').Length == 2, "changing one answer replaces it and leaves the others: " + book);
            Check(ConsentBook.Get(ConsentBook.Set(book, server, ConsentAnswer.Unknown), server) == ConsentAnswer.Unknown, "setting unknown forgets the answer");
            Check(ConsentBook.Get("a=YES; b = no ;;junk;=x;", "a") == ConsentAnswer.Yes && ConsentBook.Get("a=YES; b = no ;;junk;=x;", "b") == ConsentAnswer.No && ConsentBook.Get("a=YES; b = no ;;junk;=x;", "junk") == ConsentAnswer.Unknown, "hand-edited text is read leniently");
            Check(ConsentBook.Get(ConsentBook.Set("", "bad;key=1,2", ConsentAnswer.Yes), "bad;key=1,2") == ConsentAnswer.Yes && !ConsentBook.Set("", "bad;key=1,2", ConsentAnswer.Yes).Contains("bad;"), "separator characters in a server's name cannot break the format");
            string many = "";
            for (int i = 0; i < 200; i++)
            {
                many = ConsentBook.Set(many, "s" + i, ConsentAnswer.Yes);
            }
            Check(many.Split(';').Length == ConsentBook.MaxEntries && ConsentBook.Get(many, "s199") == ConsentAnswer.Yes && ConsentBook.Get(many, "s0") == ConsentAnswer.Unknown, "the book is bounded and keeps the newest answers");

            // Who has been reported to.
            string sentList = ConsentBook.Add("", server);
            Check(ConsentBook.Contains(sentList, server) && ConsentBook.Add(sentList, server) == sentList && !ConsentBook.Contains(sentList, "socket/other:1"), "the list of servers reported to");
            Check(ConsentBook.Remove(sentList, server) == "" && !ConsentBook.Contains(ConsentBook.Remove(ConsentBook.Add(sentList, "x"), server), server), "a server can be removed once it has forgotten the player");

            // The standing mode and the per-server answer: an explicit no for a server always wins.
            bool matrix = true;
            foreach (ShareMode mode in new[] { ShareMode.Ask, ShareMode.Always, ShareMode.Never })
            {
                foreach (ConsentAnswer per in new[] { ConsentAnswer.Unknown, ConsentAnswer.Yes, ConsentAnswer.No })
                {
                    ConsentAnswer expected = mode == ShareMode.Never || per == ConsentAnswer.No ? ConsentAnswer.No
                        : per == ConsentAnswer.Yes || mode == ShareMode.Always ? ConsentAnswer.Yes
                        : ConsentAnswer.Unknown;
                    matrix &= ConsentBook.Effective(mode, per) == expected;
                }
            }
            Check(matrix, "all nine mode x answer combinations");
            Check(ConsentBook.Effective(ShareMode.Always, ConsentAnswer.No) == ConsentAnswer.No && ConsentBook.Effective(ShareMode.Never, ConsentAnswer.Yes) == ConsentAnswer.No, "'Not on this server' beats Always, and Never beats a yes");
            Check(ConsentBook.Effective(ShareMode.Ask, ConsentAnswer.Unknown) == ConsentAnswer.Unknown, "Ask with no answer yet: ask");
        }

        private static ReleaseReason Decide(bool zdo = true, bool owner = true, bool judge = true, bool eligible = true, bool pending = false, float distance = 10f, float range = 2f)
            => ReleaseRules.Decide(new ReleaseFacts(zdo, owner, judge, eligible, pending, distance, range));

        private static void ReleaseDecisions()
        {
            Section("when a client hands a ground stack to the server");
            Check(Decide() == ReleaseReason.None, "a stack far from the player is released");
            Check(Decide(zdo: false) == ReleaseReason.Gone, "no such stack: Gone");
            Check(Decide(owner: false) == ReleaseReason.NotOwner, "not ours: NotOwner");
            Check(Decide(judge: false) == ReleaseReason.Busy, "cannot judge (no player, not loaded, link not ready): Busy");
            Check(Decide(pending: true, distance: 500f) == ReleaseReason.PlayerOnIt, "the player pressed E and is waiting for it: PlayerOnIt, however far it lies");

            // The geometry of Player.AutoPickup (range 2 m, measured from the player + 1 m up) plus the collider margin.
            float edge = 2f + ReleaseRules.ColliderMarginMetres;
            Check(edge == 2.75f, "the margin is 0.75 m: a stack within 2.75 m is the player's");
            Check(Decide(distance: 0f) == ReleaseReason.PlayerOnIt, "a stack at the player's feet is theirs");
            Check(Decide(distance: edge) == ReleaseReason.PlayerOnIt, "exactly at the edge it is still theirs");
            Check(Decide(distance: edge + 0.001f) == ReleaseReason.None, "just beyond the edge it is released");
            Check(Decide(distance: 0f, eligible: false) == ReleaseReason.None, "a stack the player's auto-pickup ignores (they dropped it, a piece, a unique item they hold) is released even at their feet");
            Check(Decide(distance: 1f, range: 4f) == ReleaseReason.PlayerOnIt && Decide(distance: 4.5f, range: 4f) == ReleaseReason.PlayerOnIt && Decide(distance: 4.8f, range: 4f) == ReleaseReason.None, "the range comes from the player, not a constant");

            // Precedence: a stack that does not exist is Gone whatever else is true, and so on down.
            Check(Decide(zdo: false, owner: false, judge: false, pending: true) == ReleaseReason.Gone, "Gone beats everything");
            Check(Decide(owner: false, judge: false, pending: true) == ReleaseReason.NotOwner, "NotOwner beats Busy and PlayerOnIt");
            Check(Decide(judge: false, pending: true, distance: 0f) == ReleaseReason.Busy, "Busy beats PlayerOnIt");

            // Over every combination: None (release) only when it exists, is ours, can be judged, nobody is waiting for it and the player's pickup would not claim it.
            bool consistent = true;
            foreach (bool zdo in new[] { false, true })
            {
                foreach (bool owner in new[] { false, true })
                {
                    foreach (bool judge in new[] { false, true })
                    {
                        foreach (bool eligible in new[] { false, true })
                        {
                            foreach (bool pending in new[] { false, true })
                            {
                                foreach (float distance in new[] { 0f, 1.9f, 2f, 2.75f, 2.76f, 3f, 30f })
                                {
                                    bool released = Decide(zdo, owner, judge, eligible, pending, distance) == ReleaseReason.None;
                                    bool expected = zdo && owner && judge && !pending && !(eligible && distance <= 2.75f);
                                    consistent &= released == expected;
                                }
                            }
                        }
                    }
                }
            }
            Check(consistent, "all 448 combinations: a stack is released only when nothing claims it");
        }

        private static void ToastText()
        {
            Section("the vacuum toast");
            Func<string, string> item = t => t.Replace("$item_", "");
            Func<int, string> chest = h => "chest" + h;
            VacuumMovedEntry E(string token, int amount, int prefab) => new VacuumMovedEntry { Item = token, Amount = (ushort)amount, ChestPrefab = prefab };

            Check(VacuumText.Toast(new List<VacuumMovedEntry>(), item, chest) == "", "nothing moved: no toast");
            Check(VacuumText.Toast(new[] { E("$item_wood", 0, 1) }, item, chest) == "", "an entry that moved nothing is not mentioned");
            Check(VacuumText.Toast(new[] { E("$item_wood", 12, 1) }, item, chest) == "+12 wood -> chest1", "one stack");
            Check(VacuumText.Toast(new[] { E("$item_wood", 12, 1), E("$item_stone", 5, 1) }, item, chest) == "+12 wood, +5 stone -> chest1", "two item types into one chest are grouped");
            Check(VacuumText.Toast(new[] { E("$item_wood", 12, 1), E("$item_stone", 5, 2) }, item, chest) == "+12 wood -> chest1; +5 stone -> chest2", "two chests are named in order of appearance");
            Check(VacuumText.Toast(new[] { E("$item_wood", 12, 1), E("$item_stone", 5, 2), E("$item_flint", 3, 1) }, item, chest) == "+12 wood, +3 flint -> chest1; +5 stone -> chest2", "a later entry for an earlier chest joins that chest's group");
            Check(VacuumText.Toast(new[] { E("a", 1, 1), E("b", 1, 1), E("c", 1, 1), E("d", 1, 1), E("e", 1, 1) }, item, chest) == "+1 a, +1 b, +1 c, +2 more -> chest1", "more than three item types in a chest are counted");
            Check(VacuumText.Toast(new[] { E("a", 1, 1), E("b", 1, 2), E("c", 1, 3) }, item, chest) == "+1 a -> chest1; +1 b -> chest2 (+1 more chest)", "a third chest is counted");
            Check(VacuumText.Toast(new[] { E("a", 1, 1), E("b", 1, 2), E("c", 1, 3), E("d", 1, 4) }, item, chest) == "+1 a -> chest1; +1 b -> chest2 (+2 more chests)", "further chests are counted in the plural");
            Check(VacuumText.Toast(new[] { E("$item_wood", 65535, -7) }, item, chest) == "+65535 wood -> chest-7", "the largest amount and a negative prefab hash format");
        }

        private static StationStatus St(StationKind kind, StationFlags flags, StationReason reason = StationReason.Unknown, ushort age = ushort.MaxValue)
            => new StationStatus { Id = new ZdoRef(1, 1), Kind = kind, Flags = flags, Reason = reason, NoteAgeSeconds = age };

        private static void StationWords()
        {
            Section("the words for a station's state");
            Check(StationText.HealthOf(St(StationKind.Smelter, StationFlags.None)) == StationText.Health.Off, "switched off reads as off");
            Check(StationText.HealthOf(St(StationKind.Smelter, StationFlags.Enabled)) == StationText.Health.Off, "a smelter with both halves off reads as off");
            Check(StationText.HealthOf(St(StationKind.Fireplace, StationFlags.Enabled | StationFlags.OreOn)) == StationText.Health.Off, "a fire with its fuel off reads as off");
            Check(StationText.HealthOf(St(StationKind.Smelter, StationFlags.All, StationReason.Fed)) == StationText.Health.Running, "fed recently: running");
            Check(StationText.HealthOf(St(StationKind.Smelter, StationFlags.All, StationReason.Full)) == StationText.Health.Running, "full: running");
            Check(StationText.HealthOf(St(StationKind.Smelter, StationFlags.All, StationReason.NoFuelSource)) == StationText.Health.NeedsAttention, "no fuel in reach needs attention");
            Check(StationText.HealthOf(St(StationKind.Kiln, StationFlags.All, StationReason.NoInputSource)) == StationText.Health.NeedsAttention, "no wood in reach needs attention");
            Check(StationText.HealthOf(St(StationKind.Kiln, StationFlags.All, StationReason.KilnFilter)) == StationText.Health.NeedsAttention, "the kiln filter needs attention");
            Check(StationText.HealthOf(St(StationKind.Smelter, StationFlags.None, StationReason.NoFuelSource)) == StationText.Health.Off, "a switched-off station is off, not 'needs attention'");

            Check(StationText.Reason(St(StationKind.Smelter, StationFlags.All, StationReason.Fed, 4)) == "fed 4 s ago", "fed 4 s ago");
            Check(StationText.Reason(St(StationKind.Smelter, StationFlags.All, StationReason.NoInputSource)) == "no ore in reach", "a smelter wants ore");
            Check(StationText.Reason(St(StationKind.Kiln, StationFlags.All, StationReason.NoInputSource)) == "no wood in reach", "a kiln wants wood");
            Check(StationText.Reason(St(StationKind.Smelter, StationFlags.All)) == "", "no reason, no words");
            Check(StationText.Ago(0) == "0 s" && StationText.Ago(89) == "89 s" && StationText.Ago(90) == "1 min" && StationText.Ago(5399) == "89 min" && StationText.Ago(5400) == "1 h" && StationText.Ago(ushort.MaxValue) == "never", "ages: seconds, minutes, hours, never");

            Check(StationText.ByHand(St(StationKind.Smelter, StationFlags.All)) == "", "all automatic: nothing by hand");
            Check(StationText.ByHand(St(StationKind.Smelter, StationFlags.Enabled | StationFlags.FuelOn)) == "ore by hand", "ore by hand");
            Check(StationText.ByHand(St(StationKind.Smelter, StationFlags.Enabled | StationFlags.OreOn)) == "fuel by hand", "fuel by hand");
            Check(StationText.ByHand(St(StationKind.Smelter, StationFlags.Enabled)) == "fuel and ore by hand", "both by hand");
            Check(StationText.ByHand(St(StationKind.Fireplace, StationFlags.Enabled | StationFlags.FuelOn)) == "", "a fire has no ore to feed by hand");

            // Found live (2026-10-11): the server never feeds fuel to a station without a fuel item, so a kiln has ONE half - its wood.
            Check(StationLogic.HasFuelHalf(StationKind.Smelter) && StationLogic.HasFuelHalf(StationKind.Fireplace) && !StationLogic.HasFuelHalf(StationKind.Kiln), "a kiln has no fuel half");
            Check(StationLogic.HasOreHalf(StationKind.Smelter) && StationLogic.HasOreHalf(StationKind.Kiln) && !StationLogic.HasOreHalf(StationKind.Fireplace), "a fire has no ore half");
            Check(StationText.HealthOf(St(StationKind.Kiln, StationFlags.Enabled | StationFlags.FuelOn)) == StationText.Health.Off, "a kiln with its wood off reads as off, however its fuel bit reads");
            Check(StationText.HealthOf(St(StationKind.Kiln, StationFlags.Enabled | StationFlags.OreOn, StationReason.Fed)) == StationText.Health.Running, "a kiln needs only its wood half to be running");
            Check(StationText.ByHand(St(StationKind.Kiln, StationFlags.Enabled | StationFlags.FuelOn)) == "wood by hand", "a kiln's second half is called wood");
            Check(StationText.ByHand(St(StationKind.Kiln, StationFlags.Enabled | StationFlags.OreOn)) == "", "a kiln has no fuel to feed by hand");
            Check(StationText.ByHand(St(StationKind.Kiln, StationFlags.Enabled)) == "wood by hand", "a kiln with nothing fed automatically says only wood");

            Check(StationText.Why(Status.OutOfRange) == "too far away" && StationText.Why((Status)255) == "the server did not answer" && StationText.Why(Status.Insufficient).StartsWith("request failed"), "reply wording");

            List<StationStatus> mix = new List<StationStatus>
            {
                St(StationKind.Smelter, StationFlags.All, StationReason.Fed),
                St(StationKind.Smelter, StationFlags.None),
                St(StationKind.Kiln, StationFlags.All, StationReason.NoInputSource),
                St(StationKind.Fireplace, StationFlags.All, StationReason.Full),
            };
            StationText.Count(mix, out int total, out int running, out int off, out int attention);
            Check(total == 4 && running == 2 && off == 1 && attention == 1, "the panel's counts add up");
        }

        /// <summary>Emulates the server's SupplySwitch.TrySet exactly: a set takes the masked bits of Values, a toggle flips the masked bits.</summary>
        private static StationFlags Apply(StationFlags before, SetStationPrefsReq r)
        {
            StationFlags mask = r.Mask & StationFlags.All;
            return r.Toggle ? before ^ mask : (before & ~mask) | (r.Values & mask);
        }

        private static StationStatus Station(StationKind kind, StationFlags flags) => new StationStatus { Id = new ZdoRef(1, 1), Kind = kind, Flags = flags };

        private static StationFlags Press(StationKind kind, StationFlags state, StationFlags key)
        {
            SetStationPrefsReq req = StationLogic.Decide(new ZdoRef(1, 1), key, Station(kind, state));
            return Apply(state, req);
        }

        private static void KeyPresses()
        {
            Section("what a key press means for each station state");
            ZdoRef id = new ZdoRef(1, 1);

            SetStationPrefsReq blind = StationLogic.Decide(id, StationFlags.Enabled, null);
            Check(blind.Toggle && blind.Mask == StationFlags.Enabled, "no status seen yet: ask the server to flip");

            // H on a fully-fed smelter turns it off; H again turns it back to fully fed.
            StationFlags off = Press(StationKind.Smelter, StationFlags.All, StationFlags.Enabled);
            Check(off == (StationFlags.FuelOn | StationFlags.OreOn), "H on a smelter that is on clears only Enabled");
            Check(Press(StationKind.Smelter, off, StationFlags.Enabled) == StationFlags.All, "H again puts it back to all-on");

            // Fine-grained choices survive a switch off and on.
            StationFlags handOre = StationFlags.Enabled | StationFlags.FuelOn;
            StationFlags offKeepingChoice = Press(StationKind.Smelter, handOre, StationFlags.Enabled);
            Check(offKeepingChoice == StationFlags.FuelOn, "switching off keeps the fuel choice");
            Check(Press(StationKind.Smelter, offKeepingChoice, StationFlags.Enabled) == handOre, "switching back on keeps 'ore by hand'");

            // Idempotent: the same press from the same view twice ends in the same place (two players, or a stale hover).
            StationFlags once = Apply(StationFlags.All, StationLogic.Decide(id, StationFlags.Enabled, Station(StationKind.Smelter, StationFlags.All)));
            StationFlags twice = Apply(once, StationLogic.Decide(id, StationFlags.Enabled, Station(StationKind.Smelter, StationFlags.All)));
            Check(once == twice, "the same press sent twice from the same view ends in the same state");
            StationFlags staleView = Apply(StationFlags.FuelOn | StationFlags.OreOn, StationLogic.Decide(id, StationFlags.Enabled, Station(StationKind.Smelter, StationFlags.All)));
            Check((staleView & StationFlags.Enabled) == 0, "a stale 'it is on' view still turns an already-off station off, never back on");

            // A fire has only fuel: fuel off IS off, and H must bring it back.
            StationFlags fireNoFuel = StationFlags.Enabled | StationFlags.OreOn;
            Check(!StationLogic.EffectivelyOn(Station(StationKind.Fireplace, fireNoFuel)), "a fire with its fuel off reads as off");
            Check(Press(StationKind.Fireplace, fireNoFuel, StationFlags.Enabled) == StationFlags.All, "H on such a fire resets it so the press visibly does something");

            // A smelter with both halves off is off however its main switch reads, and H revives it fully.
            StationFlags bothManual = StationFlags.Enabled;
            Check(!StationLogic.EffectivelyOn(Station(StationKind.Smelter, bothManual)), "a smelter with both halves off reads as off");
            Check(Press(StationKind.Smelter, bothManual, StationFlags.Enabled) == StationFlags.All, "H on it turns both halves back on");

            // The half keys.
            Check(Press(StationKind.Smelter, StationFlags.All, StationFlags.OreOn) == (StationFlags.Enabled | StationFlags.FuelOn), "Ctrl+H on a fed smelter stops only its ore");
            Check(Press(StationKind.Smelter, StationFlags.Enabled | StationFlags.FuelOn, StationFlags.OreOn) == StationFlags.All, "Ctrl+H again resumes it");
            Check(Press(StationKind.Smelter, StationFlags.None, StationFlags.FuelOn) == (StationFlags.Enabled | StationFlags.FuelOn), "switching a half ON on a switched-off station also switches the station on");
            Check(Press(StationKind.Kiln, StationFlags.All, StationFlags.FuelOn) == (StationFlags.Enabled | StationFlags.OreOn), "the pure decision for a fuel key on a kiln is still a well-formed set (the key handler refuses to send it: a kiln has no fuel)");

            // A kiln has only its wood: wood off IS off, and H must bring it back.
            StationFlags kilnNoWood = StationFlags.Enabled | StationFlags.FuelOn;
            Check(!StationLogic.EffectivelyOn(Station(StationKind.Kiln, kilnNoWood)), "a kiln with its wood off reads as off");
            Check(Press(StationKind.Kiln, kilnNoWood, StationFlags.Enabled) == StationFlags.All, "H on such a kiln resets it so the press visibly does something");
            Check(Press(StationKind.Kiln, StationFlags.All, StationFlags.OreOn) == (StationFlags.Enabled | StationFlags.FuelOn), "Ctrl+H on a kiln stops its wood");

            // Every state x every key: the result never has a bit outside the three and a press from a seen state never flips by toggle.
            bool clean = true;
            foreach (StationKind kind in new[] { StationKind.Fireplace, StationKind.Smelter, StationKind.Kiln })
            {
                for (int bits = 0; bits < 8; bits++)
                {
                    foreach (StationFlags key in new[] { StationFlags.Enabled, StationFlags.FuelOn, StationFlags.OreOn })
                    {
                        SetStationPrefsReq r = StationLogic.Decide(id, key, Station(kind, (StationFlags)bits));
                        if (r.Toggle || (r.Mask & ~StationFlags.All) != 0 || (r.Values & ~r.Mask) != 0 || r.Mask == StationFlags.None)
                        {
                            clean = false;
                        }
                    }
                }
            }
            Check(clean, "all 72 state/key combinations produce a well-formed absolute set");
        }

        private static Func<string, int> Bag(params (string item, int count)[] stock)
        {
            Dictionary<string, int> d = stock.ToDictionary(x => x.item, x => x.count);
            return name => d.TryGetValue(name, out int n) ? n : 0;
        }

        private static string InOrder(IEnumerable<Need> needs) => string.Join(",", needs.Select(n => n.Item + "=" + n.Amount));

        private static void Fill()
        {
            Section("Shift+E fill (room, plan, and who pays - the part where a mistake loses items)");

            // Room, exactly as vanilla decides it.
            Check(FillMath.OreRoom(0, 10) == 10 && FillMath.OreRoom(7, 10) == 3 && FillMath.OreRoom(10, 10) == 0 && FillMath.OreRoom(12, 10) == 0, "ore room: up to m_maxOre, never negative");
            Check(FillMath.OreRoom(-1, 10) == 10 && FillMath.OreRoom(3, 0) == 0, "ore room: a garbage queue counts as empty, a station without an ore cap takes none");
            Check(FillMath.SmelterFuelRoom(0f, 10) == 10 && FillMath.SmelterFuelRoom(9f, 10) == 1 && FillMath.SmelterFuelRoom(9.5f, 10) == 0 && FillMath.SmelterFuelRoom(0.5f, 10) == 9,
                "smelter fuel room: Smelter.OnAddFuel refuses above m_maxFuel - 1");
            Check(FillMath.SmelterFuelRoom(float.NaN, 10) == 0 && FillMath.SmelterFuelRoom(0f, 0) == 0, "smelter fuel room: NaN or no fuel slot -> nothing");
            Check(FillMath.FireplaceFuelRoom(0f, 10f) == 10 && FillMath.FireplaceFuelRoom(3.4f, 10f) == 6 && FillMath.FireplaceFuelRoom(9f, 10f) == 1 && FillMath.FireplaceFuelRoom(9.01f, 10f) == 0,
                "fire fuel room: Fireplace refuses once CeilToInt(fuel) >= m_maxFuel");
            Check(FillMath.FireplaceFuelRoom(float.NaN, 10f) == 0 && FillMath.FireplaceFuelRoom(0f, 0f) == 0 && FillMath.FireplaceFuelRoom(0f, float.NaN) == 0, "fire fuel room: NaN or no cap -> nothing");
            bool whole = true;
            foreach (float start in new[] { 0f, 0.3f, 3.4f, 7.99f, 8.99f, 9f })
            {
                int n = FillMath.FireplaceFuelRoom(start, 10f);
                float f = start;
                for (int i = 0; i < n; i++)
                {
                    float before = f;
                    f = Math.Clamp(Math.Clamp(f, 0f, 10f) + 1f, 0f, 10f); // Fireplace.RPC_AddFuel
                    whole &= Math.Abs(f - before - 1f) < 1e-4f;
                }
                whole &= (float)Math.Ceiling(f) >= 10f || n == FillMath.MaxUnits; // and then it really is full
            }
            Check(whole, "fire fuel room: every unit counted lands whole (none clamped away by the cap), and the fire is full after");

            // The order items are used in.
            Check(string.Join(",", FillMath.Order(new[] { "copper", "tin", "copper" }, new[] { "tin", "copper", "iron" })) == "copper,tin,iron", "order: what the station is working through first, then its own list, each once");
            Check(string.Join(",", FillMath.Order(new[] { "junk" }, new[] { "a", "b" })) == "a,b", "order: a queued item the station does not accept is ignored");

            // The plan: bag first, then the chests.
            string[] ores = { "copper", "tin" };
            FillMath.Plan plan = FillMath.Make(10, ores, Bag(("copper", 4), ("tin", 2)), Bag(("copper", 20)));
            Check(InOrder(plan.FromBag) == "copper=4,tin=2" && InOrder(plan.FromChests) == "copper=4" && plan.Total == 10, "plan: the bag first (every accepted item), the chests for the rest");
            plan = FillMath.Make(5, ores, Bag(("copper", 9)), Bag(("copper", 20)));
            Check(InOrder(plan.FromBag) == "copper=5" && plan.Chests == 0, "plan: a bag that fills it alone leaves the chests alone");
            plan = FillMath.Make(10, ores, Bag(("copper", 1)), Bag(("tin", 3)));
            Check(plan.Total == 4 && InOrder(plan.FromChests) == "tin=3", "plan: never more than the chests appear to hold");
            plan = FillMath.Make(10, ores, Bag(("copper", -5)), Bag(("tin", -1)));
            Check(plan.Total == 0, "plan: nothing anywhere (or nonsense counts) -> nothing planned");
            Check(FillMath.Make(0, ores, Bag(("copper", 5)), Bag()).Total == 0, "plan: a full station plans nothing");

            // What is sent when the room changed while the server was reserving.
            plan = FillMath.Make(10, ores, Bag(("copper", 4), ("tin", 2)), Bag(("copper", 20)));
            Check(FillMath.Fit(plan, 10, out List<Need> bag) && InOrder(bag) == "copper=4,tin=2", "fit: room unchanged -> everything");
            Check(FillMath.Fit(plan, 7, out bag) && InOrder(bag) == "copper=3", "fit: less room -> the reservation whole, the bag trimmed from the end");
            Check(!FillMath.Fit(plan, 3, out bag) && InOrder(bag) == "copper=3", "fit: no room for the whole reservation -> it goes back, the bag fills the room");
            Check(!FillMath.Fit(plan, 0, out bag) && bag.Count == 0, "fit: full meanwhile -> nothing is sent");
            Check(InOrder(FillMath.FirstUnits(new[] { new Need("a", 5), new Need("b", 3) }, 6)) == "a=5,b=1", "first units: the first units, in send order");

            // Who pays. Chest units are sent first.
            FillMath.Settle(4, 6, 10, out bool commit, out int remove);
            Check(commit && remove == 6, "settle: all 10 arrived -> the reservation is committed and 6 leave the bag");
            FillMath.Settle(4, 6, 0, out commit, out remove);
            Check(!commit && remove == 0, "settle: nothing arrived -> nothing is paid (the reservation goes back to the chests)");
            FillMath.Settle(4, 6, 3, out commit, out remove);
            Check(!commit && remove == 0, "settle: 3 of the 4 chest units arrived -> the reservation goes back (3 duplicated), the bag pays nothing");
            FillMath.Settle(4, 6, 7, out commit, out remove);
            Check(commit && remove == 3, "settle: 7 arrived -> the 4 chest units and the first 3 bag units are paid");
            FillMath.Settle(4, 6, 12, out commit, out remove);
            Check(commit && remove == 6, "settle: someone else fed it too -> never pay for more than was sent");
            FillMath.Settle(4, 6, -2, out commit, out remove);
            Check(!commit && remove == 0, "settle: the station used some up meanwhile -> nothing paid (a duplicate, never a loss)");
            FillMath.Settle(0, 5, 5, out commit, out remove);
            Check(!commit && remove == 5, "settle: a bag-only fill pays the bag");
            bool neverOverpays = true;
            bool paysWhenAllArrive = true;
            for (int c = 0; c <= 6; c++)
            {
                for (int b = 0; b <= 6; b++)
                {
                    for (int landed = -3; landed <= 15; landed++)
                    {
                        FillMath.Settle(c, b, landed, out commit, out remove);
                        int paid = (commit ? c : 0) + remove;
                        int arrived = Math.Max(0, Math.Min(landed, c + b));
                        neverOverpays &= paid <= arrived && remove >= 0 && remove <= b && (!commit || c > 0);
                        if (landed >= c + b)
                        {
                            paysWhenAllArrive &= remove == b && commit == (c > 0);
                        }
                    }
                }
            }
            Check(neverOverpays, "settle, 7 x 7 x 19 cases: the bag and the chests together never pay for more units than arrived");
            Check(paysWhenAllArrive, "settle, same cases: when everything arrived, everything is paid (no needless duplicates)");

            // Counting what arrived.
            Check(FillMath.LandedOre(3, 10) == 7 && FillMath.LandedOre(5, 4) == -1, "landed ore: the queue's change");
            Check(FillMath.LandedFuel(2f, 7f) == 5 && FillMath.LandedFuel(2f, 6.99f) == 5, "landed fuel: a fire burning a little while Alice watches still counts every unit");
            Check(FillMath.LandedFuel(2f, 6.4f) == 4 && FillMath.LandedFuel(5f, 4.9f) == 0, "landed fuel: a missing unit is never rounded into an arrived one");
            Check(FillMath.LandedFuel(float.NaN, 3f) == 0 && FillMath.LandedFuel(0f, float.PositiveInfinity) == 0, "landed fuel: NaN or infinity -> nothing arrived");

            // Is the owner's game ticking the station?
            long now = 638_000_000_000_000_000L;
            long second = TimeSpan.TicksPerSecond;
            Check(FillMath.OwnerTicking(now - 2 * second, now, 4.0) && !FillMath.OwnerTicking(now - 5 * second, now, 4.0), "owner ticking: a stamp younger than the limit, not older");
            Check(!FillMath.OwnerTicking(0L, now, 4.0) && FillMath.OwnerTicking(now + 3 * second, now, 4.0) && !FillMath.OwnerTicking(now + 10 * second, now, 4.0),
                "owner ticking: no stamp -> no; a few seconds of clock skew -> yes; a stamp from the far future -> no");

            // The toast.
            Check(FillMath.Added("Smelter", new[] { ("Copper ore", 4) }, 4, 0, false) == "Smelter: +4 Copper ore (from your bag)", "toast: bag only");
            Check(FillMath.Added("Smelter", new[] { ("Copper ore", 10) }, 4, 6, true) == "Smelter: +10 Copper ore (4 from your bag, 6 from chests) - full", "toast: bag and chests, now full");
            Check(FillMath.Added("Kiln", new[] { ("Wood", 6), ("Fine wood", 2) }, 0, 8, false) == "Kiln: +6 Wood, +2 Fine wood (from chests)", "toast: two items, chests only");
            Check(FillMath.Added("Fire", new (string, int)[0], 0, 0, false) == "Fire: nothing added", "toast: nothing");
        }

        private static void EscrowBatch()
        {
            Section("escrow batches (AAA_Crafting: one reservation, N crafts in one frame)");
            Need[] wood10 = { new Need("wood", 10) };

            // Worked example: 5 crafts of 10 wood, 23 in the bag -> reserve 27; escrow first: 10, 10, 7 (+3 bag), then 10, 10 from the bag.
            List<Need> total = EscrowMath.Times(wood10, 5);
            Check(Show(total) == "wood=50", "a batch of 5 needs 5 x 10");
            List<Need> lack = EscrowMath.Shortfall(total, Bag(("wood", 23)));
            Check(Show(lack) == "wood=27", "the batch reserves its whole shortfall once");
            Dictionary<string, int> remaining = EscrowMath.Total(lack);
            int[] expectEscrow = { 10, 10, 7, 0, 0 };
            int bag = 23;
            bool allMatch = true;
            for (int i = 0; i < 5; i++)
            {
                EscrowMath.UnitSplit(wood10, remaining, out List<Need> e, out List<Need> b);
                int esc = e.Sum(x => x.Amount), fromBag = b.Sum(x => x.Amount);
                allMatch &= esc == expectEscrow[i] && esc + fromBag == 10 && fromBag <= bag;
                foreach (Need n in e) remaining[n.Item] -= n.Amount;
                bag -= fromBag;
            }
            Check(allMatch && bag == 0 && EscrowMath.Exhausted(remaining), "escrow first: 10, 10, 7+3, then the bag; the bag ends at exactly 0 and the reservation is used up");

            // Exhaustive: every batch size, cost and bag. Over the whole batch the escrow parts sum to exactly what was reserved (no loss), the bag
            // parts to exactly what the bag gave (no creation), every unit costs exactly its requirement, every unit is covered (bag + what is left
            // reserved) at the moment it runs, and the reservation is exhausted no later than the last unit and never goes negative.
            int cases = 0;
            bool ok = true;
            for (int units = 1; units <= 8; units++)
            {
                for (int cost = 1; cost <= 12; cost++)
                {
                    for (int start = 0; start <= cost * units + 3; start++)
                    {
                        Need[] unit = { new Need("x", cost), new Need("y", 2) };
                        List<Need> need = EscrowMath.Shortfall(EscrowMath.Times(unit, units), Bag(("x", start), ("y", units * 2)));
                        Dictionary<string, int> left = EscrowMath.Total(need);
                        int reserved = left.TryGetValue("x", out int rx) ? rx : 0;
                        int bagX = start, usedEscrow = 0, usedBag = 0, bagY = units * 2;
                        for (int i = 0; i < units; i++)
                        {
                            int bx = bagX, by = bagY;
                            ok &= EscrowMath.Covers(unit, left, n => n == "x" ? bx : by);
                            EscrowMath.UnitSplit(unit, left, out List<Need> e, out List<Need> b);
                            int ex = e.Where(n => n.Item == "x").Sum(n => n.Amount), bxUse = b.Where(n => n.Item == "x").Sum(n => n.Amount);
                            ok &= ex + bxUse == cost && bxUse <= bagX;
                            foreach (Need n in e) { left[n.Item] -= n.Amount; ok &= left[n.Item] >= 0; }
                            bagX -= bxUse; usedEscrow += ex; usedBag += bxUse;
                            bagY -= b.Where(n => n.Item == "y").Sum(n => n.Amount);
                        }
                        ok &= usedEscrow == reserved && usedBag == Math.Min(start, cost * units) && EscrowMath.Exhausted(left) && bagY == 0;
                        cases++;
                    }
                }
            }
            Check(ok, $"batch conservation over {cases} cases: escrow used = reserved, bag used = what the bag held of it, every unit covered and exact");
        }

        private static Dictionary<string, int> Held(params (string item, int count)[] held) => held.ToDictionary(x => x.item, x => x.count);

        private static string Show(IEnumerable<Need> needs) => string.Join(",", needs.OrderBy(n => n.Item).Select(n => n.Item + "=" + n.Amount));

        private static void Escrow()
        {
            Section("escrow arithmetic (the part where a mistake loses or creates items)");
            Need[] wood10 = { new Need("wood", 10) };
            Need[] woodAndNails = { new Need("wood", 10), new Need("nails", 4) };

            Check(Show(EscrowMath.Shortfall(wood10, Bag(("wood", 4)))) == "wood=6", "shortfall: 10 needed, 4 in the bag, 6 to reserve");
            Check(EscrowMath.Shortfall(wood10, Bag(("wood", 10))).Count == 0 && EscrowMath.Shortfall(wood10, Bag(("wood", 99))).Count == 0, "shortfall: nothing to reserve when the bag has it");
            Check(Show(EscrowMath.Shortfall(woodAndNails, Bag(("wood", 10)))) == "nails=4", "shortfall: only the missing item is reserved");
            Check(Show(EscrowMath.Shortfall(new[] { new Need("wood", 3), new Need("wood", 4) }, Bag(("wood", 5)))) == "wood=2", "an item listed twice is summed first");

            // Covers: bag + escrow, to the unit.
            Check(EscrowMath.Covers(wood10, Held(("wood", 6)), Bag(("wood", 4))), "bag 4 + escrow 6 covers 10");
            Check(!EscrowMath.Covers(wood10, Held(("wood", 6)), Bag(("wood", 3))), "bag 3 + escrow 6 does not cover 10 (the bag lost one)");
            Check(!EscrowMath.Covers(woodAndNails, Held(("wood", 6)), Bag(("wood", 4))), "one item covered, the other not: not covered");
            Check(EscrowMath.Covers(wood10, null, Bag(("wood", 10))), "no escrow: the bag alone");

            // BagShare: what vanilla's consumption must take from the bag.
            Check(EscrowMath.BagShare(wood10, Held(("wood", 6)), Bag(("wood", 4)), out List<Need> share) && Show(share) == "wood=4", "bag gives 4, escrow covers 6");
            Check(!EscrowMath.BagShare(wood10, Held(("wood", 6)), Bag(("wood", 3)), out _), "bag cannot give its share: refuse (never consume less than the recipe costs)");
            Check(EscrowMath.BagShare(wood10, Held(("wood", 6)), Bag(("wood", 50)), out share) && Show(share) == "wood=4", "a bigger bag still gives only its share; the escrow share is used in full");
            Check(EscrowMath.BagShare(wood10, null, Bag(("wood", 10)), out share) && Show(share) == "wood=10", "no escrow: the whole requirement comes from the bag");
            Check(!EscrowMath.BagShare(wood10, null, Bag(("wood", 9)), out _), "no escrow and a short bag: refuse");
            Check(EscrowMath.BagShare(woodAndNails, Held(("nails", 4)), Bag(("wood", 10)), out share) && Show(share) == "wood=10", "escrow covers one whole item: the bag gives the other");
            Check(!EscrowMath.BagShare(wood10, Held(("wood", 12)), Bag(("wood", 0)), out _), "escrow holding MORE than the requirement uses is refused: committing it would destroy the surplus");
            Check(!EscrowMath.BagShare(wood10, Held(("stone", 1)), Bag(("wood", 10)), out _), "escrow holding an item the requirement does not use is refused for the same reason");

            // The invariant that matters, over many states: bag share + escrow share always equals the requirement exactly.
            bool exact = true;
            for (int need = 1; need <= 12; need++)
            {
                for (int held = 0; held <= need; held++)
                {
                    for (int bagCount = 0; bagCount <= 14; bagCount++)
                    {
                        Need[] req = { new Need("x", need) };
                        bool ok = EscrowMath.BagShare(req, Held(("x", held)), Bag(("x", bagCount)), out List<Need> fromBag);
                        int bagGives = fromBag.Count == 0 ? 0 : fromBag[0].Amount;
                        bool covers = EscrowMath.Covers(req, Held(("x", held)), Bag(("x", bagCount)));
                        if (ok != covers)
                        {
                            exact = false;
                        }
                        if (ok && bagGives + held != need)
                        {
                            exact = false; // would consume too little or too much
                        }
                    }
                }
            }
            Check(exact, "for every need/escrow/bag state: bag share + escrow = the requirement, and 'covered' agrees with 'can be consumed'");

            // NextShortfall: the next placement's reservation is sized for the bag AFTER this placement.
            Check(Show(EscrowMath.NextShortfall(wood10, Held(("wood", 6)), Bag(("wood", 4)))) == "wood=10", "need 10, bag 4 + escrow 6: after this one the bag is empty, the next needs all 10 reserved");
            Check(Show(EscrowMath.NextShortfall(wood10, null, Bag(("wood", 14)))) == "wood=6", "need 10, bag 14, nothing held: after this one the bag has 4, the next needs 6 reserved");
            Check(EscrowMath.NextShortfall(new[] { new Need("wood", 2) }, null, Bag(("wood", 5))).Count == 0, "need 2, bag 5: the bag covers the next one too");
            Check(Show(EscrowMath.NextShortfall(woodAndNails, Held(("wood", 5)), Bag(("wood", 5), ("nails", 9)))) == "wood=10", "per item: nails last, wood does not");

            // The click and the consumption must agree. The click is allowed on Covers (bag + escrow reach the cost) AND BagShare (the
            // consumption will accept this ticket); BagShare must therefore imply Covers, and with an escrow bigger than the requirement
            // (which Covers alone would wave through) BagShare refuses - so such a ticket can never let a placement through.
            bool shareImpliesCover = true;
            bool surplusAlwaysRefused = true;
            for (int need = 1; need <= 8; need++)
            {
                for (int held = 0; held <= 14; held++)
                {
                    for (int inBag = 0; inBag <= 14; inBag++)
                    {
                        Need[] req = { new Need("wood", need) };
                        bool covers = EscrowMath.Covers(req, Held(("wood", held)), Bag(("wood", inBag)));
                        bool shares = EscrowMath.BagShare(req, Held(("wood", held)), Bag(("wood", inBag)), out List<Need> given);
                        if (shares && !covers)
                        {
                            shareImpliesCover = false;
                        }
                        if (shares && (given.Sum(g => g.Amount) + held != need))
                        {
                            shareImpliesCover = false; // bag share + escrow must be the cost to the unit
                        }
                        if (held > need && shares)
                        {
                            surplusAlwaysRefused = false;
                        }
                    }
                }
            }
            Check(shareImpliesCover, "wherever the consumption accepts a ticket, bag + escrow cover the cost and pay it to the unit");
            Check(surplusAlwaysRefused, "an escrow bigger than the requirement is always refused by the consumption (so the click must not allow it)");
            Check(EscrowMath.Covers(wood10, Held(("wood", 12)), Bag(("wood", 0))) && !EscrowMath.BagShare(wood10, Held(("wood", 12)), Bag(("wood", 0)), out _), "the case Covers alone would wave through: escrow 12 for a cost of 10");
            Check(EscrowMath.BagShare(new[] { new Need("wood", 4), new Need("wood", 6) }, Held(("wood", 6)), Bag(("wood", 4)), out share) && Show(share) == "wood=4", "an item listed twice in the requirement is summed before the share is taken");
            Check(Show(EscrowMath.NextShortfall(new[] { new Need("wood", 4), new Need("wood", 6) }, Held(("wood", 6)), Bag(("wood", 4)))) == "wood=10", "an item listed twice is summed for the next placement too");
            Check(EscrowMath.Shortfall(new[] { new Need("wood", 0), new Need("stone", -3) }, Bag()).Count == 0, "zero and negative rows ask for nothing");
            Check(EscrowMath.BagShare(new[] { new Need("wood", 0), new Need("stone", -3) }, null, Bag(), out share) && share.Count == 0, "zero and negative rows take nothing from the bag");

            // The server's echo.
            CraftNeed Echo(string item, int amount) => new CraftNeed { Item = item, Amount = (ushort)amount };
            Check(!EscrowMath.TakenMatches(new[] { Echo("wood", 6), Echo("stone", 0) }, new[] { new Need("wood", 6) }), "a zero-amount line for an item that was never asked for: refuse");
            Check(EscrowMath.TakenMatches(new[] { Echo("wood", 6) }, new[] { new Need("wood", 6) }), "echo equals the request");
            Check(EscrowMath.TakenMatches(new[] { Echo("wood", 2), Echo("wood", 4) }, new[] { new Need("wood", 6) }), "an echo split over stacks sums");
            Check(!EscrowMath.TakenMatches(new[] { Echo("wood", 5) }, new[] { new Need("wood", 6) }), "the server took LESS: refuse (the client would create items from nothing)");
            Check(!EscrowMath.TakenMatches(new[] { Echo("wood", 7) }, new[] { new Need("wood", 6) }), "the server took MORE: refuse (the excess would be lost on commit)");
            Check(!EscrowMath.TakenMatches(new[] { Echo("wood", 6), Echo("stone", 1) }, new[] { new Need("wood", 6) }), "an item that was never asked for: refuse");
            Check(!EscrowMath.TakenMatches(new[] { Echo("wood", 6) }, new[] { new Need("wood", 6), new Need("nails", 4) }), "an item missing from the echo: refuse");
        }

        /// <summary>
        /// 0.15.1 / 1.13.1: which chest stacks crafting and building take (CraftRuleMath, one rule compiled into both halves), the server's
        /// rules and sources on the wire, and the chests a request names. The cases the owner reported (2026-12-13): bronze nails in a chest
        /// never counted (the crafter stamp), thistle counted by the menu and refused by the server (the cheat mark).
        /// </summary>
        private static void ChestRules()
        {
            Section("chest rules (crafter stamp, cheat mark, sources, hints)");
            // CraftRuleMath.Takes(stack, maxStack, quality, cheated, cheatedCounts, worldLevel, gameWorldLevel, customData)
            Check(CraftRuleMath.Takes(40, 100, 1, false, false, 0, 0, 0), "a clean stack of bronze nails counts (the crafter is not part of the rule any more)");
            Check(CraftRuleMath.Refusal(20, 50, 1, true, false, 0, 0, 0) == "cheated", "cheated thistle on a server that refuses cheated stacks: refused, and the log says why");
            Check(CraftRuleMath.Takes(20, 50, 1, true, true, 0, 0, 0), "cheated thistle on a server that takes cheated stacks (AliceLinkCraftCheated): counts");
            Check(CraftRuleMath.Takes(10, 10, 1, false, false, 0, 0, 0), "feast ingredients (cauldron food, crafter-stamped, max stack 10+): count");
            Check(CraftRuleMath.Refusal(1, 1, 1, false, false, 0, 0, 0) == "not stackable", "a sword (max stack 1) never counts");
            Check(CraftRuleMath.Refusal(3, 50, 2, false, false, 0, 0, 0) == "quality 2", "an upgraded stack never counts");
            Check(CraftRuleMath.Refusal(5, 50, 1, false, false, 0, 2, 0) == "world level 0", "a stack from a lower world level never counts");
            Check(CraftRuleMath.Refusal(5, 50, 1, false, false, 0, 0, 1) == "custom data", "a stack carrying custom data never counts");
            Check(CraftRuleMath.Refusal(0, 50, 1, false, false, 0, 0, 0) == "empty", "an empty stack never counts");

            Check(CraftRuleMath.PrivacyAllows(CraftRuleMath.PrivacyPublic, 5, 9), "a public chest is anyone's source");
            Check(CraftRuleMath.PrivacyAllows(CraftRuleMath.PrivacyPrivate, 9, 9) && !CraftRuleMath.PrivacyAllows(CraftRuleMath.PrivacyPrivate, 5, 9),
                "a private chest is its builder's only");
            Check(!CraftRuleMath.PrivacyAllows(CraftRuleMath.PrivacyPrivate, 0, 0), "player id 0 owns nothing");
            Check(!CraftRuleMath.PrivacyAllows(CraftRuleMath.PrivacyGroup, 9, 9), "a group chest is never a source (the server cannot tell the group)");

            Check((byte)ParamKey.CraftRules == 13 && (byte)ParamKey.CraftSources == 14 && (ushort)CraftRules.CheatedCounts == 1, "craft rule param keys and bits are stable");
            ParamBag bag = new ParamBag().SetU16(ParamKey.CraftRules, (ushort)CraftRules.CheatedCounts).SetHashes(ParamKey.CraftSources, new[] { 11, -22, 33 });
            LinkWriter bw = new LinkWriter();
            bag.Write(bw);
            ParamBag back = ParamBag.Read(new LinkReader(bw.ToArray()));
            HashSet<int>? sources = back.GetHashes(ParamKey.CraftSources);
            Check(((CraftRules)back.GetU16(ParamKey.CraftRules, 0) & CraftRules.CheatedCounts) != 0, "the cheated rule survives the wire");
            Check(sources != null && sources.Count == 3 && sources.Contains(-22), "the source list survives the wire, negative hashes included");
            Check(new ParamBag().GetHashes(ParamKey.CraftSources) == null && new ParamBag().GetU16(ParamKey.CraftRules, 0) == 0,
                "an older server sent neither: no source list (the client falls back to its size table) and cheated stacks do not count");
            Check(new ParamBag().SetBlob(ParamKey.CraftSources, new byte[] { 9, 0 }).GetHashes(ParamKey.CraftSources) == null, "a damaged source list reads as absent");

            // The chests a request names: optional, after the purpose byte.
            CraftReserveReq named = new CraftReserveReq { Station = new ZdoRef(3, 4), Purpose = CraftPurpose.Craft };
            named.Needs.Add(new CraftNeed { Item = "$item_thistle", Amount = 5 });
            for (int i = 0; i < CraftReserveReq.MaxHints; i++)
            {
                named.Hints.Add(new ZdoRef(1000 + i, (uint)i));
            }
            LinkWriter nw = new LinkWriter();
            named.Write(nw);
            CraftReserveReq namedBack = CraftReserveReq.Read(new LinkReader(nw.ToArray()));
            Check(namedBack.Hints.Count == 48 && namedBack.Hints[47].Equals(new ZdoRef(1047, 47)) && namedBack.Needs[0].Item == "$item_thistle", "48 named chests round-trip, in order");
            named.Hints.Add(new ZdoRef(1, 1));
            Check(Throws<ArgumentException>(() => named.Write(new LinkWriter())), "the writer refuses a 49th named chest");
            byte[] forgedHints = new LinkWriter().Ref(new ZdoRef(0, 0)).Count(1).Str("$item_wood", 96).U16(1).U8(0).U16(49).ToArray();
            Check(Throws<LinkFormatException>(() => CraftReserveReq.Read(new LinkReader(forgedHints))), "the reader refuses a forged count of 49 named chests");
            CraftReserveReq plain = new CraftReserveReq { Purpose = CraftPurpose.Build };
            plain.Needs.Add(new CraftNeed { Item = "$item_wood", Amount = 2 });
            LinkWriter pw = new LinkWriter();
            plain.Write(pw);
            byte[] plainBytes = pw.ToArray();
            Check(plainBytes.Length == 12 + 2 + (2 + 10) + 2 + 1 && CraftReserveReq.Read(new LinkReader(plainBytes)).Hints.Count == 0,
                "no named chests: the request is byte for byte what 0.15.0 sent (an older server reads it unchanged)");
            LinkReader oldServer = new LinkReader(nw.ToArray());
            oldServer.Ref();
            CraftNeed.ReadList(oldServer);
            oldServer.U8();
            Check(oldServer.Remaining == 2 + 48 * 12, "an older server stops after the purpose byte; the named chests are trailing bytes it never reads");
        }

        /// <summary>9L (0.15.1): Alice's own word lookup (Localization/AliceText.cs) - placeholders, the English fallback, and that the
        /// pure text classes still say exactly what they said in English.</summary>
        private static void Words()
        {
            Section("words (9L)");
            Check(AliceText.L("alice_cs_chosen", 3, 16) == "Chosen items  (3 of 16)", "$1 and $2 are filled in");
            Check(AliceText.L("alice_st_area_off", 2, "20") == "2 station(s) within 20 m switched off", "numbers and text both fill a placeholder");
            Check(AliceText.L("alice_no_such_key") == "alice_no_such_key", "an unknown key shows itself (the checker refuses one in the code)");
            Check(AliceText.L("alice_cs_reach", "$9") == "Reach:  $9", "a value holding a '$' is put in as it is, never read again");
            var german = new Dictionary<string, string>(AliceText.English) { ["alice_cs_saved"] = "Gespeichert" };
            german.Remove("alice_cs_title");
            AliceText.SetCurrent("German", german);
            bool switched = AliceText.L("alice_cs_saved") == "Gespeichert" && AliceText.Language == "German";
            bool fallback = AliceText.L("alice_cs_title") == "Chest settings";
            AliceText.SetCurrent("English", AliceText.English);
            Check(switched, "the current language's word is used");
            Check(fallback, "a key the language lacks falls back to English");
            Check(AliceText.L("alice_cs_saved") == "Saved", "back to English");
            // Wonderland's English lines, swapped as they arrive (the recipe's "English on the wire, matched back by template")
            Check(AliceText.FromWire("$piece_charcoalkiln: auto-supply OFF") == "$piece_charcoalkiln: auto-supply OFF", "English stays English, the $token inside kept for the game");
            Check(AliceText.FromWire("A message an admin wrote") == "A message an admin wrote", "an owner's own text is not a template: shown as sent");
            var de = new Dictionary<string, string>(AliceText.English)
            {
                ["alice_wire_supply_off"] = "$1: Auto-Versorgung AUS",
                ["alice_wire_cache_not_dropped"] = "Wonderland: $1 Stapel ($2 Gegenstände) nicht abgelegt",
            };
            AliceText.SetCurrent("German", de);
            string off = AliceText.FromWire("$piece_charcoalkiln: auto-supply OFF");
            string two = AliceText.FromWire("Wonderland: 3 cached stack(s) (41 items) could not be dropped here");
            AliceText.SetCurrent("English", AliceText.English);
            Check(off == "$piece_charcoalkiln: Auto-Versorgung AUS", "a toast with a $token value in German: " + off);
            Check(two == "Wonderland: 3 Stapel (41 Gegenstände) nicht abgelegt", "two values carried over: " + two);
            Check(AliceText.English.Count >= 190 && AliceText.English.Keys.All(k => k.StartsWith("alice_", StringComparison.Ordinal)), $"{AliceText.English.Count} keys, all alice_");
        }

        private static void Menus()
        {
            Section("menus (what the crafting list and the build menu show as makeable from chests)");
            Need[] wood10 = { new Need("wood", 10) };
            Need[] woodAndNails = { new Need("wood", 10), new Need("nails", 4) };
            Func<string, bool> stacks = _ => true;
            const int lines = 32;

            Check(MenuMath.Shows(wood10, Bag(("wood", 4)), Bag(("wood", 6)), stacks, lines), "need 10, bag 4, chests 6: shown as makeable");
            Check(MenuMath.Shows(wood10, Bag(), Bag(("wood", 10)), stacks, lines), "an empty bag and chests that hold it all: shown");
            Check(!MenuMath.Shows(wood10, Bag(("wood", 4)), Bag(("wood", 5)), stacks, lines), "need 10, bag 4, chests 5: one short, not shown");
            Check(!MenuMath.Shows(wood10, Bag(("wood", 10)), Bag(("wood", 99)), stacks, lines), "the bag pays alone: nothing for the chests to add (vanilla's own yes stands)");
            Check(!MenuMath.Shows(wood10, Bag(("wood", 4)), Bag(), stacks, lines), "no chests: not shown");
            Check(MenuMath.Shows(woodAndNails, Bag(("wood", 10)), Bag(("nails", 4)), stacks, lines), "only the missing item has to be in the chests");
            Check(!MenuMath.Shows(woodAndNails, Bag(("wood", 4)), Bag(("wood", 6)), stacks, lines), "one missing item covered, the other not: not shown");
            Check(MenuMath.Shows(woodAndNails, Bag(("wood", 4), ("nails", 1)), Bag(("wood", 6), ("nails", 3)), stacks, lines), "both missing items covered to the unit: shown");
            Check(!MenuMath.Shows(woodAndNails, Bag(("wood", 4), ("nails", 1)), Bag(("wood", 6), ("nails", 2)), stacks, lines), "the second item one short: not shown");
            Check(!MenuMath.Shows(new[] { new Need("wood", 10), new Need("sword", 1) }, Bag(("wood", 10)), Bag(("sword", 5)), n => n != "sword", lines),
                "a missing item that does not stack is never taken from a chest: not shown, whatever the chests hold");
            Check(MenuMath.Shows(new[] { new Need("wood", 10), new Need("sword", 1) }, Bag(("sword", 1)), Bag(("wood", 10)), n => n != "sword", lines),
                "an unstackable item the BAG already holds does not stand in the way");
            Check(MenuMath.Shows(new[] { new Need("wood", 3), new Need("wood", 4) }, Bag(("wood", 5)), Bag(("wood", 2)), stacks, lines)
                && !MenuMath.Shows(new[] { new Need("wood", 3), new Need("wood", 4) }, Bag(("wood", 5)), Bag(("wood", 1)), stacks, lines), "an item listed twice is summed first");
            Check(!MenuMath.Shows(new Need[0], Bag(), Bag(("wood", 9)), stacks, lines) && !MenuMath.Shows(new[] { new Need("wood", 0), new Need("stone", -3) }, Bag(), Bag(("wood", 9)), stacks, lines),
                "no requirement, or only zero and negative rows: nothing to show");

            // The reservation's limits are the menu's limits: it must not promise what Escrow.Reserve would refuse to ask for.
            Need[] three = { new Need("a", 1), new Need("b", 1), new Need("c", 1) };
            Check(MenuMath.Shows(three, Bag(), Bag(("a", 1), ("b", 1), ("c", 1)), stacks, 3) && !MenuMath.Shows(three, Bag(), Bag(("a", 1), ("b", 1), ("c", 1)), stacks, 2),
                "more missing items than a reservation has lines: not shown");
            Check(MenuMath.Shows(three, Bag(("a", 1)), Bag(("b", 1), ("c", 1)), stacks, 2), "the line limit counts MISSING items, not requirement rows");
            Check(MenuMath.Shows(new[] { new Need("wood", MenuMath.MaxAmount) }, Bag(), Bag(("wood", MenuMath.MaxAmount)), stacks, lines)
                && !MenuMath.Shows(new[] { new Need("wood", MenuMath.MaxAmount + 1) }, Bag(), Bag(("wood", MenuMath.MaxAmount + 1)), stacks, lines),
                "a missing amount above 65535 cannot be asked for on the wire: not shown");
            Check(MenuMath.Shows(new[] { new Need("wood", MenuMath.MaxAmount + 5) }, Bag(("wood", 5)), Bag(("wood", MenuMath.MaxAmount)), stacks, lines), "the amount limit is on what is MISSING, not on the cost");

            // Over every state of one item: shown exactly when the bag is short and bag + chests reach the cost. And whatever is shown is
            // something a granted reservation pays to the unit - reserving the shortfall makes the consumption's own rule (BagShare) accept.
            bool exact = true;
            bool payable = true;
            int cases = 0;
            for (int need = 1; need <= 12; need++)
            {
                for (int inBag = 0; inBag <= 14; inBag++)
                {
                    for (int inChests = 0; inChests <= 14; inChests++)
                    {
                        Need[] req = { new Need("x", need) };
                        bool shown = MenuMath.Shows(req, Bag(("x", inBag)), Bag(("x", inChests)), stacks, lines);
                        exact &= shown == (inBag < need && inBag + inChests >= need);
                        if (shown)
                        {
                            List<Need> lack = EscrowMath.Shortfall(req, Bag(("x", inBag)));
                            Dictionary<string, int> reserved = EscrowMath.Total(lack);
                            payable &= reserved["x"] <= inChests
                                && EscrowMath.BagShare(req, reserved, Bag(("x", inBag)), out List<Need> fromBag)
                                && fromBag.Sum(n => n.Amount) + reserved["x"] == need;
                        }
                        cases++;
                    }
                }
            }
            Check(exact, $"one item over {cases} states: shown exactly when the bag is short and bag + chests reach the cost");
            Check(payable, "whatever is shown, reserving its shortfall fits the chests and pays the cost to the unit");

            // Two items: shown exactly when at least one is short and every short one is covered.
            bool exactTwo = true;
            cases = 0;
            for (int bagX = 0; bagX <= 5; bagX++)
            {
                for (int bagY = 0; bagY <= 4; bagY++)
                {
                    for (int chestX = 0; chestX <= 5; chestX++)
                    {
                        for (int chestY = 0; chestY <= 4; chestY++)
                        {
                            Need[] req = { new Need("x", 4), new Need("y", 3) };
                            bool shortX = bagX < 4, shortY = bagY < 3;
                            bool expected = (shortX || shortY) && (!shortX || bagX + chestX >= 4) && (!shortY || bagY + chestY >= 3);
                            exactTwo &= MenuMath.Shows(req, Bag(("x", bagX), ("y", bagY)), Bag(("x", chestX), ("y", chestY)), stacks, lines) == expected;
                            cases++;
                        }
                    }
                }
            }
            Check(exactTwo, $"two items over {cases} states: shown exactly when something is short and every short item is covered");

            // The scope that keeps the chests' answer to drawing: open only between Enter and Exit, and only in the frame it was opened in.
            MenuScope scope = new MenuScope();
            Check(!scope.Open(0) && !scope.Open(7), "a scope starts closed");
            scope.Enter(7);
            Check(scope.Open(7), "open after Enter, in that frame");
            Check(!scope.Open(8) && !scope.Open(6), "not open in any other frame");
            scope.Exit();
            Check(!scope.Open(7), "closed after Exit");
            scope.Enter(9);
            scope.Enter(9);
            scope.Exit();
            Check(scope.Open(9), "nested: still open after the inner Exit");
            scope.Exit();
            Check(!scope.Open(9), "nested: closed after the outer Exit");
            scope.Exit();
            scope.Exit();
            scope.Enter(10);
            Check(scope.Open(10), "an Exit with nothing open is harmless: the next Enter still opens");
            scope.Exit();
            Check(!scope.Open(10), "and its Exit still closes (no debt carried)");
            MenuScope leaked = new MenuScope();
            leaked.Enter(20); // never exited
            Check(!leaked.Open(21), "a scope left open is not open in the next frame");
            leaked.Enter(21);
            leaked.Exit();
            Check(!leaked.Open(21), "and the next frame's Enter starts from nothing: one Exit closes it");
        }

        private static void Pacing()
        {
            Section("retry pacing and the save after a chest craft");

            // After a refusal: what cannot change in a moment is not re-asked every second and a half.
            Check(RetryPolicy.AfterFailure(Status.Denied) == RetryPolicy.Long && RetryPolicy.AfterFailure(Status.Disabled) == RetryPolicy.Long
                && RetryPolicy.AfterFailure(Status.OutOfRange) == RetryPolicy.Long && RetryPolicy.AfterFailure(Status.NotFound) == RetryPolicy.Long
                && RetryPolicy.AfterFailure(Status.BadRequest) == RetryPolicy.Long, "not allowed / switched off / too far / unknown: wait long");
            Check(RetryPolicy.AfterFailure(Status.Insufficient) == RetryPolicy.Short, "not enough in the chests: wait a little");
            Check(RetryPolicy.AfterFailure(Status.Busy) == RetryPolicy.Quick && RetryPolicy.AfterFailure(Status.RateLimited) == RetryPolicy.Quick
                && RetryPolicy.AfterFailure(Status.Stale) == RetryPolicy.Quick && RetryPolicy.AfterFailure((Status)255) == RetryPolicy.Quick, "a chest is open / slow down / a timeout: try again soon");
            bool everyStatusWaits = true;
            foreach (Status s in Enum.GetValues(typeof(Status)))
            {
                everyStatusWaits &= RetryPolicy.AfterFailure(s) >= RetryPolicy.Quick;
            }
            Check(everyStatusWaits, "no status ever means 'ask again immediately'");

            // The save after a craft that used chest materials: settles, shares, and is never too frequent.
            SaveSchedule save = new SaveSchedule(3f, 20f);
            Check(!save.Pending && !save.Due(1000f), "nothing requested: nothing due");
            save.Request(100f);
            Check(save.Pending && !save.Due(102.9f) && save.Due(103f), "a craft at t=100 is saved at t=103, not before");
            save.Request(102f);
            Check(save.Due(103f) && !save.Due(102.9f), "a second craft before it fires shares the same save and does not push it later");
            save.Done(103f);
            Check(!save.Pending && !save.Due(500f), "after the save nothing is pending");
            save.Request(105f);
            Check(save.Pending && !save.Due(122.9f) && save.Due(123f), "a craft two seconds after a save waits for the minimum gap: next save at 103 + 20");
            save.Done(123f);
            save.Request(300f);
            Check(save.Due(303f) && !save.Due(302.9f), "long after the last save the normal settle time applies again");
            // Whatever the order of requests, a save is never due before the settle time after the FIRST unsaved craft, and never sooner than the gap after the last save.
            SaveSchedule sweep = new SaveSchedule(3f, 20f);
            bool boundsHold = true;
            float last = -1e9f;
            float t = 0f;
            for (int i = 0; i < 2000; i++)
            {
                t += 0.37f;
                if (i % 5 != 4)
                {
                    float firstRequest = t;
                    bool wasPending = sweep.Pending;
                    sweep.Request(t);
                    if (!wasPending && sweep.Due(Math.Max(firstRequest + 3f, last + 20f) - 0.001f))
                    {
                        boundsHold = false;
                    }
                }
                if (sweep.Due(t))
                {
                    boundsHold &= t - last >= 20f - 0.001f;
                    sweep.Done(t);
                    last = t;
                }
            }
            Check(boundsHold, "2,000 random-timed crafts: saves are never closer together than the minimum gap");
        }

        private static void Negotiation()
        {
            Section("version negotiation");
            Check(LinkProtocol.Negotiate(1, 1, 1, 1) == 1, "same version");
            Check(LinkProtocol.Negotiate(1, 3, 2, 5) == 3, "picks the highest common");
            Check(LinkProtocol.Negotiate(1, 1, 2, 2) == 0, "no overlap is 0");
            Check(LinkProtocol.Negotiate(2, 2, 1, 1) == 0, "no overlap the other way is 0");
            Check(LinkProtocol.Negotiate(0, 0, 0, 0) == 0, "version 0 is never a valid result");
        }

        /// <summary>Every strict prefix of every message must end in a LinkFormatException - never another exception type, never a hang.</summary>
        private static void Truncation()
        {
            Section("truncation");
            WelcomeMsg welcome = new WelcomeMsg { Proto = 1, Features = Feature.Production | Feature.ContainerRows | Feature.ReliableOpen };
            welcome.Params.SetF32(ParamKey.StationRange, 12f).SetSpecs(new List<ContainerSpec> { new ContainerSpec("piece_chest", 5, 4) });

            StationStatus st = new StationStatus { Id = new ZdoRef(1, 2), Prefab = "smelter", Kind = StationKind.Smelter, Flags = StationFlags.All, X = 1, Y = 2, Z = 3 };

            var parsers = new List<(string name, byte[] full, Action<byte[]> parse)>
            {
                ("advertise", LinkEnvelope.EncodeAdvertise(new AdvertiseMsg { ServerVersion = "0.12.0", Nonce = 5 }), b => AdvertiseMsg.Read(LinkEnvelope.Open(b, out _))),
                ("hello", LinkEnvelope.EncodeHello(new HelloMsg { ClientVersion = "0.1.0", Features = Feature.Production, Nonce = 5 }), b => HelloMsg.Read(LinkEnvelope.Open(b, out _))),
                ("welcome", LinkEnvelope.EncodeWelcome(welcome), b => WelcomeMsg.Read(LinkEnvelope.Open(b, out _))),
                ("craft ticket", LinkEnvelope.EncodeReply(1, Status.Ok, w => new CraftReserveReply { Id = 9, ExpiresSeconds = 20, Taken = new List<CraftNeed> { new CraftNeed { Item = "$item_wood", Amount = 3 } } }.Write(w)), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    CraftReserveReply.Read(r);
                }),
                ("stations", LinkEnvelope.EncodeReply(1, Status.Ok, w => StationStatus.WriteList(w, new List<StationStatus> { st })), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    StationStatus.ReadList(r);
                }),
                ("release offer push", LinkEnvelope.EncodePush(PushEvent.ReleaseOffer, w => ReleaseOfferEntry.WriteList(w, new List<ReleaseOfferEntry> { new ReleaseOfferEntry { OfferId = 1, Id = new ZdoRef(2, 3) }, new ReleaseOfferEntry { OfferId = 2, Id = new ZdoRef(4, 5) } })), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U8();
                    ReleaseOfferEntry.ReadList(r);
                }),
                ("release answer", LinkEnvelope.EncodeRequest(1, Op.ReleaseAnswer, w => ReleaseAnswerEntry.WriteList(w, new List<ReleaseAnswerEntry> { new ReleaseAnswerEntry { OfferId = 1, Id = new ZdoRef(2, 3), Released = true, OwnerRevision = 4, DataRevision = 5 }, new ReleaseAnswerEntry { OfferId = 2, Id = new ZdoRef(6, 7), Reason = ReleaseReason.Gone } })), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    ReleaseAnswerEntry.ReadList(r);
                }),
                ("vacuum nudge", LinkEnvelope.EncodeRequest(1, Op.VacuumNudge, w => new VacuumNudgeReq { Ids = new List<ZdoRef> { new ZdoRef(1, 2), new ZdoRef(3, 4) } }.Write(w)), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    VacuumNudgeReq.Read(r);
                }),
                ("container prefs view", LinkEnvelope.EncodeReply(1, Status.Ok, w => new ContainerPrefsView { CanEdit = true, Prefs = new ContainerPrefsMsg { Mode = VacuumMode.Filter, Radius = 5f, Filter = new List<string> { "$item_wood", "$item_stone" } } }.Write(w)), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    ContainerPrefsView.Read(r);
                }),
                ("set container prefs", LinkEnvelope.EncodeRequest(1, Op.SetContainerPrefs, w => new SetContainerPrefsReq { Id = new ZdoRef(1, 2), Mask = PrefsField.All, Prefs = SamplePrefs() }.Write(w)), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    SetContainerPrefsReq.Read(r);
                }),
                ("vacuum moved push", LinkEnvelope.EncodePush(PushEvent.VacuumMoved, w => VacuumMovedEntry.WriteList(w, new List<VacuumMovedEntry> { new VacuumMovedEntry { Item = "$item_wood", Amount = 5, ChestPrefab = 77, DistanceMetres = 4 }, new VacuumMovedEntry { Item = "$item_stone", Amount = 9, ChestPrefab = -3, DistanceMetres = 12 } })), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U8();
                    VacuumMovedEntry.ReadList(r);
                }),
                ("container prefs changed push", LinkEnvelope.EncodePush(PushEvent.ContainerPrefsChanged, w => new ContainerPrefsChangedMsg { Id = new ZdoRef(1, 2), Prefs = SamplePrefs() }.Write(w)), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U8();
                    ContainerPrefsChangedMsg.Read(r);
                }),
                ("report stats", LinkEnvelope.EncodeRequest(1, Op.ReportStats, w => SampleReport().Write(w)), b =>
                {
                    LinkReader r = LinkEnvelope.Open(b, out _);
                    r.U32();
                    r.U8();
                    ReportStatsReq.Read(r);
                }),
            };

            foreach ((string name, byte[] full, Action<byte[]> parse) in parsers)
            {
                bool allClean = true;
                for (int len = 0; len < full.Length; len++)
                {
                    byte[] prefix = full.Take(len).ToArray();
                    try
                    {
                        parse(prefix);
                        allClean = false; // a strict prefix must not parse successfully
                    }
                    catch (LinkFormatException)
                    {
                    }
                    catch (Exception ex)
                    {
                        allClean = false;
                        Console.WriteLine("  " + name + " prefix " + len + " threw " + ex.GetType().Name);
                    }
                }
                Check(allClean, name + ": every strict prefix is a clean LinkFormatException");
                try
                {
                    parse(full);
                    Check(true, name + ": the whole message parses");
                }
                catch (Exception ex)
                {
                    Check(false, name + ": the whole message parses (" + ex.GetType().Name + ")");
                }
            }
        }

        private static void Fuzz()
        {
            Section("fuzz (hostile input)");
            Random rng = new Random(12345);
            int unexpected = 0;
            for (int i = 0; i < 20000; i++)
            {
                byte[] junk = new byte[rng.Next(0, 80)];
                rng.NextBytes(junk);
                if (junk.Length > 2 && rng.Next(3) != 0)
                {
                    junk[0] = LinkProtocol.Magic; // get past the magic check often enough to reach the readers
                }
                try
                {
                    LinkReader r = LinkEnvelope.Open(junk, out MsgKind kind);
                    switch (kind)
                    {
                        case MsgKind.Advertise: AdvertiseMsg.Read(r); break;
                        case MsgKind.Hello: HelloMsg.Read(r); break;
                        case MsgKind.Welcome: WelcomeMsg.Read(r); break;
                        case MsgKind.Reply:
                            r.U32();
                            r.U8();
                            switch (rng.Next(4))
                            {
                                case 0: StationStatus.ReadList(r); break;
                                case 1: ContainerPrefsView.Read(r); break;
                                case 2: CraftReserveReply.Read(r); break;
                                default: ContainerPrefsMsg.Read(r); break;
                            }
                            break;
                        case MsgKind.Request:
                            r.U32();
                            switch ((Op)r.U8())
                            {
                                case Op.QueryStations: QueryStationsReq.Read(r); break;
                                case Op.SetStationPrefs: SetStationPrefsReq.Read(r); break;
                                case Op.SetStationsInArea: SetStationsInAreaReq.Read(r); break;
                                case Op.OpenContainer: OpenContainerReq.Read(r); break;
                                case Op.CraftReserve: CraftReserveReq.Read(r); break;
                                case Op.CraftCommit: CraftTicketReq.Read(r); break;
                                case Op.CraftCancel: CraftTicketReq.Read(r); break;
                                case Op.ReleaseAnswer: ReleaseAnswerEntry.ReadList(r); break;
                                case Op.VacuumNudge: VacuumNudgeReq.Read(r); break;
                                case Op.QueryContainerPrefs: QueryContainerPrefsReq.Read(r); break;
                                case Op.SetContainerPrefs: SetContainerPrefsReq.Read(r); break;
                                case Op.ReportStats: ReportStatsReq.Read(r); break;
                            }
                            break;
                        case MsgKind.Push:
                            switch ((PushEvent)r.U8())
                            {
                                case PushEvent.Config: ParamBag.Read(r); break;
                                case PushEvent.StationChanged: StationStatus.Read(r); break;
                                case PushEvent.ReleaseOffer: ReleaseOfferEntry.ReadList(r); break;
                                case PushEvent.VacuumMoved: VacuumMovedEntry.ReadList(r); break;
                                case PushEvent.ContainerPrefsChanged: ContainerPrefsChangedMsg.Read(r); break;
                            }
                            break;
                    }
                }
                catch (LinkFormatException)
                {
                }
                catch (Exception ex)
                {
                    unexpected++;
                    if (unexpected <= 3)
                    {
                        Console.WriteLine("  unexpected " + ex.GetType().Name + ": " + ex.Message + " for " + Hex(junk));
                    }
                }
            }
            Check(unexpected == 0, "20,000 random messages: only LinkFormatException ever escapes (" + unexpected + " other)");
        }

        private static void ForwardCompatibility()
        {
            Section("forward compatibility");
            // A newer peer appends a field to Hello. An older reader must still read the fields it knows.
            byte[] hello = new LinkWriter().U8(LinkProtocol.Magic).U8((byte)MsgKind.Hello)
                .U16(1).U16(1).Str("9.9.9").U32((uint)Feature.Production).U32(77).U32(0xFFFFFFFF).Str("a newer field").ToArray();
            HelloMsg m = HelloMsg.Read(LinkEnvelope.Open(hello, out _));
            Check(m.ClientVersion == "9.9.9" && m.Nonce == 77, "trailing fields from a newer peer are ignored");

            // An unknown feature bit survives the cast and the mask.
            Feature newer = (Feature)(1u << 31) | Feature.Production;
            Check((newer & Feature.Production) != 0 && (Feature.Production & newer) == Feature.Production, "an unknown feature bit does not disturb the known ones");

            // An unknown op number is representable and simply not matched by a handler.
            Check(!Enum.IsDefined(typeof(Op), (byte)200), "an unknown op is detectable");
        }
    }
}
