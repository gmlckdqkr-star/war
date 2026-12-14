using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;
using F4 = Unity.Mathematics.float4x4;
using Q = Unity.Mathematics.quaternion;
using Random = UnityEngine.Random;

// Siege visuals: wall blocks that fall as physics debris (sleep + count cap), catapults and the ram, stones in flight
// with impact warnings and dust, ladders that topple, lie, break and get carried back, and the gate giving way.
public partial class BattleView
{
    // wall pieces built by BuildWorld, indexed like the sim's columns
    readonly GameObject[,] wallBlk = new GameObject[W.Cols, 5];
    readonly GameObject[] merlon = new GameObject[W.Cols];
    GameObject gateObj; Vector3 gatePos; float gateFallT = -1;

    // debris: real rigidbodies while they tumble, frozen once asleep, oldest removed past the cap (phones)
    const int DebrisMax = 140;
    readonly List<(Rigidbody rb, float born)> debris = new List<(Rigidbody, float)>();
    float debrisCheckT;

    // ladders
    float[] ladPrevY, ladFallT, ladWreckX;
    readonly List<float> wrecks = new List<float>();
    const int WreckMax = 8;

    // stones and dust
    const int StoneMax = 12, Ring = 12, PuffMax = 10, PuffBits = 8, EngBoxes = 8;
    readonly List<(float3 p, float t)> puffs = new List<(float3, float)>();
    int offWreck, offEngine, offStone, offPuff, offCrew;
    const int BoltFx = 12, PourFx = 8, PourBits = 7;   // gate 2b: ballista bolts in flight, boiling oil pouring down

    int SiegeLayout(int off)
    {
        offWreck = off; offEngine = offWreck + WreckMax * 5; offStone = offEngine + sim.eng.Length * EngBoxes;
        offPuff = offStone + StoneMax * (1 + Ring);
        int L = sim.lad.Length; ladPrevY = new float[L]; ladFallT = new float[L]; ladWreckX = new float[L];
        for (int k = 0; k < L; k++) { ladPrevY[k] = sim.lad[k].y; ladFallT[k] = -99f; ladWreckX[k] = sim.lad[k].x; }
        offCrew = offPuff + PuffMax * PuffBits;
        return offCrew + BoltFx + PourFx * PourBits;
    }

    // ---------------- per frame: drain the sim's events into the scene ----------------
    void SiegeFrame()
    {
        foreach (var cr in sim.fallen) DropBlock(cr.x, cr.y);
        sim.fallen.Clear();
        foreach (var cr in sim.rebuilt)
        {   // engineers put the stones back
            if (cr.x < 0 || cr.x >= W.Cols || cr.y < 0 || cr.y > 4) continue;
            var g = wallBlk[cr.x, cr.y]; if (g != null) g.SetActive(true);
            if (cr.y == 4 && merlon[cr.x] != null) merlon[cr.x].SetActive(true);
        }
        sim.rebuilt.Clear();
        foreach (var p in sim.impacts) { puffs.Add((p, Time.time)); if (puffs.Count > PuffMax) puffs.RemoveAt(0); }
        sim.impacts.Clear();

        if (Time.time > debrisCheckT)
        {
            debrisCheckT = Time.time + .25f;
            for (int i = 0; i < debris.Count; i++)
            {
                var (rb, born) = debris[i];
                if (rb == null || rb.isKinematic) continue;
                if (rb.IsSleeping() || Time.time - born > 10f) { rb.isKinematic = true; rb.detectCollisions = Time.time - born < 30f; }
            }
            while (debris.Count > DebrisMax) { if (debris[0].rb != null) Destroy(debris[0].rb.gameObject); debris.RemoveAt(0); }
        }

        if (sim.gateOpen && gateObj != null)
        {
            if (gateFallT < 0) gateFallT = Time.time;
            float k = Mathf.Clamp01((Time.time - gateFallT) / .9f); k *= k;
            float th = 88f * k; var pivot = gatePos - new Vector3(0, 1.6f, 0);
            gateObj.transform.SetPositionAndRotation(pivot + new Vector3(0, 1.6f * Mathf.Cos(th * Mathf.Deg2Rad), 1.6f * Mathf.Sin(th * Mathf.Deg2Rad)), Quaternion.Euler(th, 0, 0));
        }

        for (int k = 0; k < sim.lad.Length; k++)
        {
            float y = sim.lad[k].y, py = ladPrevY[k];
            if (py > 0 && y <= 0) ladFallT[k] = Time.time;                                        // pushed off or wrecked: it falls
            if (py < 0 && y >= 0) { wrecks.Add(ladWreckX[k]); if (wrecks.Count > WreckMax) wrecks.RemoveAt(0); } // rebuilt: the old wreck stays
            if (y < 0) ladWreckX[k] = sim.lad[k].x;
            ladPrevY[k] = y;
        }
    }

