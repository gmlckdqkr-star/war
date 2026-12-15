using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;
using F4 = Unity.Mathematics.float4x4;
using Q = Unity.Mathematics.quaternion;

// Gate 2: the general's tools on screen. WAR CRY and BANNER beside CHARGE, the horse's wind under it, the enemy champion's
// name and strength when he is near, and a short slowing of time the first time the lord meets each champion.
public partial class BattleView
{
    float duelT, duelMsgT = -10; int duelName = -1; readonly HashSet<int> duelSeen = new HashSet<int>();
    float rallyMsgT = -10, flagMsgT = -10;

    float AbW => max(96 * Ui, Mm(14f));
    float AbH => max(54 * Ui, Mm(9f));
    Rect RallyR { get { var c = ChargeR; return new Rect(c.x - AbW - 10 * Ui, c.yMax - AbH, AbW, AbH); } }
    Rect FlagR { get { var r = RallyR; return new Rect(r.x, r.y - AbH - 8 * Ui, r.width, r.height); } }

    void DoRally() { if (sim.LordRally()) rallyMsgT = Time.time; }
    void DoFlag() { if (sim.LordPlant()) flagMsgT = Time.time; }

    // the first clash with each champion: time slows for a moment, his name over the screen
    float DuelScale(float real)
    {
        int c = sim.duelChamp;
        if (c >= 0 && !duelSeen.Contains(c)) { duelSeen.Add(c); duelT = 1.3f; duelMsgT = Time.time; duelName = sim.ChampWave(c); }
        if (duelT > 0) { duelT -= real; return .3f; }
        return 1f;
    }

    bool ChampAlive(int w) { int i = sim.champU[w]; return i >= 0 && sim.champDownT[w] < 0 && sim.u[i].state != 2 && sim.u[i].hp > 0; }

    int GeneralFx(int n, int cap)
    {
        void P(float3 c, Q r, float3 s, float4 col) { if (n < cap) { boxM[offFx + n] = F4.TRS(c, r, s); boxC[offFx + n] = col; n++; } }
        float now = Time.time, t = sim.time;
        if (sim.FlagUp)
        {   // the planted banner: a tall pole, a gold flag and the ring of its post
            float2 f = sim.flagPos; float h = W.Height(f.x, f.y);
            P(float3(f.x, h + 4f, f.y), Q.identity, float3(.18f, 8f, .18f), float4(.3f, .2f, .1f, 1));
            P(float3(f.x, h + 7.2f, f.y - .9f + .1f * sin(now * 5f)), Q.RotateY(.15f * sin(now * 3f)), float3(.06f, 1.5f, 1.8f), float4(1f, .8f, .2f, 1));
            for (int j = 0; j < 28; j++)
            {
                float a = j * PI * 2 / 28 + now * .15f; float x = f.x + cos(a) * BattleSim.FlagR, z = f.y + sin(a) * BattleSim.FlagR;
                P(float3(x, W.Height(x, z) + .25f, z), Q.RotateY(-a), float3(.4f, .3f, 2.4f), float4(1f, .8f, .25f, 1));
            }
        }
        float ra = t - sim.rallyT;
        if (ra >= 0 && ra < 1.1f)
        {   // the war cry: a ring running out from the lord
            float2 p = sim.LordPos; float rr = BattleSim.RallyR * saturate(ra / .8f);
            for (int j = 0; j < 36; j++)
            {
                float a = j * PI * 2 / 36; float x = p.x + cos(a) * rr, z = p.y + sin(a) * rr;
                P(float3(x, W.Height(x, z) + .6f, z), Q.RotateY(-a), float3(.3f, .5f * (1.1f - ra), 3f), float4(.7f, .85f, 1f, 1));
            }
        }
        for (int w = 0; w < 3; w++)
        {   // each champion stands in a red ring, seen from far off
            if (!ChampAlive(w)) continue; var a = sim.u[sim.champU[w]];
            if (distance(a.pos.xz, sim.LordPos) > 140f && tacK < .5f) continue;
            for (int j = 0; j < 10; j++)
            {
                float an = j * PI * .2f + now; float x = a.pos.x + cos(an) * 2.2f, z = a.pos.z + sin(an) * 2.2f;
                P(float3(x, a.pos.y + .2f, z), Q.RotateY(-an), float3(.25f, .2f, 1.2f), float4(1f, .15f, .1f, 1));
            }
        }
        return n;
    }

