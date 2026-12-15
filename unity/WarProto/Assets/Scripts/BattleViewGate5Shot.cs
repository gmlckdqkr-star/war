using System.Collections;
using System.IO;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

// Gate 5 stills (-warDemo gate5shot -warRecord dir): a new chapter (the first-run guide on, nothing saved): 1 the day
// in the lord's view, guide step 1; 2 the lord stopped on the glowing square, the three buildings offered; 3 the barracks
// built; 4 the wave, his squads in formation round him with what each is doing over it.
public partial class BattleView
{
    IEnumerator Gate5Shots()
    {
        var c = Realm.New(); c.guide = 0; c.wood += 200; c.gold += 300;   // enough for a second building in the shot
        RealmOpen(c);
        if (recDir != "") Directory.CreateDirectory(recDir);
        void Shot(string n) { if (recDir != "") ScreenCapture.CaptureScreenshot(Path.Combine(recDir, n)); }
        yield return Wait(2.5f);
        Shot("g5_1_day_guide.png"); yield return Wait(.5f);
        // ride to the glowing square with the stick (the thumb is drawn), and stop
        float2 stop = GuideCell - normalizesafe(GuideCell - sim.LordPos) * 13f;
        for (float t = 0; t < 25f; t += Time.deltaTime)
        {
            float2 d = stop - sim.LordPos; if (length(d) < 1.5f) break;
            DemoStick(normalizesafe(d) * (length(d) > 8f ? 1f : .5f));
            yield return null;
        }
        stickId = -99; yield return Wait(1.5f);
        Shot("g5_2_build_offer.png"); yield return Wait(.5f);
        var br = CtxBtn(0, 3); yield return Finger(br.center); PrepPress(br.center);
        yield return Wait(1.2f);
        Shot("g5_3_built.png"); yield return Wait(.5f);
        // the wave: his squads with him
        camp.prepLeft = 0; Realm.AfterPrep(camp, sim, prepSquads); Realm.Recruit(camp); camp.inWave = true;
        realmPrepView = false; day = false; Rebegin(camp); CastleDress(false); TacToggle(false);
        yield return Wait(.5f);
        sim.LordFollowAll();
        lordBot = 2; yield return Wait(35f); lordBot = -1; sim.lordIn = 0;
        yield return Wait(1.5f);
        Shot("g5_4_night.png"); yield return Wait(1f);
        Quit();
    }

    // the demo's thumb on the stick: a world direction, put as the screen push that gives it
    void DemoStick(float2 d)
    {
        stickId = -5; stickO = StickBase; stickRefYaw = camYaw + lookYaw;
        float yr = radians(stickRefYaw); float2 fw = float2(sin(yr), cos(yr)), rt = float2(cos(yr), -sin(yr));
        float m = length(d); float2 s = m > 0 ? normalizesafe(float2(dot(d, rt), dot(d, fw))) * (.15f + .85f * m) : 0;
        stickP = stickO + new Vector2(s.x, -s.y) * StickRad * .9f;
    }
}
