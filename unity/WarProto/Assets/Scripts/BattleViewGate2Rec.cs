using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

// Gate 2 video (-warDemo gate2 -warRecord dir): night 1 is played off camera by the bot (no building), then
// the day: report, a perk, the palisade rebuilt in stone, a tower, a squad set at the gate; the night: the tactical
// view (a drawn path, a wider line), the lord's fight (banner, war cry, a champion), and the formations from above.
public partial class BattleView
{
    bool tacNoSlow;   // the video's last shot: the tactical view at full speed

    IEnumerator Finger(Vector2 p) { demoFinger = p; demoFingerT = Time.time; yield return Wait(.35f); }

    // a new sim in this scene (the game reloads the scene instead)
    void Rebegin(CampaignState c)
    {
        OnDestroy(); defSquads.Clear(); ack.Clear(); tsel.Clear(); duelSeen.Clear();
        Begin(c);
        camYaw = degrees(sim.lordYaw); sim.lordTank = true;
        lastImpacts = sim.lordImpacts; lastKnocks = sim.lordKnocks; lastBump = sim.lordBump; lastChargeId = sim.chargeId;
    }

    IEnumerator Gate2Record()
    {
        var c = LordCampaign.New();
        var b1 = new BattleSim { lordMode = true }; b1.Build(1f, seed * 10u + 1u, c);
        while (b1.outcome == 0 && b1.time < 330f) { b1.LordBot(2); b1.Step(.05f); }
        LordCampaign.AfterNight(c, b1); b1.Dispose();
        LordCampaignOpen(c, false);
        tacPivot = tacPv = float3(0, 0, 192); tacDist = tacDv = 215f;
        Time.captureFramerate = 30;
        if (recDir != "") { Directory.CreateDirectory(recDir); StartCoroutine(Capture()); }
        // ---- A: the day ----
        yield return Wait(1.8f);
        yield return Finger(DayCenterBtn.center); DayPress(DayCenterBtn.center);
        yield return Wait(1.5f);
        if (dayStage == 1) { yield return Finger(PerkR(0).center); DayPress(PerkR(0).center); }
        yield return Wait(.8f);
        foreach (var site in new[] { LordCampaign.Site.Wall, LordCampaign.Site.TowerEast, LordCampaign.Site.Barracks })
        {
            int k = (int)site;
            if (LordCampaign.Cost(camp, k) < 0 || LordCampaign.Cost(camp, k) > camp.gold) continue;
            if (site == LordCampaign.Site.Wall) { tacPivot = float3(-30f, 0, 186f); tacDist = 70f; yield return Wait(2.2f); }   // close on the palisade
            yield return Wait(.2f);
            var sr = siteR[k]; if (sr.width <= 0) continue;
            yield return Finger(sr.center); DayPress(sr.center);
            yield return Wait(.8f);
            yield return Finger(SiteBuildR.center); DayPress(SiteBuildR.center);
            yield return Wait(site == LordCampaign.Site.Wall ? 2.4f : 1.6f);
            if (site == LordCampaign.Site.Wall) { daySite = -1; tacPivot = float3(20f, 0, 192f); tacDist = 200f; yield return Wait(1.4f); }
        }
        daySite = -1;
        RefreshCards();
        if (cards.Count > 0)
        {
            yield return Finger(CardR(0).center); tsel.Clear(); tsel.Add(cards[0]);
            yield return Wait(.6f);
            var at = float2(W.GateX, W.WallZ + 13f);
            yield return Finger(Scr(at, 0)); TacSend(at, float2(0, -1));
            yield return Wait(1.2f); tsel.Clear();
        }
        yield return Finger(DayBtnR(3).center);
        yield return Wait(.4f);
        // ---- B: the night, from above at a quarter speed ----
        day = false; Rebegin(camp); CastleDress(false);
        TacToggle(true); tacK = 1f; tacPivot = tacPv = float3(W.GateX - 10f, 0, 200f); tacDist = tacDv = 150f;
        RefreshCards();
        yield return Wait(.8f);
        if (cards.Count > 2)
        {
            yield return Finger(CardR(1).center); tsel.Add(cards[1]);
            yield return Finger(CardR(2).center); tsel.Add(cards[2]);
            float2 c0 = (sim.sq[cards[1]].centroid + sim.sq[cards[2]].centroid) * .5f, c1 = float2(W.GateX + 25f, W.WallZ + 18f), c2 = float2(W.GateX - 4f, W.WallZ + 9f);
            tpath.Clear();
            for (int j = 0; j <= 24; j++)
            {   // a curved line drawn with the finger
                float t = j / 24f; float2 p = (1 - t) * (1 - t) * c0 + 2 * (1 - t) * t * c1 + t * t * c2;
                tpath.Add(p); demoFinger = Scr(p, 0); demoFingerT = Time.time; yield return Wait(.04f);
            }
            TacSendPath(new List<float2>(tpath)); tpath.Clear();
            yield return Wait(1.8f);
            tsel.Clear(); yield return Finger(CardR(0).center); tsel.Add(cards[0]);
            yield return Finger(TacBtnR(3, 6).center); TacButton(3);
            yield return Finger(TacBtnR(3, 6).center); TacButton(3);
            yield return Wait(2.2f); tsel.Clear();
        }
        // ---- C: the lord's fight: fast-forward (not recorded) to a champion, then the banner and the war cry ----
        yield return Finger(TacR.center); TacToggle(false); lordBot = 2;
        recPause = true;
        bool Near() { for (int w = 0; w < 3; w++) if (ChampAlive(w) && distance(sim.u[sim.champU[w]].pos.xz, sim.LordPos) < 34f) return true; return false; }
        while (sim.outcome == 0 && sim.time < 230f && !Near()) { for (int k = 0; k < 40; k++) { sim.LordBot(2); sim.Step(.05f); } yield return null; }
        lastImpacts = sim.lordImpacts; lastKnocks = sim.lordKnocks; lastBump = sim.lordBump; lastChargeId = sim.chargeId;
        camYaw = degrees(sim.lordYaw);
        yield return null; recPause = false;
        yield return Finger(FlagR.center); DoFlag();
        yield return Wait(4.5f);
        yield return Finger(RallyR.center); DoRally();
        yield return Wait(8f);
        // ---- D: the formations from above ----
        tacNoSlow = true; TacToggle(true); tacPivot = float3(sim.LordPos.x, 0, sim.LordPos.y + 10f); tacDist = 115f;
        RefreshCards();
        if (cards.Count > 1) { tsel.Add(cards[1]); var q = sim.sq[cards[1]]; TacMove(q.centroid + float2(0, -30f)); }
        while (recFrame < 1350 && recDir != "") yield return null;
        if (recDir == "") yield return Wait(4f);
        Quit();
    }

