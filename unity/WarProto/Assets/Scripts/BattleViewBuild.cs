using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

// Gate 5: the day is the lord's view too. No screen from above: he rides about his land and where he stops, big buttons
// come up for what can be done there: on open ground (a 16 m square of the grid) the three buildings of the army; at a
// work's plot, build or raise the work; at one of his buildings, raise it (better arms); at the keep, his own level and
// armour. WAVE NOW at the top right. Over every squad: what it is doing (guarding, with the lord, fighting, charging, going back).
public partial class BattleView
{
    int ctx, ctxK; float movingT; float2 ctxCell;   // ctx: 0 riding, 1 open ground, 2 ground he cannot build on, 3 a plot, 4 a building, 5 the keep
    static readonly string[] CellWhyTxt = { "", "too far out", "too close to the wall", "too close to the keep", "a work's plot", "the gate road", "another building" };
    static readonly float2 GuideCell = float2(40f, 208f);

    float BtnH => max(64 * Ui, Mm(11f));
    Rect CtxPanel { get { float w = min(Screen.width * .52f, 600 * Ui); return new Rect((Screen.width - w) * .5f, CardsTop - BtnH - 40 * Ui, w, BtnH + 34 * Ui); } }
    Rect CtxBtn(int k, int n) { var p = CtxPanel; float gap = 6 * Ui, w = (p.width - 12 * Ui - gap * (n - 1)) / n; return new Rect(p.x + 6 * Ui + k * (w + gap), p.yMax - BtnH - 6 * Ui, w, BtnH); }
    Rect WaveNowR => DayBtnR(0);

    void PrepCtx()
    {
        ctx = 0; if (sim == null || sim.lordU < 0 || sim.LordDown) return;
        if (sim.lordSpeed > 1.2f) movingT = sim.time;
        if (sim.time - movingT < .25f) return;
        float2 p = sim.LordPos, ah = p + sim.LordFwd * 13f;   // the square ahead of him: he sees it, and what goes up there
        for (int k = 0; k < Realm.Plots; k++) if (distance(p, Realm.PlotPos[k]) < 16f || distance(ah, Realm.PlotPos[k]) < 10f) { ctx = 3; ctxK = k; return; }
        int b = Realm.BldAt(camp, p, 9f); if (b < 0) b = Realm.BldAt(camp, ah, 10f); if (b >= 0) { ctx = 4; ctxK = b; return; }
        ctxCell = Realm.Snap(p); int why = Realm.CellWhy(camp, ctxCell);   // gate 5b: the square he stands on (seen from above)
        if (why != 0) { var c2 = Realm.Snap(ah); int w2 = Realm.CellWhy(camp, c2); if (w2 == 0) { ctxCell = c2; why = 0; } }
        if (why == 0) { ctx = 1; return; }   // open ground comes first, even close by the keep
        if (distance(p, float2(W.KeepX, W.KeepZ)) < 34f) { ctx = Unlock >= 2 ? 5 : 0; return; }
        ctx = 2; ctxK = why;
    }