    void DropBlock(int c, int r)
    {
        if (c < 0 || c >= W.Cols || r < 0 || r > 4) return;
        var g = wallBlk[c, r]; if (g == null || !g.activeSelf) return;
        g.SetActive(false);
        Spawn(g.transform.position, new Vector3(W.ColW - .15f, 1.4f, 2.8f), g.GetComponent<MeshRenderer>().sharedMaterial, 400f);
        if (r == 4 && merlon[c] != null && merlon[c].activeSelf)
        {
            merlon[c].SetActive(false);
            Spawn(merlon[c].transform.position, new Vector3(.95f, 1.1f, .75f), merlon[c].GetComponent<MeshRenderer>().sharedMaterial, 60f);
        }
    }

    void Spawn(Vector3 p, Vector3 size, Material m, float mass)
    {
        var d = GameObject.CreatePrimitive(PrimitiveType.Cube); d.name = "Debris";
        d.transform.SetPositionAndRotation(p, Quaternion.Euler(Random.Range(-4f, 4f), Random.Range(-6f, 6f), Random.Range(-4f, 4f)));
        d.transform.localScale = size; d.GetComponent<MeshRenderer>().sharedMaterial = m;
        var rb = d.AddComponent<Rigidbody>(); rb.mass = mass; rb.sleepThreshold = .2f; rb.angularDamping = .4f;
        // struck from outside: most blocks pitch inward, some spill down the outer face
        float side = Random.value < .6f ? 1f : -1f;
        rb.linearVelocity = new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(0f, 1.5f), side * Random.Range(1f, 3.5f));
        rb.angularVelocity = Random.insideUnitSphere * 2.5f;
        debris.Add((rb, Time.time));
    }

    // ---------------- instanced siege boxes ----------------
    static readonly float4 Wood = float4(.45f, .32f, .2f, 1), DarkWood = float4(.3f, .21f, .13f, 1), Iron = float4(.33f, .33f, .36f, 1),
        Burnt = float4(.11f, .09f, .08f, 1), StoneC = float4(.52f, .5f, .46f, 1), Dust = float4(.62f, .57f, .48f, 1);

    void Put(int i, float4x4 m, float4 c) { boxM[i] = m; boxC[i] = c; }

    void RenderSiege()
    {
        RenderLadders();
        for (int w = 0; w < WreckMax; w++)
            if (w < wrecks.Count) BrokenLadder(offWreck + w * 5, wrecks[w], w + 3);
            else for (int j = 0; j < 5; j++) boxM[offWreck + w * 5 + j] = F4.zero;
        for (int e = 0; e < sim.eng.Length; e++) { if (sim.eng[e].kind == 1) Catapult(e); else Ram(e); }
        RenderStones();
    }

    void LadderBase(float lx, out float3 b, out float3 tp)
    {
        float z0 = W.WallZ - W.WallHT - .5f;
        b = float3(lx, W.Height(lx, z0), z0); tp = float3(lx, W.WallTop + .3f, W.WallZ - W.WallHT + .1f);
    }

    // a ladder lying along `dir` from base `b`: 2 rails, 3 rungs
    void LadderBoxes(int o, float3 b, float3 dir, float len, float4 c)
    {
        float3 side = normalize(cross(dir, float3(0, 1, 0))); if (!all(isfinite(side)) || lengthsq(side) < .1f) side = float3(1, 0, 0);
        Q r = Q.LookRotationSafe(dir, abs(dir.y) > .9f ? float3(0, 0, -1) : float3(0, 1, 0));
        for (int j = 0; j < 2; j++) Put(o + j, F4.TRS(b + dir * len * .5f + side * (j == 0 ? -.35f : .35f), r, float3(.08f, .08f, len)), c);
        for (int j = 0; j < 3; j++) Put(o + 2 + j, F4.TRS(b + dir * len * (j + 1) / 4f, r, float3(.75f, .06f, .06f)), c);
    }

    void RenderLadders()
    {
        float4 c = float4(.5f, .36f, .22f, 1);
        for (int k = 0; k < sim.lad.Length; k++)
        {
            int o = offLadder + k * 5; float y = sim.lad[k].y, lx = sim.lad[k].x;
            LadderBase(y < 0 || Time.time - ladFallT[k] < 1.4f ? ladWreckX[k] : lx, out var b, out var tp);
            float len = distance(b, tp); float3 lean = normalize(tp - b);
            float ft = Time.time - ladFallT[k];
            int carrier = sim.ladCarry != null ? sim.ladCarry[k] : -1;
            if (y > 0) LadderBoxes(o, b, lean, len, c);
            else if (ft < 1.4f)
            {   // topples outward about its foot, accelerating, with a small bounce on landing
                float a0 = acos(clamp(lean.y, -1, 1)), kk = saturate(ft / 1.1f); kk *= kk;
                float a = lerp(a0, radians(88f), kk) - (ft > 1.1f ? sin((ft - 1.1f) / .3f * PI) * .08f : 0);
                LadderBoxes(o, b, float3(0, cos(a), -sin(a)), len, c);
            }
            else if (y < 0) BrokenLadder(o, lx, k);
            else if (carrier >= 0 && sim.sq[carrier].alive > 0)
            {   // carried back to the wall on shoulders
                var q = sim.sq[carrier]; float3 f = normalize(float3(q.fwd.x, 0, q.fwd.y));
                if (!all(isfinite(f))) f = float3(0, 0, 1);
                LadderBoxes(o, float3(q.centroid.x, q.cy + 1.75f, q.centroid.y) - f * len * .5f, f, len, c);
            }
            else LadderBoxes(o, b, normalize(float3(0, .03f, -1)), len, c);   // lying at the foot, ready to be raised
        }
    }

    void BrokenLadder(int o, float lx, int seed)
    {
        LadderBase(lx, out var b, out var tp); float len = distance(b, tp);
        float h = W.Height(lx, b.z - 3f) + .08f; b.y = h;
        float4 c = float4(.36f, .26f, .16f, 1);
        float j1 = (seed * 37 % 11 - 5) * .06f;
        Put(o, F4.TRS(b + float3(-.3f, 0, -len * .5f), Q.RotateY(PI + j1), float3(.08f, .08f, len)), c);
        Put(o + 1, F4.TRS(b + float3(.6f, 0, -len * .3f), Q.RotateY(PI + .35f - j1), float3(.08f, .08f, len * .55f)), c);
        Put(o + 2, F4.TRS(b + float3(1.3f, 0, -len * .75f), Q.RotateY(PI - .6f), float3(.08f, .08f, len * .4f)), c);
        for (int j = 0; j < 2; j++) Put(o + 3 + j, F4.TRS(b + float3(-.1f + j * .9f, 0, -1.5f - j * 2.4f), Q.RotateY(.4f + j + j1), float3(.75f, .06f, .06f)), c);
    }

    void Catapult(int e)
    {
        var g = sim.eng[e]; int o = offEngine + e * EngBoxes; bool dead = g.state != 0;
        float3 p = float3(g.pos.x, W.Height(g.pos.x, g.pos.y), g.pos.y);
        float4 w = dead ? Burnt : Wood, dw = dead ? Burnt : DarkWood;
        Q tilt = dead ? Q.RotateZ(.12f) : Q.identity;
        bool art = HasArt; if (art) ArtEngine(e, p, dead);
        Put(o, F4.TRS(p + float3(0, .45f, 0), tilt, float3(3f, .5f, 4.4f)), w);
        for (int s = 0; s < 2; s++) Put(o + 1 + s, F4.TRS(p + float3(s == 0 ? -1.1f : 1.1f, 1.6f, .5f), tilt, float3(.3f, 2.3f, .3f)), dw);
        // the arm: rests low behind, whips over the top when it throws (swing 1 -> 0 over a second), creeps back
        float t = 1f - saturate(g.swing), phi = dead ? -35f : t < .18f ? lerp(-25f, 105f, t / .18f) : lerp(105f, -25f, saturate((t - .18f) / .82f));
        if (!dead && g.swing <= 0) phi = -25f;
        float pr = radians(phi); float3 d = float3(0, sin(pr), -cos(pr)), ax = p + float3(0, 2.6f, .5f);
        Q r = Q.LookRotationSafe(d, float3(1, 0, 0));
        Put(o + 3, F4.TRS(ax + d * 1.3f, r, float3(.26f, .26f, 6.2f)), dw);
        Put(o + 4, F4.TRS(ax - d * 1.8f + float3(0, -.3f, 0), Q.identity, float3(1.1f, 1.1f, 1.1f)), dead ? Burnt : Iron);
        Put(o + 5, F4.TRS(ax + d * 4.3f, r, float3(.7f, .35f, .7f)), dw);
        Put(o + 6, F4.TRS(p + float3(0, 2.1f, 2f), tilt, float3(2.5f, .25f, .25f)), w);   // stop beam the arm slaps against
        boxM[o + 7] = F4.zero;
        if (art) { boxM[o] = F4.zero; boxM[o + 1] = F4.zero; boxM[o + 2] = F4.zero; boxM[o + 6] = F4.zero; }   // the model is the frame
    }

    void Ram(int e)
    {
        var g = sim.eng[e]; int o = offEngine + e * EngBoxes; bool dead = g.state != 0;
        float3 p = float3(g.pos.x, W.Height(g.pos.x, g.pos.y), g.pos.y);
        float4 w = dead ? Burnt : Wood, dw = dead ? Burnt : DarkWood;
        for (int s = 0; s < 2; s++)   // sloped shed roof against the gatehouse's stones and fire
            Put(o + s, F4.TRS(p + float3(s == 0 ? -.85f : .85f, 2.7f, 0), Q.RotateZ(s == 0 ? .5f : -.5f), float3(2f, .16f, 7.2f)), w);
        for (int s = 0; s < 4; s++) Put(o + 2 + s, F4.TRS(p + float3(s % 2 == 0 ? -1.45f : 1.45f, 1.2f, s < 2 ? -3.1f : 3.1f), Q.identity, float3(.22f, 2.4f, .22f)), dw);
        float sw = saturate(g.swing / .6f), dz = dead ? -.5f : lerp(-1f, .7f, sw * sw);   // driven forward on each blow, hauled back
        Put(o + 6, F4.TRS(p + float3(0, 1.35f, dz), Q.identity, float3(.6f, .6f, 6.6f)), dw);
        Put(o + 7, F4.TRS(p + float3(0, 1.35f, dz + 3.45f), Q.identity, float3(.78f, .78f, .5f)), dead ? Burnt : Iron);
        if (HasArt) { ArtEngine(e, p, dead); for (int s = 0; s < 6; s++) boxM[o + s] = F4.zero; }   // the model is the shed
    }

    void RenderStones()
    {
        float now = sim.time; int n = 0;
        foreach (var s in sim.stones)
        {
            if (n >= StoneMax) break;
            int o = offStone + n * (1 + Ring); n++;
            float k = saturate((now - s.t0) / s.T), apex = 10f + .12f * distance(s.from.xz, s.to.xz);
            float3 pos = lerp(s.from, s.to, k) + float3(0, 4f * apex * k * (1f - k), 0);
            Put(o, F4.TRS(pos, Q.EulerXYZ(now * 3f, now * 2f, 0), float3(.9f, .9f, .9f)), StoneC);
            // where it will land: a red ring that tightens and brightens as it comes down
            float rad = lerp(4.2f, 3.2f, k); float4 rc = float4(lerp(.45f, 1f, k), .08f, .05f, 1);
            for (int j = 0; j < Ring; j++)
            {
                float a = j * 2f * PI / Ring + now * .6f; float3 rp = s.to + float3(cos(a) * rad, .25f, sin(a) * rad);
                Put(o + 1 + j, F4.TRS(rp, Q.RotateY(-a), float3(.18f, .12f, 1.3f)), rc);
            }
        }
        for (; n < StoneMax; n++) for (int j = 0; j <= Ring; j++) boxM[offStone + n * (1 + Ring) + j] = F4.zero;
        // dust where stones landed
        for (int i = 0; i < PuffMax; i++)
        {
            int o = offPuff + i * PuffBits;
            float age = i < puffs.Count ? Time.time - puffs[i].t : 99f;
            for (int j = 0; j < PuffBits; j++)
            {
                if (age > 1.2f) { boxM[o + j] = F4.zero; continue; }
                float a = j * PI / 4f + i, k = age / 1.2f;
                float3 dp = float3(cos(a), .55f + .1f * (j % 3), sin(a)) * (1.5f + 4f * k);
                Put(o + j, F4.TRS(puffs[i].p + dp, Q.EulerXYZ(a, k * 2f, 0), float3(1.6f * (1f - .7f * k))), Dust);
            }
        }
        CrewFx();
    }

    // gate 2b: a bolt is a long dark shaft that crosses the field in a third of a second and stays where it struck;
    // boiling oil is an amber fall from the wall-walk that splashes at the foot and smokes
    void CrewFx()
    {
        float now = sim.time;
        for (int i = 0; i < BoltFx; i++)
        {
            int bi = sim.bolts.Count - 1 - i; int o = offCrew + i;
            if (bi < 0) { boxM[o] = F4.zero; continue; }
            var b = sim.bolts[bi]; float age = now - b.t0;
            if (age > 4f || age < 0) { boxM[o] = F4.zero; continue; }
            float k = saturate(age / .3f); float3 dir = normalizesafe(b.to - b.from); float3 p = lerp(b.from, b.to, k);
            Put(o, F4.TRS(p - dir * 1.1f, Q.LookRotationSafe(dir, float3(0, 1, 0)), float3(.12f, .12f, 2.4f)), DarkWood);
        }
        var oil = float4(.95f, .6f, .15f, 1); var smoke = float4(.2f, .18f, .16f, 1);
        for (int i = 0; i < PourFx; i++)
        {
            int pi = sim.pours.Count - 1 - i; int o = offCrew + BoltFx + i * PourBits;
            float age = pi < 0 ? 99f : now - sim.pours[pi].t, life = sim.lordMode && sim.Fantasy ? BattleSim.OilBurn : 1.8f;
            if (age > life || age < 0) { for (int j = 0; j < PourBits; j++) boxM[o + j] = F4.zero; continue; }
            float2 at = sim.pours[pi].at; float top = W.WallTop + .6f, foot = W.Height(at.x, at.y);
            bool pot = sim.pours[pi].pot;
            if (age > 1.8f || pot)
            {   // gate 3: the oil burns on where it fell, or where a fire pot broke (the dead lying in it do not get up)
                float f = 1f - saturate((max(age, 1.8f) - 1.8f) / (life - 1.8f));
                for (int j = 0; j < PourBits; j++)
                {
                    float a = j * 2f * PI / PourBits + pi, r = 1f + .6f * (j * 37 % 5), fl = .5f + .5f * sin(now * 11f + j * 1.7f);
                    Put(o + j, F4.TRS(float3(at.x + cos(a) * r * 1.4f, foot + .3f + .4f * fl, at.y + sin(a) * r * .45f), Q.RotateY(a + now * 2f),
                        float3(.7f, (.5f + .9f * fl) * f * (pot ? saturate(age / .4f) : 1f) + .05f, .7f)), j % 3 == 0 ? smoke : oil);
                }
                continue;
            }
            float fall = saturate(age / .35f), h = (top - foot) * fall, fade = 1f - saturate((age - 1.1f) / .7f);
            Put(o, F4.TRS(float3(at.x, top - h * .5f, at.y + .6f), Q.identity, float3(1.3f * fade + .05f, h, .5f)), oil);   // the fall
            for (int j = 1; j < PourBits; j++)
            {   // the splash spreading at the foot, then smoke
                float a = j * 2f * PI / (PourBits - 1) + pi, r = (.5f + 3.5f * saturate((age - .3f) / .8f)) * fall;
                bool sm = age > .9f;
                Put(o + j, F4.TRS(float3(at.x + cos(a) * r, foot + .2f + (sm ? (age - .9f) * 3f : 0), at.y + sin(a) * r * .6f), Q.RotateY(a),
                    sm ? float3(1.4f * fade + .05f) : float3(1.1f, .25f, .7f)), sm ? smoke : oil);
            }
        }
    }

    // ---------------- HUD line ----------------
    string SiegeHud()
    {
        int cats = 0, catsOk = 0; bool ram = false, ramOk = false;
        for (int e = 0; e < sim.eng.Length; e++) { if (sim.eng[e].kind == 1) { cats++; if (sim.EngineWorks(e)) catsOk++; } else { ram = true; ramOk = sim.EngineWorks(e); } }
        string gate = sim.gateOpen ? "<color=#ff6a5a>GATE BROKEN</color>" : $"gate {sim.gateHp / sim.gateMax:P0}";
        int gaps = 0; for (int p = 0; p < (int)sim.pass[0]; p++) if (!(sim.gateOpen && abs(sim.pass[1 + 2 * p] - W.GateX) < 1f)) gaps++;
        return $"{gate}   breaches {(gaps > 0 ? $"<color=#ff6a5a>{gaps}</color>" : "0")}   catapults {catsOk}/{cats}{(ram ? (ramOk ? "   ram" : "   ram down") : "")}   spare ladders {sim.spareLadders}";
    }

    // where the camera should look: an open breach, else the weakest standing column a working catapult is still pounding
    int WeakCol(bool liveOnly = true)
    {
        int best = -1; float bh = 1e9f;
        for (int e = 0; e < sim.eng.Length; e++)
        {
            if (sim.eng[e].kind != 1 || liveOnly && !sim.EngineWorks(e)) continue;
            int c0 = W.Col(sim.eng[e].aim.x);
            for (int c = max(0, c0 - 2); c <= min(W.Cols - 1, c0 + 2); c++) if (sim.lvl[c] != 255 && sim.lvl[c] > 0 && sim.colHp[c] < bh) { bh = sim.colHp[c]; best = c; }
        }
        return best >= 0 ? best : liveOnly ? WeakCol(false) : W.Col(-20f);
    }
    float FocusX()
    {
        for (int p = 0; p < (int)sim.pass[0]; p++) if (abs(sim.pass[1 + 2 * p] - W.GateX) > 1f) return sim.pass[1 + 2 * p];
        return W.ColX(WeakCol());
    }
    // a column under live catapult fire is one or two rows from giving way
    bool Cracked() { int c = WeakCol(); return sim.lvl[c] != 255 && sim.lvl[c] <= 2; }
}