    void TacMove(float2 at) { TacSend(at, float2(0, -1)); }

    // Gate 2b video (-warDemo gate2b -warRecord dir), 30 s in Korean. Off camera: night 1 by the bot, then (demo money)
    // the stone wall and the barracks. On camera: the day's report, the outer wall going up (the last troops unlock), the
    // troops panel, the hunters retrained as crossbows, boiling oil and a ballista formed; then the night from the wall:
    // oil on the ladders at the gate, bolts at the siege tower; the lord's view to close.
    IEnumerator Gate2bRecord()
    {
        var c = LordCampaign.New();
        var b1 = new BattleSim { lordMode = true }; b1.Build(1f, seed * 10u + 1u, c);
        while (b1.outcome == 0 && b1.time < 330f) { b1.LordBot(2); b1.Step(.05f); }
        LordCampaign.AfterNight(c, b1); b1.Dispose();
        c.gold += 2600;                                                       // demo money, so one day shows every step
        LordCampaign.Build(c, (int)LordCampaign.Site.Wall); LordCampaign.Build(c, (int)LordCampaign.Site.Barracks);
        if (c.offer.Length > 0) LordCampaign.Take(c, c.offer[0]);
        c.results.Clear();                                                    // open on the building, not the report
        LordCampaignOpen(c, false);
        tacPivot = tacPv = float3(0, 0, 192); tacDist = tacDv = 215f;
        Time.captureFramerate = 30;
        if (recDir != "") { Directory.CreateDirectory(recDir); StartCoroutine(Capture()); }
        yield return Wait(1.2f);
        // ---- the outer wall: the last troops unlock ----
        int wk = (int)LordCampaign.Site.Wall;
        tacPivot = float3(-20f, 0, 182f); tacDist = 90f;
        if (siteR[wk].width > 0) { yield return Finger(siteR[wk].center); DayPress(siteR[wk].center); }
        yield return Wait(1.2f);
        yield return Finger(SiteBuildR.center); DayPress(SiteBuildR.center);
        yield return Wait(1.6f);
        daySite = -1; tacPivot = float3(20f, 0, 196f); tacDist = 175f;
        // ---- the troops panel ----
        yield return Finger(DayBtnR(4).center); DayPress(DayBtnR(4).center);
        yield return Wait(2.2f);
        RefreshCards();
        int hk = -1; for (int k = 0; k < cards.Count; k++) if (sim.sq[cards[k]].typ == (byte)Tp.Hunter) hk = k;
        if (hk >= 0)
        {
            yield return Finger(CardR(hk).center); tsel.Clear(); tsel.Add(cards[hk]);
            yield return Wait(1.0f);
            int xb = System.Array.IndexOf(LordCampaign.Roster, (byte)Tp.Crossbow);
            yield return Finger(FormR(xb).center); DayPress(FormR(xb).center);
            yield return Wait(1.6f);
        }
        foreach (var t in new[] { Tp.Oil, Tp.Ballista })
        {
            tsel.Clear();
            int k = System.Array.IndexOf(LordCampaign.Roster, (byte)t);
            yield return Finger(FormR(k).center); DayPress(FormR(k).center);
            tacPivot = float3(40f, 0, 190f); tacDist = 150f;
            yield return Wait(1.5f);
        }
        dayForm = false;
        yield return Wait(.8f);
        yield return Finger(DayBtnR(3).center);
        yield return Wait(.3f);
        // ---- the night: fast-forward (not recorded) until the oil is poured, then look there ----
        day = false; Rebegin(camp); CastleDress(false);
        TacToggle(true); tacK = 1f; tacNoSlow = true; lordBot = 2;
        recPause = true;
        while (sim.outcome == 0 && sim.time < 200f && sim.oilPours == 0) { for (int k = 0; k < 20; k++) { sim.LordBot(2); sim.Step(.05f); } yield return null; }
        float2 pourAt = sim.pours.Count > 0 ? sim.pours[sim.pours.Count - 1].at : float2(W.GateX, W.WallZ - 3.5f);   // the oil crew stands over the east ladders
        tacPivot = tacPv = float3(pourAt.x, 0, pourAt.y - 4f); tacDist = tacDv = 58f;
        yield return null; recPause = false;
        yield return Wait(6f);
        // ---- the ballista at the siege tower ----
        recPause = true;
        int shot = sim.boltsShot;
        while (sim.outcome == 0 && sim.time < 260f && sim.boltsShot == shot) { for (int k = 0; k < 10; k++) { sim.LordBot(2); sim.Step(.05f); } yield return null; }
        tacPivot = tacPv = float3(LordBattleTowerX, 0, W.WallZ - 30f); tacDist = tacDv = 95f;
        yield return null; recPause = false;
        yield return Wait(5f);
        // ---- the lord's view ----
        TacToggle(false); lordBot = 2; camYaw = degrees(sim.lordYaw);
        while (recFrame < 900 && recDir != "") yield return null;
        if (recDir == "") yield return Wait(4f);
        Quit();
    }
    static float LordBattleTowerX => BattleSim.TowerX;
}