    // the day's screen in the lord's view (over LordGui)
    void PrepHud()
    {
        float U = Ui, W0 = Screen.width; var c = camp;
        PrepCtx();
        // top: the clock and the stores
        Fill(new Rect(W0 * .24f, 0, W0 * .5f, 52 * U), new Color(0, 0, 0, .6f));
        Lb(new Rect(0, 0, W0, 28 * U), $"<b>WAVE {c.battle}/{Realm.Waves} — {(GuideOn ? "<color=#ffd34a>no time limit</color>" : $"NEXT WAVE IN <color=#ffd34a>{Mss(c.prepLeft)}</color>")}</b>", stBig2);
        string R(string n, int v, float rate, string col) => $"<color={col}>{n} {v}</color><size={(int)(10 * U)}> (+{rate * 60:0}/min)</size>";
        Lb(new Rect(0, 26 * U, W0, 24 * U), $"<b>{R("GOLD", c.gold, Realm.KindRate(c, Realm.Mine), "#ffd34a")}   {R("FOOD", c.food, Realm.KindRate(c, Realm.Farm), "#9fe08a")}   {R("WOOD", c.wood, Realm.KindRate(c, Realm.Lumber), "#e0a060")}   {R("STONE", c.stone, Realm.KindRate(c, Realm.Quarry), "#c8c8d0")}   ARMY {c.blds.Count}/{Realm.MaxBlds(c)}</b>", stBig2);
        int raid = 0; for (int k = 0; k < sim.plundered.Length; k++) if (sim.plundered[k]) raid++;
        if (raid > 0) Lb(new Rect(0, 52 * U, W0, 22 * U), $"<color=#ff8070><b>raiders at {raid} of your works</b></color>", stBig2);
        Fill(LangR, new Color(.2f, .2f, .25f, .9f)); GUI.Label(LangR, Loc.Ko ? "English" : "한국어", stTag);
        Fill(GuideR, guideReplay ? new Color(.85f, .62f, .15f, .9f) : new Color(.2f, .2f, .25f, .9f)); GUI.Label(GuideR, Loc.T("HOW TO PLAY"), stTag);
        Fill(WaveNowR, new Color(.6f, .15f, .12f, .92f)); Lb(WaveNowR, $"<b>WAVE NOW ▶</b>\n<size={(int)(10 * U)}>{(GuideOn ? "when you are ready" : "skip the wait")}</size>", stBig2);
        // the buildings on the ground: name, level, men
        foreach (var b in c.blds)
        {
            var sp = Scr(Realm.BldPos(b), 11f); if (sp.x < -999) continue;
            int g = Realm.SquadOf(c, c.blds.IndexOf(b)); string men = g >= 0 ? $"{c.squads[g].men}/{c.squads[g].size}" : "";
            var r = new Rect(sp.x - 66 * U, sp.y - 18 * U, 132 * U, 34 * U); Fill(r, new Color(.08f, .12f, .25f, .8f));
            Lb(r, $"<b>{Realm.BldName[b.kind]} Lv{b.lvl}</b>\n<size={(int)(9 * U)}>{LordCampaign.TypeName[Realm.BldTroopOf(b.kind, b.lvl)]} {men}</size>", stTag);
        }
        GridMarks();
        // what can be done where he stands
        var p = CtxPanel;
        if (ctx == 0) { if (c.battle <= 2) Lb(new Rect(p.x, p.yMax - 26 * U, p.width, 24 * U), "<color=#ffe27a>stop on open ground to build</color>", stBig2); }
        else
        {
            Fill(p, new Color(0, 0, 0, .62f));
            var tr = new Rect(p.x, p.y + 2 * U, p.width, 28 * U);
            if (ctx == 1)
            {
                Lb(tr, $"<b>OPEN GROUND</b>  <size={(int)(10 * U)}>{(Realm.Outside(ctxCell) ? "outside the walls: 10 more men, but raiders come for it" : "inside the walls: safe; bows go up on the wall walk")}</size>", stBig2);
                for (int k = 0; k < Realm.BldKinds; k++)
                {
                    var r = CtxBtn(k, 3); var cost = Realm.BldCost(c, k); bool can = cost.gold >= 0 && Realm.Can(c, cost);
                    Fill(r, can ? BldCol(k) : new Color(.25f, .25f, .25f, .85f));
                    Lb(r, $"<b>{Realm.BldName[k]}</b>\n<size={(int)(10 * U)}>{LordCampaign.TypeName[Realm.BldTroopOf(k, 1)]}\n{(cost.gold == -2 ? $"max {Realm.MaxBlds(c)} buildings now" : Cost(cost))}</size>", stBig2);
                }
            }
            else if (ctx == 2) Lb(new Rect(p.x, p.y, p.width, p.height), $"<b>cannot build here:</b> {Loc.T(CellWhyTxt[ctxK])}", stBig2);
            else if (ctx == 3)
            {
                int k = ctxK; float rate = Realm.RateOf(c, k) * 60f;
                Lb(tr, $"<b>{Realm.PlotName(k)}</b> ({Realm.RingName[Realm.Ring(k)]} x{Realm.PlotRich[k]:0.0})  " + (c.prod[k] > 0 ? $"Lv{c.prod[k]}  +{rate:0}/min" + (c.prodHp[k] < .999f ? $"  <color=#ff8070>{c.prodHp[k] * 100:0}%</color>" : "") : "<size=" + (int)(10 * U) + ">empty: put a work here</size>"), stBig2);
                var r = CtxBtn(0, 1); var mend = Realm.MendCost(c, k); var pc = Realm.ProdCost(c, k);
                string what = mend.gold >= 0 ? $"MEND  {Cost(mend)}" : pc.gold == -1 ? "needs a stronger castle" : pc.gold == -2 ? $"no room for another work ({Realm.Works(c)}/{Realm.MaxWorks(c)})" : (c.prod[k] == 0 ? "BUILD" : $"RAISE TO Lv{c.prod[k] + 1}") + $"  {Cost(pc)}";
                Fill(r, new Color(.25f, .45f, .25f, .92f)); Lb(r, $"<b>{what}</b>", stBig2);
            }
            else if (ctx == 4)
            {
                var b = c.blds[ctxK]; int g = Realm.SquadOf(c, ctxK);
                Lb(tr, $"<b>{Realm.BldName[b.kind]} Lv{b.lvl}</b>  " + (g >= 0 ? $"{LordCampaign.TypeName[c.squads[g].typ]} {c.squads[g].men}/{c.squads[g].size}" : ""), stBig2);
                var r = CtxBtn(0, 1); var up = Realm.BldUpCost(c, ctxK);
                Fill(r, up.gold < 0 ? new Color(.25f, .25f, .25f, .85f) : BldCol(b.kind));
                Lb(r, up.gold < 0 ? "<b>at its best</b>" : $"<b>RAISE → {LordCampaign.TypeName[Realm.BldTroopOf(b.kind, b.lvl + 1)]}</b>\n<size={(int)(10 * U)}>{Cost(up)}  ·  {LordCampaign.TypeInfo[Realm.BldTroopOf(b.kind, b.lvl + 1)]}</size>", stBig2);
            }
            else if (ctx == 5)
            {
                Lb(tr, "<b>THE KEEP</b>", stBig2);
                if (Unlock < 2) Lb(new Rect(p.x, p.y + 30 * U, p.width, p.height - 30 * U), "the lord's level and armour open from wave 2", stBig2);
                else
                {
                    int h = Realm.HeroCost(c); var r0 = CtxBtn(0, 2); Fill(r0, new Color(.55f, .4f, .12f, .92f));
                    Lb(r0, h < 0 ? "<b>the lord is at his best</b>" : $"<b>LORD Lv{c.heroLvl + 1}</b>\n<size={(int)(10 * U)}>HP and sword · {h} gold</size>", stBig2);
                    byte at = ArmourNext(); var r1 = CtxBtn(1, 2); Fill(r1, new Color(.35f, .38f, .45f, .92f));
                    Lb(r1, at == 255 ? "<b>armour: nothing to buy</b>" : $"<b>ARMOUR</b>\n<size={(int)(10 * U)}>{LordCampaign.TypeName[at]} +25 % HP · {LordCampaign.ArmourCost(c, at)} gold</size>", stBig2);
                }
            }
        }
        if (Time.time - dayNoteT < 2.5f) Lb(new Rect(0, CtxPanel.y - 34 * U, W0, 30 * U), $"<b>{dayNote}</b>", stBig2);
        GuideDayLord();
    }

    // a price in the player's words, put together here (the table's short patterns would shuffle a long English list)
    static string Cost(Realm.Price p)
    {
        var l = new System.Collections.Generic.List<string>();
        if (p.gold > 0) l.Add($"{Loc.T("GOLD")} {p.gold}"); if (p.food > 0) l.Add($"{Loc.T("FOOD")} {p.food}"); if (p.wood > 0) l.Add($"{Loc.T("WOOD")} {p.wood}"); if (p.stone > 0) l.Add($"{Loc.T("STONE")} {p.stone}");
        return string.Join(" · ", l);
    }

    static Color BldCol(int k) => k == 0 ? new Color(.25f, .4f, .7f, .92f) : k == 1 ? new Color(.55f, .45f, .15f, .92f) : new Color(.65f, .3f, .15f, .92f);

    byte ArmourNext()
    {
        foreach (var g in camp.squads) if (!g.guard && LordCampaign.ArmourCost(camp, g.typ) >= 0) return g.typ;
        return 255;
    }

    // the grid round the lord: a dot on each square he could build on, the one he stands on outlined
    void GridMarks()
    {
        if (sim.lordU < 0) return;
        float2 lp = sim.LordPos, c0 = Realm.Snap(lp);
        for (int i = -3; i <= 3; i++)
            for (int j = -3; j <= 3; j++)
            {
                float2 cell = c0 + float2(i, j) * Realm.CellSz; if (distance(cell, lp) > 52f || Realm.CellWhy(camp, cell) != 0) continue;
                var sp = Scr(cell, .3f); if (sp.x < -999) continue;
                Disc(sp, 4 * Ui, new Color(.6f, 1f, .6f, .55f));
            }
        if (ctx == 1 || ctx == 2) Square(ctxCell, ctx == 1 ? new Color(.5f, 1f, .5f, .9f) : new Color(1f, .4f, .3f, .9f), 3 * Ui);
    }
    void Square(float2 c, Color col, float w)
    {
        float h = Realm.CellSz * .5f - .5f;
        var a = Scr(c + float2(-h, -h), .3f); var b = Scr(c + float2(h, -h), .3f); var d = Scr(c + float2(h, h), .3f); var e = Scr(c + float2(-h, h), .3f);
        if (a.x < -999 || b.x < -999 || d.x < -999 || e.x < -999) return;
        Line(a, b, w, col); Line(b, d, w, col); Line(d, e, w, col); Line(e, a, w, col);
    }

    bool PrepPress(Vector2 gp)
    {
        var c = camp;
        if (LangR.Contains(gp)) { LangToggle(); return true; }
        if (GuideR.Contains(gp)) { guideReplay = !guideReplay; guideStep = 0; return true; }
        if (WaveNowR.Contains(gp)) { camp.prepLeft = 0; RealmStartWave(); return true; }
        PrepCtx();
        if (ctx == 1)
            for (int k = 0; k < Realm.BldKinds; k++)
            {
                if (!CtxBtn(k, 3).Contains(gp)) continue;
                var cost = Realm.BldCost(c, k);
                if (cost.gold == -2) Note($"the castle allows {Realm.MaxBlds(c)} buildings now (more from waves 4 and 7)");
                else if (Realm.Build(c, k, ctxCell)) { guideStep = 1; if (distance(sim.LordPos, ctxCell) < 9f) { sim.LordNudge(ctxCell + float2(0, -14f)); camInit = false; } RealmNote($"{Realm.BldName[k]} built: its men muster at dusk"); CastleDress(true); }
                else Note($"not enough ({Realm.Str(cost)})");
                return true;
            }
        if (ctx == 3 && CtxBtn(0, 1).Contains(gp))
        {
            int k = ctxK; var mend = Realm.MendCost(c, k);
            if (mend.gold >= 0) { if (Realm.Mend(c, k)) RealmNote(Realm.PlotName(k) + " mended"); else Note($"not enough ({Realm.Str(mend)})"); }
            else { var p = Realm.ProdCost(c, k); if (p.gold == -1) Note("needs a stronger castle"); else if (p.gold == -2) Note($"no room for another work ({Realm.Works(c)}/{Realm.MaxWorks(c)}): a stronger castle allows more"); else if (Realm.BuildProd(c, k)) { RealmNote($"{Realm.PlotName(k)} Lv{c.prod[k]}"); CastleDress(true); } else Note($"not enough ({Realm.Str(p)})"); }
            return true;
        }
        if (ctx == 4 && CtxBtn(0, 1).Contains(gp))
        {
            var up = Realm.BldUpCost(c, ctxK);
            if (up.gold < 0) Note("it is at its best");
            else if (Realm.BldUp(c, ctxK)) { RealmNote($"{Realm.BldName[c.blds[ctxK].kind]} Lv{c.blds[ctxK].lvl}"); CastleDress(true); }
            else Note($"not enough ({Realm.Str(up)})");
            return true;
        }
        if (ctx == 5 && Unlock >= 2)
        {
            if (CtxBtn(0, 2).Contains(gp)) { int h = Realm.HeroCost(c); if (h < 0) Note("the lord is at his best"); else if (Realm.Hero(c)) RealmNote($"the lord: level {c.heroLvl}"); else Note($"not enough gold ({h})"); return true; }
            if (CtxBtn(1, 2).Contains(gp)) { byte at = ArmourNext(); if (at == 255) Note("best armour already"); else if (LordCampaign.Armour(c, at)) RealmNote($"{LordCampaign.TypeName[at]} armoured"); else Note($"not enough gold ({LordCampaign.ArmourCost(c, at)})"); return true; }
        }
        if (ctx != 0 && CtxPanel.Contains(gp)) return true;
        return false;
    }

    // over each of our squads near the lord: what it is doing now
    static readonly string[] IntentTxt = { "GUARD", "WITH YOU", "FIGHTING", "CHARGE", "BACK" };
    static readonly Color[] IntentCol = { new Color(.3f, .5f, .3f, .85f), new Color(.2f, .4f, .85f, .9f), new Color(.85f, .3f, .15f, .9f), new Color(1f, .7f, .1f, .95f), new Color(.4f, .4f, .4f, .85f) };
    void IntentMarks()
    {
        if (sim == null || sim.intent == null || sim.lordU < 0) return;
        float U = Ui; float2 lp = sim.LordPos;
        for (int s = 0; s < sim.S; s++)
        {
            var q = sim.sq[s];
            if (q.team != 1 || q.alive == 0 || q.wall != 0 || q.horn != 0 || s == sim.lordSq || q.cls == (byte)Cls.Crew || distance(q.centroid, lp) > 110f) continue;
            int it = s == sim.guardSq ? (q.order == (byte)Ord.Attack ? 2 : 1) : q.order == (byte)Ord.Rout ? -1 : sim.intent[s];
            if (it < 0) continue;
            var sp = Scr(q.centroid, 6f); if (sp.x < -999 || sp.y < 150 * U) continue;   // never over the top bars and the guide
            var r = new Rect(sp.x - 34 * U, sp.y - 10 * U, 68 * U, 18 * U);
            if (OnButton(r)) continue;   // gate 5b: never over a button
            Fill(r, IntentCol[it]); Lb(r, $"<b>{IntentTxt[it]}</b> <size={(int)(8 * U)}>{q.alive}</size>", stTag);
        }
    }

    // the first run in the day's lord view: ride to the glowing square, stop, build the barracks, start the wave
    void GuideDayLord()
    {
        if (!GuideOn || dayStage != 2) return;
        var c = camp;
        bool built = guideReplay ? guideStep == 1 : c.blds.Count > 0;
        if (built) { GuideBar("STEP 3/5 — press WAVE NOW: night falls and you lead them out"); Pulse(WaveNowR); Arrow(new Vector2(WaveNowR.center.x, WaveNowR.y)); return; }
        if (ctx == 1 && distance(ctxCell, GuideCell) < 1f) { GuideBar("STEP 2/5 — press BARRACKS: its spearmen guard this ground and ride with you"); Pulse(CtxBtn(0, 3)); return; }
        GuideBar("STEP 1/5 — touch the left side and drag: ride onto the glowing square and let go");
        Pulse(new Rect(StickBase.x - StickRad, StickBase.y - StickRad, StickRad * 2, StickRad * 2));
        float t = .5f + .5f * Mathf.Sin(Time.time * 6f);
        Square(GuideCell, new Color(1f, .85f, .2f, .5f + .5f * t), 5 * Ui);
        var sp = Scr(GuideCell, 4f); if (sp.x > -999) Arrow(sp);
    }
}
