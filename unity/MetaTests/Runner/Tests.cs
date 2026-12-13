using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GG.Meta;

// Minimal test runner (no packages): every static method named T_* is a test.
static class Program
{
    static int Main(string[] a)
    {
        if (a.Length > 0) { foreach (var p in new[]{0,1,2,3}) foreach (var l in new[]{10,20}) Console.WriteLine(Diag.Run(p,l)); return 0; }
        int pass = 0, fail = 0;
        foreach (var m in typeof(Program).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name.StartsWith("T_")).OrderBy(m => m.Name))
        {
            try { m.Invoke(null, null); pass++; Console.WriteLine("PASS " + m.Name); }
            catch (TargetInvocationException e) { fail++; Console.WriteLine("FAIL " + m.Name + ": " + e.InnerException.Message); }
        }
        Console.WriteLine($"\n{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }

    static void Assert(bool ok, string what) { if (!ok) throw new Exception(what); }
    static string TempDir() { var d = Path.Combine(Path.GetTempPath(), "ggmeta_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    // ---------- helpers ----------
    static BattleReport RandomReport(ref Rng r, CastleState s)
    {
        bool won = r.Chance(0.8);
        return new BattleReport
        {
            Won = won,
            DefendersKilled = s.Troops * r.Range(5, won ? 25 : 45) / 100,
            DefendersWounded = s.Troops * r.Range(5, 20) / 100,
            WallDamagePct = r.Range(0, won ? 12 : 30),
        };
    }

    static int PickRandomAffordable(Campaign c, ref Rng r)
    {
        var ch = c.PendingChoices();
        var ok = Enumerable.Range(0, ch.Length).Where(i => ch[i].Affordable(c.Castle)).ToList();
        return ok[r.Range(0, ok.Count)];
    }

    static void CheckRanges(CastleState s)
    {
        Assert(s.Population >= 0 && s.Troops >= 0 && s.Wounded >= 0 && s.Food >= 0 && s.Gold >= 0, "negative stat");
        Assert(s.Morale is >= 0 and <= 100 && s.Unrest is >= 0 and <= 100 && s.Wall is >= 0 and <= 100, "stat out of 0..100");
        Assert(s.Next.GateHpMul > 0 && s.Next.HornCavalryMul > 0 && s.Next.ArcherAmmoMul > 0, "battle multiplier <= 0");
    }

    // ---------- threats ----------
    static void T_Threat_NoneDuringGrace()
    {
        for (ulong seed = 1; seed <= 500; seed++)
        {
            var c = new Campaign(SaveData.NewGame(seed));
            for (int b = 0; b < ThreatSystem.GraceBattles; b++)
            {
                c.EndBattle(new BattleReport { Won = true });
                if (c.Castle.BattlesWon < ThreatSystem.GraceBattles) Assert(!c.Data.Pending.Active, "threat during grace");
            }
        }
    }

    static void T_Threat_EveryChoiceSetHasAFreeOption()
    {
        var r = new Rng(7);
        for (int i = 0; i < 2000; i++)
        {
            var s = new CastleState { Gold = 0, Food = r.Range(0, 400), Morale = r.Range(0, 101), Unrest = r.Range(0, 101), Wounded = r.Range(0, 200) };
            s.Mit = new Mitigation { Infirmary = r.Range(0, 4), Cistern = r.Range(0, 4), Masonry = r.Range(0, 4), Granary = r.Range(0, 4), Watch = r.Range(0, 4) };
            foreach (var k in ThreatCatalog.All)
                for (int sev = 1; sev <= 3; sev++)
                {
                    var ch = ThreatCatalog.Choices(k, sev, s);
                    Assert(ch.Length == 3, k + " should have 3 choices");
                    Assert(ch.Any(c => c.Effect.Gold >= 0 && c.Effect.Food >= 0), k + " has no free option");
                    Assert(ch.All(c => c.SuccessChance > 0.05 && c.SuccessChance <= 1.0), k + " gamble odds out of range");
                }
        }
    }

    static Dictionary<string, double> soakStats = new Dictionary<string, double>();

    static void T_Threat_Soak1000Campaigns()
    {
        int threats = 0, intermissions = 0, maxQuiet = 0, lowTroopRuns = 0;
        var kinds = new Dictionary<ThreatKind, int>();
        for (ulong seed = 1; seed <= 1000; seed++)
        {
            var c = new Campaign(SaveData.NewGame(seed));
            var r = new Rng(seed * 31);
            ThreatKind prev = ThreatKind.None; int quiet = 0;
            int battles = 0;
            while (c.Castle.BattlesWon < 30 && battles < 80)
            {
                battles++;
                int wonBefore = c.Castle.BattlesWon;
                c.EndBattle(RandomReport(ref r, c.Castle));
                CheckRanges(c.Castle);
                bool won = c.Castle.BattlesWon > wonBefore;
                if (won && c.Castle.BattlesWon >= ThreatSystem.GraceBattles)
                {
                    intermissions++;
                    if (c.Data.Pending.Active)
                    {
                        threats++;
                        var k = c.Data.Pending.Kind;
                        Assert(k != prev, "same threat twice in a row");
                        kinds[k] = kinds.TryGetValue(k, out var n) ? n + 1 : 1;
                        prev = k; quiet = 0;
                        Assert(c.PendingChoices().Any(x => x.Affordable(c.Castle)), "no affordable choice");
                        c.ResolvePending(PickRandomAffordable(c, ref r));
                        CheckRanges(c.Castle);
                    }
                    else { quiet++; maxQuiet = Math.Max(maxQuiet, quiet); }
                }
            }
            if (c.Castle.Troops < 60) lowTroopRuns++;
        }
        Assert(maxQuiet <= ThreatSystem.MaxQuiet, "quiet streak " + maxQuiet + " > " + ThreatSystem.MaxQuiet);
        Assert(kinds.Count == 5, "not every threat kind appeared");
        double rate = (double)threats / intermissions;
        Assert(rate > 0.35 && rate < 0.75, "threat rate " + rate);
        soakStats["rate"] = rate; soakStats["maxQuiet"] = maxQuiet; soakStats["lowTroop"] = lowTroopRuns / 10.0;
        Console.WriteLine($"     threats per won intermission {rate:F2}, longest quiet run {maxQuiet}, runs ending <60 troops {lowTroopRuns / 10.0:F1}%");
        Console.WriteLine("     mix: " + string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{ThreatCatalog.Name(k.Key)} {100.0 * k.Value / threats:F0}%")));
    }

    static string RunScripted(ulong seed, bool restartEveryStep)
    {
        var dir = TempDir();
        var store = new SaveStore(dir);
        var c = new Campaign(SaveData.NewGame(seed));
        var r = new Rng(seed + 99);
        for (int i = 0; i < 25; i++)
        {
            c.EndBattle(RandomReport(ref r, c.Castle));
            if (restartEveryStep) { store.Save(c.Data); store = new SaveStore(dir); c = new Campaign(store.Load()); }
            if (c.Data.Pending.Active)
            {
                c.ResolvePending(PickRandomAffordable(c, ref r));
                if (restartEveryStep) { store.Save(c.Data); store = new SaveStore(dir); c = new Campaign(store.Load()); }
            }
        }
        Directory.Delete(dir, true);
        var d = c.Data; d.SavedAtUnix = 0; d.Stats.Saves = 0;
        return d.ToText();
    }

    static void T_Threat_DeterministicAndRestartSafe()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            string a = RunScripted(seed, false), b = RunScripted(seed, false), c = RunScripted(seed, true);
            Assert(a == b, "same seed gave different campaigns");
            Assert(a == c, "save+restart after every step changed the campaign (seed " + seed + ")");
        }
    }

    static void T_Threat_ReloadCannotRerollGamble()
    {
        int checkedGambles = 0;
        for (ulong seed = 1; seed <= 300 && checkedGambles < 30; seed++)
        {
            var c = new Campaign(SaveData.NewGame(seed));
            for (int i = 0; i < 12 && !c.Data.Pending.Active; i++) c.EndBattle(new BattleReport { Won = true });
            if (!c.Data.Pending.Active) continue;
            var ch = c.PendingChoices();
            int g = Array.FindIndex(ch, x => x.SuccessChance < 1 && x.Affordable(c.Castle));
            if (g < 0) continue;
            string before = c.Data.ToText();
            var first = c.ResolvePending(g);
            for (int k = 0; k < 5; k++)
            {
                var again = new Campaign(SaveData.FromText(before)).ResolvePending(g);
                Assert(again == first, "reloading the save rerolled a gamble");
            }
            checkedGambles++;
        }
        Assert(checkedGambles >= 10, "too few gambles exercised: " + checkedGambles);
    }

    static void T_Threat_BuildingsLowerSeverity()
    {
        double avg0 = 0, avg3 = 0; var r = new Rng(5);
        for (int i = 0; i < 4000; i++)
        {
            var s = new CastleState { Chapter = 4 };
            avg0 += ThreatSystem.Severity(ThreatKind.Fire, s, ref r);
            s.Mit.Cistern = 3;
            avg3 += ThreatSystem.Severity(ThreatKind.Fire, s, ref r);
        }
        Assert(avg3 < avg0 - 1000, $"cistern barely helps: {avg0 / 4000:F2} vs {avg3 / 4000:F2}");
        Console.WriteLine($"     fire severity in chapter 4: no cistern {avg0 / 4000:F2}, cistern lv3 {avg3 / 4000:F2}");
    }

    static void T_Threat_EffectsReachTheBattle()
    {
        var s = new CastleState();
        ThreatSystem.Apply(s, ThreatCatalog.Choices(ThreatKind.Famine, 2, s)[2].Effect);
        var c = new Campaign(new SaveData { Castle = s, Rng = new Rng(1) });
        Assert(Math.Abs(c.GetBattleSetup().HornCavalryMul - 0.6f) < 1e-4, "slaughtered horses not passed to battle");
        c.EndBattle(new BattleReport { Won = true });
        Assert(c.Castle.Next.HornCavalryMul == 1f, "one-shot modifier not cleared after the battle");
    }

    static void T_Threat_ChoicesMatter()
    {
        Diag.Run(0, 10); int none = Diag.LastMedian;
        Diag.Run(2, 10); int neglect = Diag.LastMedian;
        Diag.Run(3, 10); int invest = Diag.LastMedian;
        Console.WriteLine($"     median troops after 30 wins: threats off {none}, never pay/build {neglect}, build+pay {invest}");
        Assert(invest >= none * 0.9, "even good play is crushed by threats");
        Assert(neglect <= none * 0.8, "ignoring threats costs too little; choices don't matter");
    }

    // ---------- save ----------
    static SaveData Sample(int gold)
    {
        var d = SaveData.NewGame(42);
        d.Castle.Gold = gold; d.Castle.Chapter = 3; d.Castle.Mit.Watch = 2;
        d.Castle.Conditions.Add(new Condition { Kind = ThreatKind.Plague, Severity = 2, BattlesLeft = 3 });
        d.Castle.Next.GateHpMul = 0.6f;
        d.Pending = new PendingThreat { Kind = ThreatKind.Revolt, Severity = 3, OutcomeSeed = ulong.MaxValue - 5 };
        d.Owned.Add(Catalog.FullCampaign); d.Banner = "lion=\\gold\nline"; d.PendingPurchase = Catalog.BannerPack;
        return d;
    }

    static void T_Save_RoundTripKeepsEverything()
    {
        var d = Sample(777);
        var e = SaveData.FromText(d.ToText());
        Assert(e.ToText() == d.ToText(), "round trip changed the save");
        Assert(e.Banner == d.Banner && e.Pending.OutcomeSeed == d.Pending.OutcomeSeed && e.Castle.Conditions.Count == 1, "field lost");
    }

    class FaultOps : IFileOps
    {
        readonly RealFileOps real = new RealFileOps();
        public int Budget = int.MaxValue;   // operations allowed before the "power cut"
        public bool TearWrites = true;
        void Tick() { if (Budget-- <= 0) throw new IOException("power cut"); }
        public bool Exists(string p) => real.Exists(p);
        public byte[] Read(string p) => real.Read(p);
        public void WriteDurable(string p, byte[] b)
        {
            if (Budget <= 0 && TearWrites) { File.WriteAllBytes(p, b.Take(b.Length / 2).ToArray()); }
            Tick(); real.WriteDurable(p, b);
        }
        public void Copy(string s, string d) { Tick(); real.Copy(s, d); }
        public void Delete(string p) { Tick(); real.Delete(p); }
        public void Move(string s, string d) { Tick(); real.Move(s, d); }
    }

    static void T_Save_PowerCutAtEveryStepNeverLosesTheGame()
    {
        int cases = 0;
        for (int history = 0; history <= 3; history++)          // how many saves existed before
            for (int cut = 0; cut <= 6; cut++)                    // which file operation dies
            {
                var dir = TempDir();
                var ops = new FaultOps();
                var st = new SaveStore(dir, ops);
                st.Load();
                for (int h = 1; h <= history; h++) Assert(st.Save(Sample(100 * h)), "setup save failed");
                ops.Budget = cut;
                bool ok = st.Save(Sample(999));
                var after = new SaveStore(dir);   // the "restart": fresh process, real file system
                var d = after.Load();
                int expectOld = 100 * history;
                if (history == 0 && !ok)
                    Assert(d.Castle.Gold == 999 || after.LastLoad == LoadSource.NewGame || after.LastLoad == LoadSource.ResetAfterCorruption, "first save cut");
                else
                    Assert(d.Castle.Gold == 999 || d.Castle.Gold == expectOld, $"history {history} cut {cut}: got gold {d.Castle.Gold} from {after.LastLoad}");
                if (ok) Assert(d.Castle.Gold == 999, "successful save not loaded");
                Assert(after.Save(Sample(1234)) && new SaveStore(dir).Load().Castle.Gold == 1234, "cannot keep saving after recovery");
                Directory.Delete(dir, true);
                cases++;
            }
        Console.WriteLine($"     {cases} power-cut cases (0-3 earlier saves x cut at each of 7 file steps)");
    }

    static void T_Save_CorruptMainFallsBackToBackup()
    {
        var dir = TempDir(); var st = new SaveStore(dir); st.Load();
        st.Save(Sample(1)); st.Save(Sample(2)); st.Save(Sample(3));
        var main = Path.Combine(dir, "save.dat");
        var bytes = File.ReadAllBytes(main); bytes[bytes.Length - 3] ^= 0x5A; File.WriteAllBytes(main, bytes);
        var s2 = new SaveStore(dir); var d = s2.Load();
        Assert(s2.LastLoad == LoadSource.Backup1 && d.Castle.Gold == 2, "did not fall back to backup 1: " + s2.LastLoad);
        foreach (var f in new[] { "save.dat", "save.bak1", "save.bak2" }) File.WriteAllText(Path.Combine(dir, f), "garbage");
        var s3 = new SaveStore(dir); s3.Load();
        Assert(s3.LastLoad == LoadSource.ResetAfterCorruption && File.Exists(Path.Combine(dir, "save.corrupt")), "corruption not quarantined");
        Directory.Delete(dir, true);
    }

    static void T_Save_NewerVersionIsNeverOverwritten()
    {
        var dir = TempDir(); var st = new SaveStore(dir); st.Load(); st.Save(Sample(5));
        var main = Path.Combine(dir, "save.dat");
        string text = File.ReadAllText(main);
        string body = text.Substring(text.IndexOf('\n') + 1).Replace("version=1\n", "version=9\n");
        File.WriteAllText(main, "GGSAVE 1 50 " + Crc32.Of(System.Text.Encoding.UTF8.GetBytes(body)).ToString("x8") + "\n" + body);
        var before = File.ReadAllText(main);
        var s2 = new SaveStore(dir); s2.Load();
        Assert(s2.LastLoad == LoadSource.NewerVersion, "newer save not detected: " + s2.LastLoad);
        Assert(!s2.Save(Sample(6)) && File.ReadAllText(main) == before, "newer save was overwritten");
        Directory.Delete(dir, true);
    }

    static void T_Save_DiskFullKeepsOldSave()
    {
        var dir = TempDir(); var ops = new FaultOps { TearWrites = false }; var st = new SaveStore(dir, ops); st.Load();
        st.Save(Sample(10));
        ops.Budget = 0;
        Assert(!st.Save(Sample(11)), "save should report failure");
        Assert(new SaveStore(dir).Load().Castle.Gold == 10, "old save damaged by failed write");
        Directory.Delete(dir, true);
    }

    static void T_Save_ExportImportCode()
    {
        var d = Sample(4321);
        string code = SaveStore.Export(d);
        Assert(code.StartsWith("GG1.") && code.Length < 1200, "code too long: " + code.Length);
        Assert(SaveStore.Import(code).ToText() == d.ToText(), "import differs");
        Assert(SaveStore.Import("  " + code + "\n") != null, "whitespace around pasted code should be fine");
        char[] t = code.ToCharArray(); t[t.Length / 2] = t[t.Length / 2] == 'A' ? 'B' : 'A';
        Assert(SaveStore.Import(new string(t)) == null, "tampered code accepted");
        Assert(SaveStore.Import("hello") == null && SaveStore.Import(null) == null && SaveStore.Import("GG1.!!!") == null, "garbage accepted");
        Console.WriteLine($"     export code length {code.Length} chars");
    }

    // ---------- store ----------
    static Entitlements NewEnt(out SaveData d, StubStore s, out int saves)
    {
        d = SaveData.NewGame(1); int n = 0;
        var e = new Entitlements(d, s, () => n++);
        e.Start(); saves = n; return e;
    }

    static void T_Store_FreeChaptersThenOneTimeUnlock()
    {
        var s = new StubStore(); var e = NewEnt(out var d, s, out _);
        Assert(e.CanPlayChapter(1) && e.CanPlayChapter(2) && !e.CanPlayChapter(3), "free range wrong");
        PurchaseResult res = PurchaseResult.Failed; e.Buy(Catalog.FullCampaign, r => res = r);
        Assert(res == PurchaseResult.Success && e.CanPlayChapter(3) && e.CanPlayChapter(99), "unlock failed");
        int calls = s.PurchaseCalls; e.Buy(Catalog.FullCampaign, r => res = r);
        Assert(res == PurchaseResult.AlreadyOwned && s.PurchaseCalls == calls, "re-buy hit the store");
    }

    static void T_Store_CosmeticsNeverUnlockGameplay()
    {
        var s = new StubStore(); var e = NewEnt(out _, s, out _);
        e.Buy(Catalog.BannerPack, _ => { }); e.Buy(Catalog.CastleSkin, _ => { });
        Assert(!e.CanPlayChapter(3), "cosmetic unlocked chapters");
        Assert(Catalog.Products.Count(p => p.Cosmetic) == 2 && Catalog.Products.Select(p => p.Id).Distinct().Count() == Catalog.Products.Length, "catalog ids");
        Assert(Catalog.Products.All(p => p.Id.StartsWith("gg.")), "product id prefix");
    }

    static void T_Store_BundleGrantsEverything()
    {
        var s = new StubStore(); var e = NewEnt(out _, s, out _);
        e.Buy(Catalog.CompleteEdition, _ => { });
        Assert(e.Owns(Catalog.FullCampaign) && e.Owns(Catalog.BannerPack) && e.Owns(Catalog.CastleSkin), "bundle incomplete");
    }

    static void T_Store_CancelFailPendingDeferred()
    {
        var s = new StubStore(); var e = NewEnt(out var d, s, out _);
        PurchaseResult res = PurchaseResult.Success;
        s.NextResult = PurchaseResult.Cancelled; e.Buy(Catalog.FullCampaign, r => res = r);
        Assert(res == PurchaseResult.Cancelled && !e.Owns(Catalog.FullCampaign) && d.PendingPurchase == "", "cancel");
        s.NextResult = PurchaseResult.Failed; e.Buy(Catalog.FullCampaign, r => res = r);
        Assert(res == PurchaseResult.Failed && d.PendingPurchase == "", "fail");
        s.NextResult = PurchaseResult.Pending; e.Buy(Catalog.FullCampaign, r => res = r);
        Assert(res == PurchaseResult.Pending && d.PendingPurchase == Catalog.FullCampaign && !e.Owns(Catalog.FullCampaign), "pending");
        s.CompleteDeferred(Catalog.FullCampaign);
        Assert(e.Owns(Catalog.FullCampaign) && d.PendingPurchase == "", "deferred purchase not delivered");
    }

    static void T_Store_CrashMidPurchaseIsSettledOnNextStart()
    {
        var dir = TempDir(); var ss = new SaveStore(dir); var d = ss.Load(1);
        var store = new StubStore();
        // the purchase is charged by the store, but the app dies before our callback runs
        d.PendingPurchase = Catalog.FullCampaign; ss.Save(d); store.Account.Add(Catalog.FullCampaign);
        var ss2 = new SaveStore(dir); var d2 = ss2.Load();
        Assert(d2.PendingPurchase == Catalog.FullCampaign, "in-flight purchase not persisted");
        var e = new Entitlements(d2, store, () => ss2.Save(d2)); e.Start();
        Assert(e.CanPlayChapter(3) && d2.PendingPurchase == "", "paid purchase lost after crash");
        Assert(new SaveStore(dir).Load().Owned.Contains(Catalog.FullCampaign), "grant not saved");
        Directory.Delete(dir, true);
    }

    static void T_Store_OfflineNeverRevokesAndNewPhoneRestores()
    {
        var s = new StubStore(); var e = NewEnt(out var d, s, out _);
        e.Buy(Catalog.FullCampaign, _ => { });
        s.Online = false; var e2 = new Entitlements(d, s, null); e2.Start(); e2.Restore(_ => { });
        Assert(e2.CanPlayChapter(3), "offline start revoked a paid unlock");
        s.Online = true; var fresh = SaveData.NewGame(2); var e3 = new Entitlements(fresh, s, null); e3.Start();
        Assert(e3.CanPlayChapter(3), "restore on a new phone failed");
    }
}
static class Diag
{
    // Balance probe (run with any argument). policy 0: threats have no effect, 1: random affordable answer,
    // 2: always the free answer and never build, 3: build mitigation when rich and pay gold for answers
    public static int LastMedian;
    public static string Run(int policy, int lossMax)
    {
        var ends = new List<int>(); var walls = new List<int>(); var food = new List<int>(); var gold = new List<int>(); var pop = new List<int>();
        for (ulong seed = 1; seed <= 1000; seed++)
        {
            var c = new Campaign(SaveData.NewGame(seed)); var r = new Rng(seed * 31); int battles = 0;
            while (c.Castle.BattlesWon < 30 && battles < 80)
            {
                battles++;
                var s = c.Castle; bool won = r.Chance(0.8);
                c.EndBattle(new BattleReport { Won = won, DefendersKilled = s.Troops * r.Range(3, lossMax) / 100, DefendersWounded = s.Troops * r.Range(5, 15) / 100, WallDamagePct = r.Range(0, 12) });
                if (policy == 3) foreach (var k in ThreatCatalog.All) if (c.BuildCost(k) > 0 && c.Castle.Gold > c.BuildCost(k) + 150) c.Build(k);
                if (c.Data.Pending.Active)
                {
                    if (policy == 0) c.Data.Pending = default(PendingThreat);
                    else
                    {
                        var ch = c.PendingChoices();
                        int pick = policy == 3 ? Enumerable.Range(0, ch.Length).Where(i => ch[i].Affordable(c.Castle)).OrderBy(i => ch[i].Effect.Gold).First() : policy == 2 ? Array.FindIndex(ch, x => x.Effect.Gold >= 0 && x.Effect.Food >= 0) : -1;
                        if (pick < 0) { var ok = Enumerable.Range(0, ch.Length).Where(i => ch[i].Affordable(c.Castle)).ToList(); pick = ok[r.Range(0, ok.Count)]; }
                        c.ResolvePending(pick);
                    }
                }
            }
            ends.Add(c.Castle.Troops); walls.Add(c.Castle.Wall); food.Add(c.Castle.Food); gold.Add(c.Castle.Gold); pop.Add(c.Castle.Population);
        }
        ends.Sort(); LastMedian = ends[500]; walls.Sort(); food.Sort(); gold.Sort(); pop.Sort();
        return $"policy {policy} loss<{lossMax}%: troops p10 {ends[100]} median {ends[500]}  wall median {walls[500]}  food median {food[500]} gold {gold[500]} pop {pop[500]}";
    }
}
