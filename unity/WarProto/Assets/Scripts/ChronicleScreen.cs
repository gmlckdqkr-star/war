using System;
using System.Collections.Generic;
using GG.Chronicle;
using UnityEngine;

// In-game grey-box screen for the hook layer (IMGUI, no art): 오늘의 공성 / 나의 세계사 / 역사 달력 / 도전 코드.
// Wiring (main battle thread): add this component to any object in the Battle scene's boot, set OnStartBattle to
// launch BattleSim with the given SiegeSetup, and call ChronicleScreen.Report(result) when the battle ends.
// Until that wiring exists, the screen still works: it shows the day, the history and codes, and "연습 전투"
// runs the headless GG.Army wall battle with a simple reference player so the record flow can be tried on a phone.
public class ChronicleScreen : MonoBehaviour
{
    public static Action<SiegeSetup> OnStartBattle;   // set by the battle code; null = headless fallback
    static ChronicleScreen inst;

    const string PrefKey = "gg.chronicle.v1";
    ChronicleState st; SiegeSetup today; int todayNo; int tab; Vector2 scroll; string codeInput = "", codeView = "", lastShare = "";
    bool visible = true; SiegeSetup running;

    void Awake()
    {
        inst = this;
        var txt = PlayerPrefs.GetString(PrefKey, "");
        try { st = txt.Length > 0 ? ChronicleState.FromText(txt) : new ChronicleState(); } catch (Exception) { st = new ChronicleState(); }
        todayNo = Daily.DayNo(DateTime.Now); today = Daily.For(todayNo);
    }

    void OnApplicationPause(bool paused) { if (paused) Save(); }
    void Save() { PlayerPrefs.SetString(PrefKey, st.ToText()); PlayerPrefs.Save(); }

    // Called by the battle when a daily/campaign battle ends.
    public static void Report(DailyResult r) { if (inst != null) inst.OnResult(r); }

    void OnResult(DailyResult r)
    {
        var setup = running; running = null; visible = true;
        if (setup != null && setup.day < 0) { st.RecordCampaign(setup.siege.id, r.held); Save(); tab = 1; return; }
        var kind = st.Record(r, Daily.DayNo(DateTime.Now)); Save();
        lastShare = (kind == RecordKind.Official || kind == RecordKind.CatchUp ? "" : "(연습 기록: 공식 기록은 그날 첫 전투)\n") + ShareCode.ShareText(r, st);
        tab = 0;
    }

    void Launch(SiegeSetup s)
    {
        running = s;
        if (OnStartBattle != null) { visible = false; OnStartBattle(s); return; }
        // headless fallback: the GG.Army wall battle with the scouting-reading reference player
        var real = ArmyAdapter.Build(s, out var vis); var a = ArmyAdapter.ArmyFor(s);
        var d = GG.Army.Bots.Deploy(GG.Army.Policy.Smart, a, vis, s.seed);
        var b = new GG.Army.WallBattle(a, real, d, new ReactiveCtl(), s.seed); var br = b.Run();
        OnResult(ArmyAdapter.ToResult(s.day, b, br, a));
    }

    void OnGUI()
    {
        if (!visible) return;
        float k = Screen.height / 720f; GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
        float w = Screen.width / k, h = 720f;
        GUILayout.BeginArea(new Rect(20, 20, w - 40, h - 40));
        GUILayout.BeginHorizontal();
        string[] tabs = { "오늘의 공성", "나의 세계사", "역사 달력", "도전 코드" };
        for (int i = 0; i < tabs.Length; i++) if (GUILayout.Toggle(tab == i, tabs[i], "Button", GUILayout.Height(48))) tab = i;
        if (GUILayout.Button("닫기", GUILayout.Width(90), GUILayout.Height(48))) visible = false;
        GUILayout.EndHorizontal();
        scroll = GUILayout.BeginScrollView(scroll);
        switch (tab)
        {
            case 0: TabToday(); break;
            case 1: TabHistory(); break;
            case 2: TabCalendar(); break;
            default: TabCode(); break;
        }
        GUILayout.EndScrollView(); GUILayout.EndArea();
    }

