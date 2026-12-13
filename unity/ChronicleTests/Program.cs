using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GG.Army;
using GG.Chronicle;

// Headless checks for GG.Chronicle (daily siege, my world history, share codes, streaks).
// Usage: dotnet run -c Release [year] [campaignSeeds]   -> exit code 1 if any check FAILS.
static class Program
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
    static string Pct(int a, int b) => b == 0 ? "-" : $"{100.0 * a / b:0}%";

    enum P { Idle, Naive, Copy, Smart, SmartReact }

    static (DailyResult r, BattleResult br, Deployment d) Play(SiegeSetup st, P p, Deployment copy = null, DefClass? without = null, GG.Army.Army baseArmy = null)
    {
        var real = ArmyAdapter.Build(st, out var vis);
        var a = ArmyAdapter.ArmyFor(st, baseArmy);
        if (without.HasValue) { SquadRecord big = null; foreach (var s in a.squads) if (s.cls == without.Value && s.men > 0 && (big == null || s.men > big.men)) big = s; if (big == null) return (null, null, null); big.men = 0; }
        Deployment d; IController ctl;
        uint seed = st.seed;
        switch (p)
        {
            case P.Idle: d = Deployment.Empty(a); ctl = null; break;
            case P.Naive: d = Bots.Deploy(Policy.Naive, a, vis, seed); ctl = new ActiveCtl(); break;
            case P.Copy:
                d = Deployment.Empty(a);
                for (int k = 0; k < d.squadSection.Length && k < copy.squadSection.Length; k++) d.squadSection[k] = copy.squadSection[k];
                for (int k = 0; k < d.cmdSection.Length && k < copy.cmdSection.Length; k++) d.cmdSection[k] = copy.cmdSection[k];
                ctl = new ReactiveCtl(); break;
            case P.Smart: d = Bots.Deploy(Policy.Smart, a, vis, seed); ctl = new ActiveCtl(); break;
            default: d = Bots.Deploy(Policy.Smart, a, vis, seed); ctl = new ReactiveCtl(); break;
        }
        var b = new WallBattle(a, real, d, ctl, seed);
        var br = b.Run();
        return (ArmyAdapter.ToResult(st.day, b, br, a), br, d);
    }

    static float Score(BattleResult br) => br.win ? 1500f + br.keepHp : br.time / WallBattle.MaxT * 1000f;

    static int Main(string[] args)
    {
        var ci = CultureInfo.InvariantCulture;
        int year = args.Length > 0 ? int.Parse(args[0], ci) : 2027;
        int campSeeds = args.Length > 1 ? int.Parse(args[1], ci) : 20;
        int d0 = Daily.DayNo(new DateTime(year, 1, 1)), d1 = Daily.DayNo(new DateTime(year + 1, 1, 1));
        int days = d1 - d0;
        Console.WriteLine($"# GG.Chronicle headless checks ({year}, {days} days)\n");
        if (Environment.GetEnvironmentVariable("CAL") == "1")
        {
            foreach (bool mods in new[] { false, true })
                foreach (float str in new[] { .55f, .65f, .75f, .85f, .95f, 1.05f, 1.15f })
                {
                    int w = 0, ws = 0, n = 0;
                    for (int day = d0; day < d1; day += 2) { var st = Daily.For(day); if (!mods) st.mods.Clear(); st.strength = str; n++; if (Play(st, P.SmartReact).br.win) w++; if (Play(st, P.Smart).br.win) ws++; }
                    Console.WriteLine($"mods={mods} strength={str:0.00}: smart+react {Pct(w, n)} smart {Pct(ws, n)}");
                }
            return 0;
        }

        // ---------- 1. determinism ----------
        Console.WriteLine("## 1. 결정성: 날짜만으로 모두에게 같은 공성\n");
        ulong fp = 1469598103934665603UL;
        void Fp(string s) { foreach (char c in s) { fp ^= c; fp *= 1099511628211UL; } }
        bool same = true;
        for (int day = d0; day < d1; day++)
        {
            var a = Daily.For(day); var b = Daily.For(day);
            var ga = ArmyAdapter.Build(a, out _); var gb = ArmyAdapter.Build(b, out _);
            string sa = a.siege.id + "|" + string.Join(",", a.mods) + "|" + a.strength.ToString("R", ci) + "|" + a.seed + "|" + string.Join(";", ga.groups.Select(g => $"{g.t}{g.section}:{g.men}@{g.spawnT.ToString("0.###", ci)}"));
            string sb = b.siege.id + "|" + string.Join(",", b.mods) + "|" + b.strength.ToString("R", ci) + "|" + b.seed + "|" + string.Join(";", gb.groups.Select(g => $"{g.t}{g.section}:{g.men}@{g.spawnT.ToString("0.###", ci)}"));
            if (sa != sb) same = false; Fp(sa);
        }
        Check(same, "같은 날짜를 두 번 만들면 공성·변수·적 편성이 완전히 같다");
        Console.WriteLine($"연간 지문 {fp:X16} (다른 프로세스·기기에서 같은 값이어야 함)\n");

        // ids are saved in timelines/share codes and used by the chapter data (PR #6): append-only, never reorder
        var frozen = new Dictionary<int, string> { { 5, "예루살렘 공성" }, { 10, "귀주성 전투" }, { 19, "콘스탄티노플 함락" }, { 32, "진주성 1차 전투" } };
        Check(frozen.All(kv => Sieges.Get(kv.Key)?.name == kv.Value) && Sieges.All.Select((x, i) => x.id == i).All(b => b), "공성 id 고정 (장 데이터가 쓰는 5·10·19·32 포함, 배열 순서 = id)");

        // ---------- 2. calendar ----------
        Console.WriteLine("## 2. 역사 달력\n");
        int ann = 0, repeats = 0, prev = -1; var count = new int[Sieges.All.Length]; var modCount = new int[Daily.ModName.Length];
        var annDays = new List<string>();
        for (int day = d0; day < d1; day++)
        {
            var st = Daily.For(day); count[st.siege.id]++;
            if (st.anniversary) { ann++; var dt = Daily.DateOf(day); annDays.Add($"{dt.Month}/{dt.Day} {st.siege.name}"); }
            if (st.siege.id == prev) { repeats++; Console.WriteLine($"연속: {Daily.DateOf(day):yyyy-MM-dd} {st.siege.name} (기념일 {st.anniversary})"); } prev = st.siege.id;
            foreach (var m in st.mods) modCount[(int)m]++;
        }
        int unused = count.Count(c => c == 0), maxUse = count.Max();
        Console.WriteLine($"실제 기념일인 날 {ann}일 / 같은 공성 연속 {repeats}회 / 한 번도 안 나온 공성 {unused}개 / 한 공성 최다 {maxUse}일");
        Console.WriteLine("기념일: " + string.Join(", ", annDays.Take(12)) + (annDays.Count > 12 ? " …" : "") + "\n");
        Console.WriteLine("변수 빈도: " + string.Join(", ", Enumerable.Range(0, modCount.Length).Select(m => $"{Daily.ModName[m]} {modCount[m]}")) + "\n");
        Check(repeats == 0, "같은 공성이 이틀 연속 나오지 않는다");
        Check(unused == 0, "38개 공성이 1년 안에 모두 한 번 이상 나온다");
        Check(ann >= 30, "실제 기념일에 그 공성이 나오는 날이 30일 이상");

        // sample day text
        var today = Daily.For(Daily.DayNo(new DateTime(year, 5, 29)));
        Console.WriteLine("예시 (5월 29일):\n```\n" + Daily.Describe(today) + "```\n");

        // ---------- 3. battles over the year ----------
        Console.WriteLine("## 3. 1년 365일 오늘의 공성: 플레이 방식별 결과 (같은 신병 군대, 지휘관 3명)\n");
        var pols = new[] { P.Idle, P.Naive, P.Copy, P.Smart, P.SmartReact };
        var win = new Dictionary<P, int>(); foreach (var p in pols) win[p] = 0;
        var winWd = new int[pols.Length, 7]; var nWd = new int[7];
        var winMod = new int[pols.Length, Daily.ModName.Length]; var nMod = new int[Daily.ModName.Length];
        var mvp = new int[ArmyDefs.DefClasses]; int mvpDays = 0;
        Deployment yesterday = null; var lossSR = new List<int>(); var timeSR = new List<int>();
        for (int day = d0; day < d1; day++)
        {
            var st = Daily.For(day); nWd[st.weekday]++; foreach (var m in st.mods) nMod[(int)m]++;
            Deployment todayPlan = null; BattleResult full = null;
            for (int pi = 0; pi < pols.Length; pi++)
            {
                var p = pols[pi];
                if (p == P.Copy && yesterday == null) { continue; }
                var (r, br, d) = Play(st, p, yesterday);
                if (br.win) { win[p]++; winWd[pi, st.weekday]++; foreach (var m in st.mods) winMod[pi, (int)m]++; }
                if (p == P.SmartReact) { todayPlan = d; full = br; lossSR.Add(r.lossPct); timeSR.Add(r.timeSec); }
            }
            if (yesterday == null) { win[P.Copy]++; winWd[2, st.weekday]++; foreach (var m in st.mods) winMod[2, (int)m]++; }   // day 1: no yesterday, count as copy = smart
            yesterday = todayPlan;
            // which class mattered most today (ablation with the full player)
            float fs = Score(full); int best = -1; float bestDrop = 0;
            for (int c = 0; c < ArmyDefs.DefClasses; c++)
            {
                if (st.Has(Mod.NoOil) && c == (int)DefClass.Oil || st.Has(Mod.NoCrossbow) && c == (int)DefClass.Crossbow) continue;
                var (_, br2, _) = Play(st, P.SmartReact, null, (DefClass)c); if (br2 == null) continue;
                float drop = fs - Score(br2); if (drop > bestDrop) { bestDrop = drop; best = c; }
            }
            if (best >= 0) { mvp[best]++; mvpDays++; }
        }
        Console.WriteLine("| 플레이 | 승 | 월 | 화 | 수 | 목 | 금 | 토 | 일 |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
        string[] pname = { "무입력", "균등 배치(정찰 무시)", "어제 배치 그대로 + 재배치", "정찰 보고 읽고 배치", "정찰 + 전투 중 재배치" };
        for (int pi = 0; pi < pols.Length; pi++)
        {
            var row = new StringBuilder($"| {pname[pi]} | {Pct(win[pols[pi]], days)} |");
            foreach (int wd in new[] { 1, 2, 3, 4, 5, 6, 0 }) row.Append($" {Pct(winWd[pi, wd], nWd[wd])} |");
            Console.WriteLine(row);
        }
        lossSR.Sort(); timeSR.Sort();
        Console.WriteLine($"\n정찰+재배치 플레이: 병력 손실 중앙값 {lossSR[lossSR.Count / 2]}%, 전투 시간 중앙값 {timeSR[timeSR.Count / 2] / 60}:{timeSR[timeSR.Count / 2] % 60:00}\n");
        Console.WriteLine("변수별 승률 (정찰만 / 정찰+재배치):");
        for (int m = 0; m < Daily.ModName.Length; m++) if (nMod[m] > 0) Console.WriteLine($"- {Daily.ModName[m]} ({nMod[m]}일): {Pct(winMod[3, m], nMod[m])} / {Pct(winMod[4, m], nMod[m])}");
        Console.WriteLine("\n그날 가장 중요했던 병과 (그 병과 분대 하나를 빼면 결과가 가장 나빠지는 병과) 분포:");
        for (int c = 0; c < mvp.Length; c++) Console.WriteLine($"- {ArmyDefs.DefName[c]}: {mvp[c]}일 ({Pct(mvp[c], mvpDays)})");
        Console.WriteLine();
        int sr = win[P.SmartReact];
        Check(win[P.Idle] == 0, "무입력은 365일 모두 진다");
        Check(sr >= days * .75, "정찰+재배치 플레이가 75% 이상 이긴다");
        Check(winWd[4, 1] >= nWd[1] * .9, "월요일(쉬움) 90% 이상");
        Check(winWd[4, 0] <= nWd[0] * .9 && winWd[4, 0] >= nWd[0] * .4, "일요일(대공성) 40~90%: 어렵지만 깰 수 있다");
        Check(win[P.Copy] <= sr - days * .2, "어제 배치를 그대로 쓰면 20%p 이상 덜 이긴다 (매일 새로 읽어야 함)");
        Check(win[P.Naive] <= sr - days * .3, "정찰을 무시한 균등 배치는 30%p 이상 덜 이긴다");
        int deception = (int)Mod.Fog, feint = (int)Mod.Feint;
        int dn = nMod[deception] + nMod[feint], dS = winMod[3, deception] + winMod[3, feint], dSR = winMod[4, deception] + winMod[4, feint];
        Check(dSR - dS >= dn * .1, $"안개·양동 날에는 전투 중 재배치가 10%p 이상 차이 ({Pct(dS, dn)} → {Pct(dSR, dn)})");
        Check(mvp.Max() <= mvpDays * .5 && mvp.Count(v => v >= mvpDays * .05) >= 4, "가장 중요한 병과가 날마다 바뀐다 (한 병과가 50% 이하, 4개 병과 이상이 5% 이상)");

        // ---------- 4. share codes ----------
        Console.WriteLine("\n## 4. 공유 코드 (서버 없이 친구와 비교·같은 공성 도전)\n");
        var rng = new GG.Army.Rng(12345); int rt = 0, tamperCaught = 0, tamperN = 0, randAcc = 0; const int N = 20000;
        const string Alpha = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        for (int k = 0; k < N; k++)
        {
            var r = new DailyResult { day = rng.I(4000), held = rng.I(2) == 1, lossPct = rng.I(101), timeSec = rng.I(256) * 4, cmdsAlive = rng.I(4) };
            for (int s = 0; s < 5; s++) r.walls[s] = (byte)rng.I(3);
            var code = ShareCode.Encode(r); var back = ShareCode.Decode(code);
            if (back != null && back.day == r.day && back.held == r.held && back.lossPct == r.lossPct && back.timeSec == r.timeSec && back.cmdsAlive == r.cmdsAlive && back.walls.SequenceEqual(r.walls)) rt++;
            var arr = code.Replace("-", "").ToCharArray(); int pos = rng.I(12); char old = arr[pos]; char nw; do nw = Alpha[rng.I(32)]; while (nw == old); arr[pos] = nw;
            tamperN++; if (ShareCode.Decode(new string(arr)) == null) tamperCaught++;
            var rand = new char[12]; for (int q = 0; q < 12; q++) rand[q] = Alpha[rng.I(32)]; if (ShareCode.Decode(new string(rand)) != null) randAcc++;
        }
        Console.WriteLine($"왕복 {rt}/{N}, 한 글자 오타 감지 {tamperCaught}/{tamperN}, 무작위 문자열 통과 {randAcc}/{N}\n");
        Check(rt == N, "코드 → 결과 왕복 100%");
        Check(tamperCaught >= tamperN * .999, "한 글자 오타·조작 99.9% 이상 거부");
        var demoSt = new ChronicleState(); var demo = Play(today, P.SmartReact).r; demoSt.Record(demo, today.day);
        Console.WriteLine("공유 카드 예시 (5월 29일, 정찰+재배치 플레이):\n```\n" + ShareCode.ShareText(demo, demoSt) + "\n```\n");

        // ---------- 5. record rules ----------
        Console.WriteLine("## 5. 기록 규칙 (공식 1회·연속·금/은 인장·만회권·시계 되돌림·저장)\n");
        {
            var st = new ChronicleState(); var r2 = new GG.Army.Rng(77); bool ok = true; int gold = 0, golds = 0, streakMax = 0, catchUps = 0, practice = 0, clock = 0;
            int expectStreak = 0, last = int.MinValue;
            for (int day = d0; day < d0 + 400; day++)
            {
                if (r2.F() < .15f) continue;   // skipped day
                var setup = Daily.For(day); var res = Play(setup, P.SmartReact).r;
                var kind = st.Record(res, day);
                expectStreak = last == day - 1 ? expectStreak + 1 : 1; last = day;
                if (kind != RecordKind.Official || st.streak != expectStreak) ok = false;
                if (res.held && setup.anniversary) gold++;
                if (st.Record(res, day) != RecordKind.Practice) ok = false; else practice++;   // second try the same day
                streakMax = Math.Max(streakMax, st.streak);
                if (st.tokens > 0 && r2.F() < .3f)
                {   // spend a token on a missed day within the last 30
                    for (int back = 1; back < 30; back++) if (!st.playedDays.Contains(day - back)) { var rr = Play(Daily.For(day - back), P.SmartReact).r; if (st.Record(rr, day) == RecordKind.CatchUp) catchUps++; break; }
                }
            }
            foreach (var kv in st.seals) if (kv.Value == Seal.Gold) golds++;
            var dayNow = d0 + 400; var back1 = Play(Daily.For(dayNow - 5), P.SmartReact).r;
            var st2 = ChronicleState.FromText(st.ToText());
            if (st2.Record(back1, dayNow - 10) == RecordKind.ClockBack) clock++;
            bool saveOk = ChronicleState.FromText(st.ToText()).ToText() == st.ToText();
            Console.WriteLine($"400일 중 약 85% 출전: 최장 연속 {st.bestStreak}일, 만회권 사용 {catchUps}회, 금 인장 {golds}개, 은 이상 {st.SealCount(Seal.Silver)}개, 바꾼 역사 {st.timeline.Divergences}건\n");
            Check(ok, "그날 첫 전투만 공식 기록, 두 번째부터 연습. 연속 기록 규칙이 기대값과 같다");
            Check(golds >= 1 && golds <= gold, "금 인장은 기념일 사수에서만 나온다");
            Check(catchUps > 0, "7일 연속마다 만회권이 생기고, 놓친 날을 채울 수 있다");
            Check(clock == 1, "기기 시계를 되돌리면 공식 기록이 막힌다");
            Check(saveOk, "저장 → 불러오기 → 저장 결과가 같다");
        }

        // ---------- 6. my world history (campaign) ----------
        Console.WriteLine("\n## 6. 나의 세계사: 38개 공성을 연대순으로, 같은 수비대(사상자·숙련 유지)로\n");
        var codes = new Dictionary<string, int>(); int sumHeld = 0, sumDiv = 0, runs = 0;
        int i1453 = Array.FindIndex(Sieges.All, s => s.name == "콘스탄티노플 함락");
        var storySample = new List<string>(); string sampleCode = null;
        foreach (var p in new[] { P.SmartReact, P.Smart })
        {
            for (uint seed = 1; seed <= campSeeds; seed++)
            {
                var st = new ChronicleState(); var army = GG.Army.Army.Starter(); int held = 0;
                for (int id = 0; id < Sieges.All.Length; id++)
                {
                    var setup = Daily.Campaign(id, st.timeline, seed * 7919u + (uint)p);
                    var real = ArmyAdapter.Build(setup, out var vis);
                    var a = ArmyAdapter.ArmyFor(setup, army);
                    var d = Bots.Deploy(Policy.Smart, a, vis, setup.seed);
                    var b = new WallBattle(a, real, d, p == P.SmartReact ? new ReactiveCtl() : (IController)new ActiveCtl(), setup.seed);
                    var start = a.squads.ToDictionary(x => x.id, x => x.men);
                    var br = b.Run(); b.Apply(br);
                    // carry casualties and xp back to the persistent army (daily twists like 의병 or 기름 부족 are not kept)
                    foreach (var s in army.squads) { var t = a.squads.FirstOrDefault(x => x.id == s.id); if (t == null) continue; s.men = Math.Max(0, s.men - (start[s.id] - t.men)); s.xp = t.xp; }
                    army.cmds = a.cmds; army.gold = a.gold; army.HealStep(); Bots.Between(army, true);
                    st.RecordCampaign(id, br.win); if (br.win) held++;
                }
                var code = st.timeline.Code(); codes[code] = codes.TryGetValue(code, out var c0) ? c0 + 1 : 1;
                sumHeld += held; sumDiv += st.timeline.Divergences; runs++;
                if (sampleCode == null && p == P.SmartReact && st.timeline.Divergences >= 5) { sampleCode = code; storySample = st.timeline.Story(); }
            }
        }
        Console.WriteLine($"{runs}회 (재배치 {campSeeds} + 정찰만 {campSeeds}): 서로 다른 세계사 {codes.Count}가지, 평균 사수 {sumHeld / (float)runs:0.0}/38, 평균 바꾼 역사 {sumDiv / (float)runs:0.0}건");
        if (sampleCode != null) Console.WriteLine("세계사 예시 (" + sampleCode + "):\n```\n" + string.Join("\n", storySample.Take(10)) + "\n```\n");
        Check(codes.Count >= runs * .5, "플레이마다 다른 세계사가 나온다 (절반 이상 서로 다름)");

        // Controlled test: the same history, only 1453 flipped. What changes at the later Ottoman sieges?
        Console.WriteLine("\n통제 실험: 같은 세계사에서 1453 결과만 바꿈 (이후 오스만 공성의 적 기세, 신병 군대로 40판씩)\n");
        Console.WriteLine("| 공성 | 1453 사수 시 기세 | 1453 함락 시 기세 | 사수 시 승 | 함락 시 승 |");
        Console.WriteLine("|---|---|---|---|---|");
        var tlH = new Timeline(); for (int k = 0; k < i1453; k++) tlH.res[k] = Sieges.All[k].histFell ? Outcome.Fell : Outcome.Held;   // real history up to 1453
        var tlF = new Timeline(); Array.Copy(tlH.res, tlF.res, tlH.res.Length);
        tlH.Set(i1453, true); tlF.Set(i1453, false);
        float minGap = 1f, winGapSum = 0; int gaps = 0;
        for (int id = i1453 + 1; id < Sieges.All.Length; id++)
        {
            if (Sieges.All[id].att != Faction.Ottomans) continue;
            float mh = tlH.Momentum(Faction.Ottomans, id), mf = tlF.Momentum(Faction.Ottomans, id);
            int wh = 0, wf = 0;
            for (uint sd = 1; sd <= 40; sd++)
            {
                if (Play(Daily.Campaign(id, tlH, sd), P.SmartReact).br.win) wh++;
                if (Play(Daily.Campaign(id, tlF, sd), P.SmartReact).br.win) wf++;
            }
            Console.WriteLine($"| {Sieges.All[id].Title} | {mh * 100:0}% | {mf * 100:0}% | {Pct(wh, 40)} | {Pct(wf, 40)} |");
            minGap = Math.Min(minGap, mf - mh); winGapSum += (wh - wf) / 40f; gaps++;
            // the actual later history then follows its real course in both copies
            tlH.res[id] = tlF.res[id] = Sieges.All[id].histFell ? Outcome.Fell : Outcome.Held;
        }
        Console.WriteLine();
        Check(minGap >= .1f, $"1453을 지키면 이후 모든 오스만 공성에서 적 기세가 10%p 이상 낮다 (최소 차이 {minGap * 100:0}%p)");
        Check(winGapSum / gaps >= .1f, $"그 차이가 실제 승률로 이어진다 (평균 +{winGapSum / gaps * 100:0}%p)");

        Console.WriteLine($"\n결과: {(fails == 0 ? "모두 통과" : fails + "개 실패")}");
        return fails == 0 ? 0 : 1;
    }
}
