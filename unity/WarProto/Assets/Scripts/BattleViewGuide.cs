using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

// Gate 4b: the first run. On the first wave of a new chapter (camp.guide == 0) the preparation stops its clock and shows
// one thing to do at a time, with a pulsing frame round what to tap: build a work on a plot, start the wave; then in the
// night: ride with the stick, call the squads (ALL FOLLOW) or charge. The other buttons open over the next waves
// (wave 1: plots and the wave; wave 2: the castle, recruits, the lord; wave 3: everything). HOW TO PLAY replays it.
public partial class BattleView
{
    static bool guideReplay;                         // HOW TO PLAY pressed: show the steps again (this preparation and its wave)
    static int works0 = -1;                          // the works a new chapter starts with
    float2 guideLord0; bool guideMoved, guideCalled; float guideDoneT = -1f;

    bool GuideOn => camp != null && camp.mode == 2 && (guideReplay || (camp.guide == 0 && camp.battle == 1));
    int Unlock => camp == null || guideReplay ? 99 : camp.battle;
    bool DayBtnOpen(int k) => k == 3 || Unlock >= 3 || (Unlock >= 2 && k <= 1);
    bool SitesOpen => Unlock >= 2;
    Rect GuideR => new Rect(LangR.x - 106 * Ui, 4 * Ui, 100 * Ui, max(22 * Ui, Mm(7.8f)));
    Rect GuideBarR => new Rect(Screen.width * .2f, (RealmWave ? 112f : realmPrepView ? 78f : 64f) * Ui, Screen.width * .6f, 34 * Ui);

    int Works0 { get { if (works0 < 0) works0 = Realm.Works(Realm.New()); return works0; } }

    // a pulsing frame round what to tap, and an arrow pointing down at it
    void Pulse(Rect r)
    {
        float t = .5f + .5f * Mathf.Sin(Time.time * 7f), w = (3f + 3f * t) * Ui; var c = new Color(1f, .85f, .2f, .6f + .4f * t);
        r = new Rect(r.x - w - 2 * Ui, r.y - w - 2 * Ui, r.width + 2 * w + 4 * Ui, r.height + 2 * w + 4 * Ui);
        Fill(new Rect(r.x, r.y, r.width, w), c); Fill(new Rect(r.x, r.yMax - w, r.width, w), c);
        Fill(new Rect(r.x, r.y, w, r.height), c); Fill(new Rect(r.xMax - w, r.y, w, r.height), c);
    }
    void Arrow(Vector2 tip)
    {
        float b = 10f * Ui * Mathf.Sin(Time.time * 6f);
        var c = new Color(1f, .85f, .2f, .95f);
        Line(new Vector2(tip.x, tip.y - 70 * Ui + b), new Vector2(tip.x, tip.y - 8 * Ui + b), 8 * Ui, c);
        Line(new Vector2(tip.x - 16 * Ui, tip.y - 26 * Ui + b), new Vector2(tip.x, tip.y - 6 * Ui + b), 7 * Ui, c);
        Line(new Vector2(tip.x + 16 * Ui, tip.y - 26 * Ui + b), new Vector2(tip.x, tip.y - 6 * Ui + b), 7 * Ui, c);
    }
    void GuideBar(string s)
    {
        spGuide = s;
        var r = GuideBarR; Fill(r, new Color(.05f, .04f, .02f, .88f)); Fill(new Rect(r.x, r.yMax - 3 * Ui, r.width, 3 * Ui), new Color(1f, .85f, .2f));
        Lb(r, $"<b><size={(int)(14 * Ui)}><color=#ffe27a>{s}</color></size></b>", stBig2);
    }

    // the preparation's steps (over RealmGui, dayStage 2)
    void GuideDayGui()
    {
        if (!GuideOn || dayStage != 2 || dayForm) return;
        var c = camp;
        if (Realm.Works(c) <= Works0 && !guideReplay || guideReplay && guideStep == 0)
        {
            if (daySite >= 10 && c.prod[daySite - 10] == 0) { GuideBar("STEP 2/4 — press BUILD"); Pulse(WorkBtnR); return; }
            GuideBar("STEP 1/4 — tap a grey plot outside the wall to put a work there");
            int best = -1; float bd = 1e9f;
            for (int k = 0; k < Realm.Plots; k++)
            {
                if (c.prod[k] > 0 || ProdSiteR(k).width <= 0) continue;
                Pulse(ProdSiteR(k));
                float d = distance(Realm.PlotPos[k], float2(0, 120f)); if (d < bd) { bd = d; best = k; }
            }
            if (best >= 0) Arrow(new Vector2(ProdSiteR(best).center.x, ProdSiteR(best).y));
            return;
        }
        GuideBar("STEP 3/4 — press WAVE NOW: night falls and you ride out as the lord");
        Pulse(DayBtnR(3)); Arrow(new Vector2(DayBtnR(3).center.x, DayBtnR(3).y));
    }
    int guideStep;   // replay: 0 build, 1 the wave (a replay does not need a new work)

    // the night's steps (over LordGui)
    void GuideNightGui()
    {
        if (!GuideOn || !RealmWave || sim == null || sim.lordU < 0 || lordBot >= 0 || sim.outcome != 0) return;
        if (sim.time < .1f) guideLord0 = sim.LordPos;
        if (!guideMoved && distance(sim.LordPos, guideLord0) > 20f) guideMoved = true;
        if (!guideMoved) { GuideBar("STEP 4/5 — touch the left side and drag: the lord rides that way"); Pulse(new Rect(StickBase.x - StickRad, StickBase.y - StickRad, StickRad * 2, StickRad * 2)); return; }
        if (!guideCalled) { GuideBar("STEP 5/5 — ALL FOLLOW forms the squads round you · CHARGE sends them all at the foe"); Pulse(FollowR); Pulse(ChargeR); return; }
        if (guideDoneT < 0) guideDoneT = Time.time;
        if (Time.time - guideDoneT < 5f) GuideBar("Hold the castle until dawn. Break all three attacks to win the wave");
    }
}
