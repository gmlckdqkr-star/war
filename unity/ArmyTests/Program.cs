using System;
using System.Collections.Generic;
using System.Linq;
using GG.Army;

// Headless checks for the GG.Army module. Usage: dotnet run -c Release [seeds]
static class Program
{
    static int Seeds = 40; static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }

    static BattleResult One(Army a, int battle, uint seed, Policy p, CmdMode cm = CmdMode.Smart)
    {
        var sc = Scenarios.Make(battle, seed);
        var d = Bots.Deploy(p, a, sc, seed, cm);
        var b = new WallBattle(a, sc, d, p == Policy.Idle ? null : new ActiveCtl(), seed);
        var r = b.Run(); b.Apply(r); return r;
    }

    static int Main(string[] args)
    {
        if (args.Length > 0) Seeds = int.Parse(args[0]);
        if (args.Length > 1) Scenarios.Difficulty = float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
        var pols = new[] { Policy.Idle, Policy.Random, Policy.Mismatch, Policy.Naive, Policy.Smart };

        Console.WriteLine($"# GG.Army headless checks ({Seeds} seeds each)\n");
        Console.WriteLine("## 1. 단일 전투: 같은 병력, 배치만 다름 (신병 8개 분대 240명, 지휘관 3명)\n");
        Console.WriteLine("| 전투 | 정책 | 수비 승 | 평균 종료 | 성채 HP 평균 | 수비 손실 평균 | 공격군 격멸 평균 |");
        Console.WriteLine("|---|---|---|---|---|---|---|");
        var win1 = new Dictionary<(int, Policy), int>();
        for (int bt = 0; bt < 3; bt++)
            foreach (var p in pols)
            {
                int w = 0; float tt = 0, kh = 0, dl = 0, ak = 0;
                for (uint s = 1; s <= Seeds; s++) { var r = One(Army.Starter(), bt, s, p); if (r.win) w++; tt += r.time; kh += r.keepHp; dl += r.defLost; ak += r.attKilled * 100f / r.attStart; }
                win1[(bt, p)] = w;
                Console.WriteLine($"| {Scenarios.Names[bt]} | {p} | {w}/{Seeds} | {tt / Seeds:0} s | {kh / Seeds:0} | {dl / Seeds:0} | {ak / Seeds:0}% |");
            }
        Console.WriteLine();
        for (int bt = 0; bt < 3; bt++)
        {
            Check(win1[(bt, Policy.Idle)] == 0, $"{Scenarios.Names[bt]}: 무입력(Idle) 전패");
            Check(win1[(bt, Policy.Smart)] >= Seeds * .8, $"{Scenarios.Names[bt]}: 정찰 보고 읽는 봇(Smart) 80% 이상 승");
            Check(win1[(bt, Policy.Smart)] - win1[(bt, Policy.Naive)] >= Seeds * .3, $"{Scenarios.Names[bt]}: Smart가 균등 배치(Naive)보다 30%p 이상 높음");
            Check(win1[(bt, Policy.Mismatch)] <= Seeds * .2, $"{Scenarios.Names[bt]}: 상성 반대 배치(Mismatch) 20% 이하");
        }

        Console.WriteLine("\n## 2. 상성표 실측: 분대 1개(30명)가 성문 구간에서 접근하는 적 1개 집단을 상대 (120초)\n");
        Console.WriteLine("값 = 적 200명(공성추는 1대) 중 120초 동안 쓰러뜨린 비율 (적 퇴각 없음)\n");
        Console.WriteLine("| 병과 \\ 적 | " + string.Join(" | ", ArmyDefs.ThreatName) + " |");
        Console.WriteLine("|---|---|---|---|---|---|---|");
        var mat = new float[5, 6];
        for (int c = 0; c < 5; c++)
        {
            var row = new List<string>(); float wallLeft = 0;
            for (int th = 0; th < 6; th++)
            {
                var a = new Army(); a.squads.Add(new SquadRecord { id = 0, cls = (DefClass)c, men = 30, name = "test" });
                var sc = new Scenario { name = "lane", keepHp = 1e9f };
                int sec = th == (int)Threat.Sappers ? 1 : 2;
                sc.groups.Add(new GroupSpec { t = (Threat)th, section = sec, men = th == (int)Threat.Ram ? 1 : 200, spawnT = 0 });
                var d = Deployment.Empty(a); d.squadSection[0] = sec;
                var b = new WallBattle(a, sc, d, null, 1) { labNoRout = true };
                while (b.t < 120f) { var m = typeof(WallBattle).GetMethod("Step", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); m.Invoke(b, null); }
                var g = b.gs[0]; float lost = 1f - (g.hp + TopMen(b) * g.hpPer) / (g.men0 * g.hpPer);
                mat[c, th] = lost; row.Add($"{lost * 100:0}%");
                if (th == (int)Threat.Sappers) wallLeft = b.WallFrac(sec);
            }
            Console.WriteLine($"| {ArmyDefs.DefName[c]} | {string.Join(" | ", row)} |");
        }
        Console.WriteLine();
        // engineers vs sappers: 45 sappers at the west curtain (1,400 HP), 90 s
        float Sap(bool eng)
        {
            var a = new Army(); if (eng) a.squads.Add(new SquadRecord { id = 0, cls = DefClass.Engineer, men = 30, name = "eng" });
            var sc = new Scenario { name = "sap", keepHp = 1e9f }; sc.groups.Add(new GroupSpec { t = Threat.Sappers, section = 1, men = 45, spawnT = 0 });
            var d = Deployment.Empty(a); if (eng) d.squadSection[0] = 1;
            var b = new WallBattle(a, sc, d, null, 1) { labNoRout = true }; float first = -1;
            var m = typeof(WallBattle).GetMethod("Step", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            while (b.t < 150f) { m.Invoke(b, null); if (first < 0 && b.wall[1] <= 0f) first = b.t; }
            return first;
        }
        float sapNo = Sap(false), sapEng = Sap(true);
        Console.WriteLine($"공병 vs 파쇄병 45명(서쪽 성벽 1,400): 공병 없음 → {(sapNo < 0 ? "150초 버팀" : $"{sapNo:0}초에 틈")}, 공병 30명 → {(sapEng < 0 ? "150초 버팀" : $"{sapEng:0}초에 틈")}\n");
        Check(sapNo > 0 && (sapEng < 0 || sapEng > sapNo * 2f), "공병이 파쇄 붕괴를 2배 이상 늦춤");
        Check(mat[1, 0] > mat[2, 0] * 1.3f, "궁수 > 석궁 (사다리 보병 상대)");
        Check(mat[2, 2] > mat[1, 2] * 2f, "석궁 > 궁수 x2 (중갑 상대)");
        Check(mat[2, 1] > mat[1, 1] * 1.5f, "석궁 > 궁수 (방패 상대)");
        Check(mat[3, 3] > Math.Max(mat[1, 3], mat[2, 3]) * 3f, "끓는 기름 >> 활·석궁 (공성추 상대)");

        Console.WriteLine("\n## 3. 3전 캠페인 (사상자·지휘관 부상/전사·숙련이 다음 전투로 이어짐)\n");
        Console.WriteLine("| 정책 | 지휘관 운용 | 훈련 | 3전 전승 | 평균 승수 | 지휘관 전사 | 지휘관 부상 | 3전째 출전 지휘관 평균 | 3전째 평균 계급 |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
        var camp = new Dictionary<string, int>();
        void Camp(Policy p, CmdMode cm, bool train)
        {
            int all = 0, wins = 0, dead = 0, wnd = 0; float avail3 = 0, rank3 = 0; int reached3 = 0;
            for (uint s = 1; s <= Seeds; s++)
            {
                var a = Army.Starter();
                for (int bt = 0; bt < 3; bt++)
                {
                    if (bt == 2) { reached3++; avail3 += a.cmds.Count(x => x.Available); rank3 += (float)a.squads.Average(x => x.Rank); }
                    var r = One(a, bt, s, p, cm); dead += r.cmdKilled; wnd += r.cmdWounded;
                    if (!r.win) break; wins++; if (bt == 2) all++;
                    Bots.Between(a, train);
                }
            }
            string key = $"{p}/{cm}/{train}"; camp[key] = all;
            Console.WriteLine($"| {p} | {cm} | {(train ? "O" : "X")} | {all}/{Seeds} | {wins / (float)Seeds:0.00} | {dead} | {wnd} | {(reached3 > 0 ? avail3 / reached3 : 0):0.00} | {(reached3 > 0 ? rank3 / reached3 : 0):0.00} |");
        }
        foreach (var p in pols) Camp(p, CmdMode.Smart, true);
        Camp(Policy.Smart, CmdMode.Reckless, true);
        Camp(Policy.Smart, CmdMode.Careful, true);
        Camp(Policy.Smart, CmdMode.None, true);
        Camp(Policy.Smart, CmdMode.Smart, false);
        Console.WriteLine();
        Check(camp["Idle/Smart/True"] == 0, "캠페인: 무입력 전패");
        Check(camp["Smart/Smart/True"] > camp["Smart/None/True"], "캠페인: 지휘관 임명이 결과를 올림");
        Check(camp["Smart/Smart/True"] >= camp["Smart/Smart/False"], "캠페인: 훈련이 결과를 올리거나 유지");

        Console.WriteLine("\n## 3b. 이전 전투가 남긴 상태가 다음 전투를 바꾸는가 (오스만 대공세, Smart 배치 동일)\n");
        Console.WriteLine("| 상태 | 수비 승 | 성채 HP 평균 | 수비 손실 평균 |");
        Console.WriteLine("|---|---|---|---|");
        var st = new Dictionary<string, int>();
        void State(string label, Action<Army> prep)
        {
            int w = 0; float kh = 0, dl = 0;
            for (uint s = 1; s <= Seeds; s++) { var a = Army.Starter(); prep(a); var r = One(a, 2, s, Policy.Smart); if (r.win) w++; kh += r.keepHp; dl += r.defLost; }
            st[label] = w; Console.WriteLine($"| {label} | {w}/{Seeds} | {kh / Seeds:0} | {dl / Seeds:0} |");
        }
        State("기준: 신병, 정원 30명, 지휘관 3명", a => { });
        State("강철 성주 전사", a => a.cmds[0].state = CmdState.Dead);
        State("사수장 부상(이번 전투 불참)", a => { a.cmds[1].state = CmdState.Wounded; a.cmds[1].woundLeft = 1; });
        State("지휘관 전원 전사", a => { foreach (var c in a.cmds) c.state = CmdState.Dead; });
        State("사상자 미보충: 분대당 20명", a => { foreach (var q in a.squads) q.men = 20; });
        State("궁수·석궁 분대 전멸 후 미보충", a => { foreach (var q in a.squads) if (q.cls == DefClass.Archer || q.cls == DefClass.Crossbow) q.men = 0; });
        State("훈련 최대: 전원 고참(xp 100)", a => { foreach (var q in a.squads) q.xp = 100; });
        State("실전 경험: 전원 정예(xp 200)", a => { foreach (var q in a.squads) q.xp = 200; });
        State("고참 + 지휘관 Lv3", a => { foreach (var q in a.squads) q.xp = 100; foreach (var c in a.cmds) c.level = 3; });
        Console.WriteLine();
        int b0 = st["기준: 신병, 정원 30명, 지휘관 3명"];
        Check(st["지휘관 전원 전사"] < b0, "지휘관 전사는 다음 전투 승률을 낮춤");
        Check(st["사상자 미보충: 분대당 20명"] < b0, "미보충 사상자는 다음 전투 승률을 낮춤");
        Check(st["훈련 최대: 전원 고참(xp 100)"] >= b0 && st["실전 경험: 전원 정예(xp 200)"] >= st["훈련 최대: 전원 고참(xp 100)"], "숙련도는 승률을 올림 (신병 ≤ 고참 ≤ 정예)");

        Console.WriteLine("\n## 4. 저장/불러오기·결정성\n");
        var a1 = Army.Starter(); One(a1, 0, 3, Policy.Smart); Bots.Between(a1, true);
        string s1 = a1.Save(); string s2 = Army.Load(s1).Save();
        Check(s1 == s2, "저장 → 불러오기 → 저장 동일");
        var x1 = One(Army.Starter(), 2, 7, Policy.Smart); var x2 = One(Army.Starter(), 2, 7, Policy.Smart);
        Check(x1.time == x2.time && x1.keepHp == x2.keepHp && x1.defLost == x2.defLost, "같은 시드 두 번 실행 결과 동일");
        Console.WriteLine("\n저장 예시 (1전 후):\n```\n" + s1 + "```");

        Console.WriteLine("\n## 5. 캠페인 한 판 기록 (Smart, Reckless 지휘관, seed 4)\n");
        var a2 = Army.Starter();
        for (int bt = 0; bt < 3; bt++)
        {
            var sc = Scenarios.Make(bt, 4); var d = Bots.Deploy(Policy.Smart, a2, sc, 4, CmdMode.Reckless);
            Console.WriteLine($"### {bt + 1}전 {sc.name}: 배치 " + string.Join(", ", a2.squads.Select((q, i) => $"{q.name}({ArmyDefs.RankName[q.Rank]},{q.men}명)→{(d.squadSection[i] < 0 ? "예비" : ArmyDefs.SectionName[d.squadSection[i]])}")));
            Console.WriteLine("지휘관: " + string.Join(", ", a2.cmds.Select((c, i) => $"{c.name}[{c.state}]→{(c.Available && d.cmdSection[i] >= 0 ? ArmyDefs.SectionName[d.cmdSection[i]] : "불참")}")));
            var b = new WallBattle(a2, sc, d, new ActiveCtl(), 4); var r = b.Run(); b.Apply(r);
            Console.WriteLine($"결과: {(r.win ? "승리" : "패배")} {r.time:0}s, 성채 {r.keepHp:0}, 수비 손실 {r.defLost}, 격멸 {r.attKilled}/{r.attStart}");
            foreach (var l in r.log.Where(l => l.Contains("지휘관") || l.Contains("성주") || l.Contains("사수장") || l.Contains("축성장") || l.Contains("패주"))) Console.WriteLine("- " + l);
            if (!r.win) break; Bots.Between(a2, true); Console.WriteLine($"정비 후 금 {a2.gold}\n");
        }

        Console.WriteLine($"\n{(fails == 0 ? "ALL PASS" : fails + " FAIL")}");
        return fails == 0 ? 0 : 1;
    }

    static float TopMen(WallBattle b) { float n = b.InsideMen(); for (int s = 0; s < ArmyDefs.Sections; s++) n += b.TopAt(s); return n; }
}
