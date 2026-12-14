using System.Collections;
using System.IO;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

// Gate 3 video (-warDemo gate3 -warRecord dir, 60 s): the preparation before wave 10 seen from above (the works outside
// the walls, the stores, the timer), a work upgraded, bowmen sent into the yard, a raiding band at the lumber camp and
// the lord riding out to cut it down; the timer runs out; the wave from the lord (no view from above); the dragon.
public partial class BattleView
{
    IEnumerator Gate3Record()
    {
        // a chapter well on: wave 10 next, a stone castle with the outer wall, the new troops in place
        var c = Realm.New();
        c.battle = 10; c.wallStage = 2; c.barracks = 2; c.smithy = 1; c.infirmary = 1; c.heroLvl = 3; c.gateLvl = 1;
        c.tower[0] = c.tower[1] = c.tower[2] = true;
        c.prod = new[] { 2, 2, 2, 1 }; c.gold = 640; c.food = 380; c.wood = 520; c.stone = 300;
        CampaignSquad Q(Tp t, int n, bool yard = false) => new CampaignSquad { cls = W.Base((byte)t), typ = (byte)t, size = n, men = n, yard = yard };
        c.squads = new[]
        {
            Q(Tp.Crossbow, 50), Q(Tp.Longbow, 50), Q(Tp.Crossbow, 50), Q(Tp.Pike, 50), Q(Tp.Sword, 50), Q(Tp.Pike, 50), Q(Tp.Spear, 50),
            Q(Tp.Ballista, 50), Q(Tp.Oil, 50), Q(Tp.Ballista, 50), Q(Tp.Archer, 50),
            new CampaignSquad { cls = (byte)Cls.Cavalry, typ = (byte)Cls.Cavalry, size = 30, men = 30, guard = true },
        };
        c.prepLeft = 45f; c.inWave = false;
        Campaign.Derive(c);
        RealmOpen(c);
        tacPivot = tacPv = float3(10, 0, 150); tacDist = tacDv = 260f;
        Time.captureFramerate = 30;
        if (recDir != "") { Directory.CreateDirectory(recDir); StartCoroutine(Capture()); }
        yield return Wait(2.5f);
        // ---- a work outside the walls: the gold mine to level 2 ----
        tacPivot = float3(Realm.PlotPos[Realm.Mine].x, 0, Realm.PlotPos[Realm.Mine].y + 20f); tacDist = 120f;
        yield return Wait(1.5f);
        var mr = ProdSiteR(Realm.Mine);
        if (mr.width > 0) { yield return Finger(mr.center); DayPress(mr.center); }
        yield return Wait(1.3f);
        yield return Finger(SiteBuildR.center); DayPress(SiteBuildR.center);
        yield return Wait(1.4f);
        daySite = -1;
        // ---- the bowmen into the yard (harpies come in this wave) ----
        tacPivot = float3(0, 0, 200); tacDist = 170f;
        RefreshCards();
        int ak = -1; for (int k = 0; k < cards.Count; k++) if (sim.sq[cards[k]].typ == (byte)Tp.Archer) ak = k;
        if (ak >= 0) { yield return Finger(CardR(ak).center); tsel.Clear(); tsel.Add(cards[ak]); yield return Wait(.8f); yield return Finger(DayBtnR(5).center); DayPress(DayBtnR(5).center); }
        yield return Wait(1.6f);
        tsel.Clear();
        // ---- a raiding band at a work: fast-forward (not recorded) until one is plundering ----
        recPause = true;
        float keep = camp.prepLeft;
        while (sim.time < 140f) { bool any = false; for (int k = 0; k < Realm.Plots; k++) any |= sim.plundered[k]; if (any) break; for (int k = 0; k < 10; k++) sim.Step(.05f); yield return null; }
        camp.prepLeft = keep; prepSimT = sim.time;
        int pk = 0; for (int k = 0; k < Realm.Plots; k++) if (sim.plundered[k]) pk = k;
        tacPivot = tacPv = float3(Realm.PlotPos[pk].x, 0, Realm.PlotPos[pk].y + 18f); tacDist = tacDv = 95f;
        yield return null; recPause = false;
        yield return Wait(2.5f);
        yield return Finger(RideR.center); DayPress(RideR.center);
        lordBot = 2;
        yield return Wait(12f);
        // ---- back above: the timer runs out ----
        lordBot = -1; sim.lordIn = 0; TacToggle(true); tacK = 1f;
        tacPivot = float3(10, 0, 160); tacDist = 230f;
        camp.prepLeft = min(camp.prepLeft, 4.5f);
        while (camp.prepLeft > 0 && day) yield return null;
        yield return Wait(.6f);
        // ---- the wave, from the lord ----
        realmPrepView = false; day = false; Rebegin(camp); CastleDress(false); TacToggle(false); lordBot = 2;
        yield return Wait(9f);
        // ---- the dragon: fast-forward (not recorded) until its first fire, then look up at it ----
        recPause = true;
        while (sim.outcome == 0 && sim.breaths == 0 && sim.time < 120f) { for (int k = 0; k < 10; k++) { sim.LordBot(2); sim.Step(.05f); } yield return null; }
        yield return null; recPause = false;
        lookId = -98; lordBot = -1; sim.lordIn = 0;   // he reins in and looks up
        float until = Time.time + 16f;
        while (Time.time < until && (recFrame < 1800 || recDir == ""))
        {
            if (sim.dragonU >= 0)
            {
                float2 d = sim.u[sim.dragonU].pos.xz - sim.LordPos;
                float want = degrees(atan2(d.x, d.y)) - camYaw, elev = degrees(atan2(sim.u[sim.dragonU].pos.y - 3f, max(1f, length(d))));
                lookYaw = Mathf.LerpAngle(lookYaw, Mathf.DeltaAngle(0, want), .08f); lookPitch = lerp(lookPitch, max(-42f, -elev - 9f + 6f), .06f);
            }
            yield return null;
        }
        lookId = -99;
        while (recFrame < 1800 && recDir != "") yield return null;
        Quit();
    }
}