    void GeneralGui()
    {
        float U = Ui, W0 = Screen.width, H0 = Screen.height;
        if (tacK < .5f && sim.outcome == 0 && !sim.LordDown)
        {
            // the horse's wind under CHARGE
            var cr = ChargeR; var sr = new Rect(cr.x, cr.yMax + 2 * U, cr.width, 7 * U);
            Fill(sr, new Color(0, 0, 0, .6f));
            Fill(new Rect(sr.x, sr.y, sr.width * saturate(sim.StamFrac), sr.height), sim.winded ? new Color(.9f, .3f, .2f) : sim.stam < BattleSim.ChargeStam ? new Color(1f, .7f, .2f) : new Color(.55f, .85f, 1f));
            if (sim.winded) Lb(new Rect(cr.x - 40 * U, cr.y - 22 * U, cr.width + 80 * U, 20 * U), "<b>HORSE WINDED — walk to rest it</b>", stTag);
            // war cry and banner
            void Ab(Rect r, string name, string sub, float cd, float cdMax, Color on)
            {
                Fill(r, cd <= 0 ? on : new Color(.25f, .25f, .25f, .7f));
                if (cd > 0) Fill(new Rect(r.x, r.y, r.width * saturate(cd / cdMax), r.height), new Color(0, 0, 0, .35f));
                Lb(r, cd > 0 ? $"{name}\n<size={(int)(10 * U)}>{cd:0}s</size>" : $"<b>{name}</b>\n<size={(int)(9 * U)}>{sub}</size>", stTag);
            }
            if (!realmPrepView) Ab(RallyR, "WAR CRY", "rally, +morale", sim.rallyCd, sim.RallyCdMax, new Color(.25f, .45f, .8f, .9f));   // gate 5: night tools only
            if (!realmPrepView) Ab(FlagR, sim.FlagUp ? $"BANNER {sim.flagT:0}s" : "BANNER", "plant: a post", sim.FlagUp ? 0 : sim.flagCd, BattleSim.FlagCdBase, new Color(.75f, .55f, .12f, .9f));
        }
        if (Time.time - rallyMsgT < 1.6f) Lb(new Rect(0, H0 * .36f, W0, 40 * U), $"<b><size={(int)(24 * U)}>FOR THE CASTLE!</size></b>", stBig2);
        if (Time.time - flagMsgT < 2f) Lb(new Rect(0, H0 * .36f, W0, 40 * U), $"<b>BANNER PLANTED</b> — hold this ground {sim.FlagDur:0}s", stBig2);
        // champions: a name over each one near, and his strength at the top when the lord is close
        int near = -1; float nd = 60f;
        for (int w = 0; w < 3; w++)
        {
            if (!ChampAlive(w)) continue; var a = sim.u[sim.champU[w]];
            float d = distance(a.pos.xz, sim.LordPos); if (d < nd) { nd = d; near = w; }
            if (d > 110f && tacK < .5f) continue;
            var p = Scr(a.pos.xz, 4.2f); if (p.x < -999) continue;
            var r = new Rect(p.x - 70 * U, p.y - 18 * U, 140 * U, 18 * U); Fill(r, new Color(.45f, .05f, .03f, .8f));
            Lb(r, $"<size={(int)(9 * U)}><b>{BattleSim.ChampName[w]}</b></size>", stTag);
        }
        if (near >= 0 && tacK < .5f)
        {
            var a = sim.u[sim.champU[near]]; float mx = BattleSim.ChampHpBase * sim.EnemyScale;
            var r = new Rect(W0 * .5f - 140 * U, 112 * U, 280 * U, 30 * U); Fill(r, new Color(0, 0, 0, .6f));
            Fill(new Rect(r.x + 4, r.yMax - 9 * U, (r.width - 8) * saturate(a.hp / mx), 6 * U), new Color(.9f, .15f, .1f));
            Lb(new Rect(r.x, r.y, r.width, 20 * U), $"<size={(int)(11 * U)}><b>{BattleSim.ChampName[near]}</b> — cut him down and wave {near + 1} breaks</size>", stTag);
        }
        if (Time.time - duelMsgT < 2.2f && duelName >= 0)
        {
            var mr = new Rect(0, H0 * .22f, W0, 64 * U); Fill(mr, new Color(.3f, 0, 0, .5f));
            Lb(mr, $"<b><size={(int)(26 * U)}>DUEL</size></b>\n<size={(int)(13 * U)}>{BattleSim.ChampName[duelName]}</size>", stBig2);
        }
        for (int w = 0; w < 3; w++)
            if (sim.champDownT[w] >= 0 && sim.time - sim.champDownT[w] < 3f)
                Lb(new Rect(0, H0 * .3f, W0, 40 * U), $"<b>{BattleSim.ChampName[w]} IS DOWN</b>" + (sim.champByLord[w] ? " — by your hand! his wave wavers" : ""), stBig2);
    }
}
