// Headless battle runner (plain .NET, no Unity): runs the real simulation code from Assets/Scripts.
//   dotnet run -c Release -- <chapter 0-4> <modes> <seeds> [from] [timeline]
//   chapter 0 = the stock battle; modes: 0 no input, 1 stock defender bot, 2 stock bot + the chapter's answer,
//   3 stock bot that chases horse archers (the mistake chapter 2 punishes).
// Prints one result line per battle (and a 30 s timeline when asked).
using System;
using System.Diagnostics;
using System.Globalization;
using Unity.Mathematics;
static class Program
{
    static readonly string[] Names = { "no input", "stock bot", "chapter bot", "naive chase" };
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "record") return Record(args);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        int ch = args.Length > 0 ? int.Parse(args[0]) : 1;
        string modes = args.Length > 1 ? args[1] : "012";
        int seeds = args.Length > 2 ? int.Parse(args[2]) : 5;
        uint from = args.Length > 3 ? uint.Parse(args[3]) : 1;
        bool tl = args.Length > 4 && args[4] == "timeline";
        foreach (char mc in modes)
            for (uint seed = from; seed <= seeds; seed++)
            {
                int mi = mc - '0';
                var s = new BattleSim { autoDefend = mi >= 1, chapterBot = mi == 2, naiveChase = mi == 3, chapter = ch == 0 ? null : Chapters.Get(ch) };
                s.Build(1f, seed); var sw = Stopwatch.StartNew(); float next = 30f;
                while (s.time < 900f && s.outcome == 0)
                {
                    s.Step(.05f);
                    if (tl && s.time >= next) { next += 30f; Console.WriteLine("   " + Line(s)); }
                }
                string res = s.outcome == 1 ? "DEF WIN" : s.outcome == 2 ? "ATT WIN" : "TIMEOUT";
                Console.WriteLine($"ch{ch} | {Names[mi]} | seed {seed} | {res} | {s.time:0} s | att {s.alive[0]}/{s.start[0]} | def {s.alive[1]}/{s.start[1]} | {Extra(s)} | {sw.ElapsedMilliseconds / 1000} s cpu");
                s.Dispose();
            }
        return 0;
    }

    // record <chapter> <mode> <seed> <t0> <t1> <frame dt> <out.bin>: top-down frames for scripts/render_topdown.py
    static int Record(string[] a)
    {
        int ch = int.Parse(a[1]), mi = int.Parse(a[2]); uint seed = uint.Parse(a[3]);
        float t0 = float.Parse(a[4]), t1 = float.Parse(a[5]), fdt = float.Parse(a[6]);
        var s = new BattleSim { autoDefend = mi >= 1, chapterBot = mi == 2, naiveChase = mi == 3, chapter = ch == 0 ? null : Chapters.Get(ch) };
        s.Build(1f, seed);
        using var w = new System.IO.BinaryWriter(System.IO.File.Create(a[7]));
        float next = t0;
        while (s.time < t1 && s.outcome == 0)
        {
            s.Step(.05f);
            if (s.time < t0) { s.flashes.Clear(); continue; }
            if (s.time < next) continue;
            next += fdt;
            w.Write(s.time); w.Write((byte)(s.gateOpen ? 1 : 0)); w.Write((byte)(s.VolleyAiming ? 1 : 0)); w.Write((byte)s.outcome);
            for (int c = 0; c < W.Cols; c++) w.Write(s.lvl[c]);
            w.Write(s.towers.Length); foreach (var t in s.towers) { w.Write(t.x); w.Write(t.z); w.Write(t.state); w.Write(t.hp / BattleSim.TowerHp); }
            w.Write(s.carts.Length); foreach (var c in s.carts) { w.Write(c.x); w.Write(c.z); w.Write(c.state); w.Write(c.hp / BattleSim.CartHp); }
            w.Write(s.tunnels.Length); for (int k = 0; k < s.tunnels.Length; k++) { var t = s.tunnels[k]; w.Write(t.x); w.Write(t.prog); w.Write(t.state); w.Write((byte)(s.TunnelShown(k) ? 1 : 0)); w.Write(t.counter / BattleSim.CounterTime); }
            w.Write(s.shots.Count); foreach (var sh in s.shots) { float f = (s.time - sh.t0) / sh.T; w.Write(sh.from.x + (sh.to.x - sh.from.x) * f); w.Write(sh.from.z + (sh.to.z - sh.from.z) * f); }
            w.Write(s.flashes.Count); foreach (var f in s.flashes) { w.Write(f.x); w.Write(f.z); } s.flashes.Clear();
            int n = 0; for (int i = 0; i < s.N; i++) if (s.u[i].state != 2) n++;
            w.Write(n);
            for (int i = 0; i < s.N; i++)
            {
                var u = s.u[i]; if (u.state == 2) continue;
                var q = s.sq[u.squad];
                byte fl = (byte)((u.onWall != 0 || u.state == 1 ? 1 : 0) | (s.duckT[u.squad] > 0 ? 2 : 0) | (q.order == (byte)Ord.Rout ? 4 : 0) | (s.IsHorn(u.squad) ? 8 : 0) | (s.Tag(u.squad) == CTag.Ambush ? 16 : 0) | (q.sel == 2 ? 32 : 0));
                w.Write((short)(u.pos.x * 10)); w.Write((short)(u.pos.z * 10)); w.Write(u.team); w.Write(u.cls); w.Write(fl);
            }
        }
        Console.WriteLine($"recorded to t={s.time:0} outcome={s.outcome}");
        return 0;
    }

    static string Extra(BattleSim s)
    {
        string gate = s.gateOpen ? $"gate broken {s.gateOpenT:0}s" : "gate held";
        string r = $"breaches {s.breaches}{(s.firstBreachT >= 0 ? $" (first {s.firstBreachT:0}s)" : "")}, {gate}, in via wall/gap/gate {s.entWall}/{s.entGap}/{s.entGate}, horn {s.hornCalls}";
        if (s.chapter == null) return r;
        if (s.chapter.volley.period > 0) r += $", volleys {s.volleys} kills {s.volleyKills} (hits {s.volleyHits}, in cover {s.volleyDucked})";
        if (s.towers.Length > 0)
        {
            int dock = 0, burnt = 0, brd = 0; foreach (var t in s.towers) { if (t.dockT > 0) dock++; if (t.state == 3) burnt++; brd += t.boarded; }
            r += $", towers docked {dock}/{s.towers.Length} burnt {burnt}, crossed {brd}";
        }
        if (s.chapter.feignedRetreat) r += $", ambush {(s.ambushOn ? $"sprung {s.ambushT:0}s" : "never")}, gate rushed {(s.gateRushed ? "YES" : "no")}";
        if (s.tunnels.Length > 0) r += $", mines blown {s.minesBlown} countered {s.minesCountered}, bombard hits {s.bombardHits}";
        if (s.carts.Length > 0) r += $", carts broken {s.cartsBroken}/{s.carts.Length}, columns dug {s.cartCols}";
        return r;
    }

    static string Line(BattleSim s)
    {
        int lad = 0; for (int k = 0; k < s.lad.Length; k++) if (s.lad[k].y > 0) lad++;
        int onWall0 = 0, wallDef = 0; for (int i = 0; i < s.N; i++) { var a = s.u[i]; if (a.state == 2) continue; if (a.onWall != 0) { if (a.team == 0) onWall0++; else wallDef++; } }
        string t = ""; foreach (var w in s.towers) t += $" T({w.state} z{w.z:0} hp{w.hp:0} b{w.boarded})";
        foreach (var w in s.tunnels) t += $" M({w.state} {w.prog:0.00} x{w.x:0} c{w.counter:0})";
        foreach (var w in s.carts) t += $" C({w.state} z{w.z:0} hp{w.hp:0} cols{w.cols})";
        int outD = 0, cavGate = 0; for (int i = 0; i < s.N; i++) { var a = s.u[i]; if (a.state != 0 || a.onWall != 0) continue; if (a.team == 1 && a.pos.z < W.WallZ - 2f && !s.IsHorn(a.squad)) outD++; if (a.team == 0 && a.cls == (byte)Cls.Cavalry && math.distance(a.pos.xz, new float2(W.GateX, W.WallZ - 4f)) < 30f) cavGate++; }
        int vs = 0, va = 0; for (int q = 0; q < s.S; q++) if (s.Tag(q) == CTag.Volley) { if (s.sq[q].alive > 0 && s.sq[q].order != (byte)Ord.Rout) vs++; va += s.sq[q].alive; }
        t += $" shooters={vs}sq/{va}";
        foreach (var kv in s.held) { var q = s.sq[kv.Value]; t += $" H{kv.Key}:sq{kv.Value}({(Cls)q.cls} n{q.alive} o{q.order} w{q.wall} c{q.centroid.x:0},{q.centroid.y:0} d{q.dest.x:0},{q.dest.y:0})"; }
        return $"defOut={outD} cavNearGate={cavGate} t={s.time:0} att={s.alive[0]} def={s.alive[1]} defOnWall={wallDef} attOnWall={onWall0} ladders={lad} breaches={s.breaches} gate={(s.gateOpen ? "open" : "shut")} inside={s.breachN} vk={s.volleyKills}{t}";
    }
}