    void TabToday()
    {
        GUILayout.Label(Daily.Describe(today));
        var real = ArmyAdapter.Build(today, out var vis);
        GUILayout.Label("정찰 보고: " + string.Join(", ", ScoutLines(vis)));
        bool done = st.OfficialDone(todayNo);
        GUILayout.Label($"연속 {st.streak}일 (최고 {st.bestStreak}) · 만회권 {st.tokens} · 바꾼 역사 {st.timeline.Divergences}");
        if (GUILayout.Button(done ? "다시 싸우기 (연습)" : "출전 (오늘의 공식 기록)", GUILayout.Height(64))) Launch(today);
        if (lastShare.Length > 0)
        {
            GUILayout.Label(lastShare);
            if (GUILayout.Button("결과 복사", GUILayout.Height(48))) GUIUtility.systemCopyBuffer = lastShare;
        }
    }

    static List<string> ScoutLines(GG.Army.Scenario sc)
    {
        var sum = new Dictionary<string, int>();
        foreach (var g in sc.groups)
        {
            string key = GG.Army.ArmyDefs.SectionName[g.section] + " " + GG.Army.ArmyDefs.ThreatName[(int)g.t];
            sum[key] = (sum.TryGetValue(key, out var n) ? n : 0) + g.men;
        }
        var r = new List<string>(); foreach (var kv in sum) r.Add($"{kv.Key} {kv.Value}"); return r;
    }

    void TabHistory()
    {
        var tl = st.timeline;
        GUILayout.Label($"나의 세계사: {tl.Played}/{Sieges.All.Length}개 공성, 실제 역사와 다른 결과 {tl.Divergences}건");
        int next = Math.Min(st.campaignNext, Sieges.All.Length - 1);
        if (st.campaignNext < Sieges.All.Length)
        {
            var s = Daily.Campaign(next, tl, 1u);
            GUILayout.Label("다음 장:\n" + Daily.Describe(s));
            if (GUILayout.Button($"{Sieges.All[next].Title} 출전", GUILayout.Height(64))) Launch(s);
        }
        foreach (var line in tl.Story()) GUILayout.Label("· " + line);
    }

    void TabCalendar()
    {
        GUILayout.Label($"역사 달력: 금 인장 {st.SealCount(Seal.Gold)} · 은 이상 {st.SealCount(Seal.Silver)} / {Sieges.All.Length}");
        foreach (var s in Sieges.All)
        {
            st.seals.TryGetValue(s.id, out var seal);
            string mark = seal == Seal.Gold ? "[금]" : seal == Seal.Silver ? "[은]" : "[  ]";
            GUILayout.Label($"{mark} {s.month}/{s.day}{(s.approx ? "*" : "")}  {s.Title}  (역사: {(s.histFell ? "함락" : "사수")} / 나: {Res(st.timeline.res[s.id])})");
        }
        GUILayout.Label("* 날짜는 음력·율리우스력 환산 또는 긴 공성의 대표일 (출시 전 사실 확인 필요)");
    }

    static string Res(Outcome o) => o == Outcome.Held ? "사수" : o == Outcome.Fell ? "함락" : "-";

    void TabCode()
    {
        GUILayout.Label("친구의 도전 코드를 넣으면 그 결과를 보고, 같은 날의 공성에 도전할 수 있습니다. 놓친 날이고 만회권이 있으면 그날 기록이 채워집니다.");
        codeInput = GUILayout.TextField(codeInput, 20, GUILayout.Height(48));
        if (GUILayout.Button("확인", GUILayout.Height(48)))
        {
            var r = ShareCode.Decode(codeInput);
            codeView = r == null ? "코드가 올바르지 않습니다." : ShareCode.ShareText(r, null);
        }
        if (codeView.Length > 0)
        {
            GUILayout.Label(codeView);
            var r = ShareCode.Decode(codeInput);
            if (r != null && GUILayout.Button("같은 공성 도전", GUILayout.Height(56)))
            {
                Launch(Daily.For(r.day));
            }
        }
    }
}
