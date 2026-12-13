using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using static Unity.Mathematics.math;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TPhase = UnityEngine.InputSystem.TouchPhase;

// Gate 1 view: you are the lord. Left thumb rides (a floating stick), right thumb looks (drag) and taps banners,
// CHARGE bowls men over, the HORN brings the relief horse once. Threat cards, edge markers and a minimap say where to
// ride next. Feel: the horse eases in and out of a gallop and turns wide, the charge freezes a beat on impact, the
// camera kicks, and the men it hits are thrown.
public partial class BattleView
{
    float camYaw = 180f, camPitch = 27f, hitstop, shake, flash, hornMsgT = -10; int lastImpacts, lastKnocks;
    const float CamDist = 14f;
    int stickId = -99, lookId = -99; Vector2 stickO, stickP, lookStart; float stickT, lookT;
    int lordSel = -1, lordBot = -1;
    Transform towerT, tunnelT, tunnelRim; readonly List<Transform> ring = new List<Transform>();

    void LordStart() { Begin(null); LordSetup(); }

    void LordSetup()
    {
        Material M(Color c) { var m = new Material(flatShader); m.SetColor("_BaseColor", c); m.SetFloat("_Ground", 0); return m; }
        var wood = M(new Color(.42f, .3f, .18f)); var gold = M(new Color(1f, .82f, .25f)); var dark = M(new Color(.1f, .08f, .06f)); var dirt = M(new Color(.42f, .32f, .2f));
        Transform Prim(PrimitiveType t, Material m, string n) { var g = GameObject.CreatePrimitive(t); Destroy(g.GetComponent<Collider>()); g.GetComponent<MeshRenderer>().sharedMaterial = m; g.name = n; return g.transform; }
        towerT = Prim(PrimitiveType.Cube, wood, "SiegeTower");
        tunnelT = Prim(PrimitiveType.Cylinder, dirt, "TunnelMound"); tunnelRim = Prim(PrimitiveType.Cylinder, dark, "TunnelMouth");
        for (int k = 0; k < 32; k++) ring.Add(Prim(PrimitiveType.Cube, gold, "Aura"));
        if (sim.lordU >= 0) camYaw = degrees(sim.lordYaw);
        var a = sim.u[sim.lordU]; cam.transform.position = new Vector3(a.pos.x, a.pos.y + 8f, a.pos.z + 12f);
    }

    // ---------------- per frame (before the step) ----------------
    void LordFrame()
    {
        if (sim.lordU < 0) return;
        if (lordBot >= 0) { sim.LordBot(lordBot); return; }
        LordInput();
    }

    float LordDt(float dt)
    {
        if (sim.lordImpacts != lastImpacts) { lastImpacts = sim.lordImpacts; hitstop = .1f; shake = max(shake, .8f); flash = .22f; }
        if (sim.lordKnocks != lastKnocks) { shake = min(1.2f, shake + (sim.lordKnocks - lastKnocks) * .05f); lastKnocks = sim.lordKnocks; }
        float real = Time.deltaTime;
        shake = max(0, shake - real * 2.2f); flash = max(0, flash - real);
        if (hitstop > 0) { hitstop -= real; return dt * .05f; }   // the blow lands: everything holds for a beat
        return dt;
    }

    // ---------------- input ----------------
    Rect ChargeR => new Rect(Screen.width - 150 * Ui, Screen.height - 160 * Ui, 130 * Ui, 130 * Ui);
    Rect HornR => new Rect(Screen.width - 120 * Ui, Screen.height - 262 * Ui, 100 * Ui, 70 * Ui);
    Rect CmdR(int k) => new Rect(Screen.width - 262 * Ui, Screen.height - (262 - k * 76) * Ui, 104 * Ui, 66 * Ui);
    static Vector2 G(Vector2 screen) => new Vector2(screen.x, Screen.height - screen.y);   // screen (y up) -> GUI (y down)
    bool StickZone(Vector2 p) => p.x < Screen.width * .5f && p.y < Screen.height * .55f;

    bool LordButton(Vector2 gp)
    {
        if (sim.outcome != 0) { SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); return true; }
        if (ChargeR.Contains(gp)) { sim.lordChargeReq = true; return true; }
        if (HornR.Contains(gp)) { if (sim.LordHorn()) hornMsgT = Time.time; return true; }
        if (lordSel >= 0) for (int k = 0; k < 3; k++) if (CmdR(k).Contains(gp)) { sim.LordOrder(lordSel, k); return true; }
        return false;
    }

    void LordTap(Vector2 screen)
    {
        int s = PickSquad(screen);
        lordSel = s >= 0 && sim.sq[s].team == 1 && sim.sq[s].wall == 0 && !sim.IsHorn(s) && s != sim.lordSq ? s : -1;
    }

    void Look(Vector2 d) { camYaw += d.x * .22f / Ui; camPitch = clamp(camPitch - d.y * .1f / Ui, 8f, 60f); }

    void LordInput()
    {
        Vector2 stick = Vector2.zero;
        var ts = ETouch.activeTouches;
        foreach (var t in ts)
        {
            Vector2 p = t.screenPosition; int id = t.touchId;
            if (t.phase == TPhase.Began)
            {
                if (LordButton(G(p))) continue;
                if (StickZone(p) && stickId == -99) { stickId = id; stickO = stickP = p; stickT = Time.time; }
                else if (lookId == -99) { lookId = id; lookStart = p; lookT = Time.time; }
            }
            else if (t.phase == TPhase.Moved || t.phase == TPhase.Stationary)
            {
                if (id == stickId) stickP = p;
                if (id == lookId) Look(t.delta);
            }
            else if (t.phase == TPhase.Ended || t.phase == TPhase.Canceled)
            {
                bool st0 = id == stickId;
                bool tap = (st0 || id == lookId) && Time.time - (st0 ? stickT : lookT) < .3f && (p - (st0 ? stickO : lookStart)).magnitude < 14f * Ui;
                if (st0) stickId = -99;
                if (id == lookId) lookId = -99;
                if (tap && t.phase == TPhase.Ended) LordTap(p);
            }
        }
        if (ts.Count == 0)
        {   // mouse + keyboard (desktop, editor)
            var m = Mouse.current; var kb = Keyboard.current;
            if (m != null)
            {
                Vector2 p = m.position.ReadValue();
                if (m.leftButton.wasPressedThisFrame)
                {
                    if (!LordButton(G(p)))
                    {
                        if (StickZone(p)) { stickId = -1; stickO = stickP = p; stickT = Time.time; }
                        else { lookId = -1; lookStart = p; lookT = Time.time; }
                    }
                }
                else if (m.leftButton.isPressed) { if (stickId == -1) stickP = p; if (lookId == -1) Look(m.delta.ReadValue()); }
                else if (m.leftButton.wasReleasedThisFrame)
                {
                    bool st0 = stickId == -1;
                    bool tap = (st0 || lookId == -1) && Time.time - (st0 ? stickT : lookT) < .3f && (p - (st0 ? stickO : lookStart)).magnitude < 14f * Ui;
                    stickId = lookId = -99; if (tap) LordTap(p);
                }
                if (m.rightButton.isPressed) Look(m.delta.ReadValue());
            }
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) stick.y += 1;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) stick.y -= 1;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) stick.x += 1;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) stick.x -= 1;
                if (kb.spaceKey.wasPressedThisFrame) sim.lordChargeReq = true;
                if (kb.hKey.wasPressedThisFrame && sim.LordHorn()) hornMsgT = Time.time;
                if (lordSel >= 0) { if (kb.digit1Key.wasPressedThisFrame) sim.LordOrder(lordSel, 0); if (kb.digit2Key.wasPressedThisFrame) sim.LordOrder(lordSel, 1); if (kb.digit3Key.wasPressedThisFrame) sim.LordOrder(lordSel, 2); }
            }
        }
        if (stickId != -99) { Vector2 d = (stickP - stickO) / (60f * Ui); stick = d.magnitude > 1f ? d.normalized : d; }
        if (stick.magnitude > 1f) stick.Normalize();
        if (stick.magnitude < .12f) stick = Vector2.zero;   // a resting thumb is no order
        float yr = radians(camYaw);
        float2 f = float2(sin(yr), cos(yr)), r = float2(f.y, -f.x);
        sim.lordIn = f * stick.y + r * stick.x;   // the stick is read the way the camera looks
    }

    // ---------------- camera: 3rd person, behind and above ----------------
    void LordCamera()
    {
        if (sim.lordU < 0) { UpdateCamera(); return; }
        var a = sim.u[sim.lordU];
        float dt = Time.deltaTime;
        if (lookId == -99 && sim.lordSpeed > 2f)
        {   // the camera swings in behind the horse, lazily, so the stick keeps meaning the same thing for a moment
            float want = degrees(sim.lordYaw);
            camYaw = Mathf.LerpAngle(camYaw, want, dt * (lordBot >= 0 ? 1.5f : .9f) * saturate(sim.lordSpeed / 6f));
        }
        float yr = radians(camYaw), pr = radians(camPitch);
        float dist = CamDist + sim.lordSpeed * .25f;   // pulls back at a gallop
        Vector3 tgt = new Vector3(a.pos.x, a.pos.y + 2.4f, a.pos.z);
        Vector3 back = new Vector3(-sin(yr) * cos(pr), sin(pr), -cos(yr) * cos(pr));
        Vector3 cp = tgt + back * dist;
        bool lin = a.pos.z > W.WallZ;
        if (lin && cp.z < W.WallZ + 4f) { cp.y += 4f + (W.WallZ + 4f - cp.z) * 1.2f; cp.z = W.WallZ + 4f; }          // don't hide behind the curtain wall: look down over it
        if (!lin && cp.z > W.WallZ - 4f) { cp.y += 4f + (cp.z - (W.WallZ - 4f)) * 1.2f; cp.z = W.WallZ - 4f; }
        cp.y = Mathf.Max(cp.y, W.Height(cp.x, cp.z) + 1.5f);
        var cur = cam.transform.position;
        cp = (cur - cp).sqrMagnitude > 900f ? cp : Vector3.Lerp(cur, cp, saturate(dt * 10f));
        if (shake > 0) { float s = shake * shake * .5f; cp += new Vector3(UnityEngine.Random.Range(-s, s), UnityEngine.Random.Range(-s, s), UnityEngine.Random.Range(-s, s)); }
        cam.transform.position = cp;
        cam.transform.LookAt(tgt + new Vector3(sin(yr), 0, cos(yr)) * 6f);
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, 55f + sim.lordSpeed * .9f + (sim.chargeT > 0 ? 7f : 0), saturate(dt * 6f));
        pivot = float3(a.pos.x, a.pos.y, a.pos.z);
        // world props: the siege tower, the tunnel, the banner's reach
        towerT.gameObject.SetActive(sim.time > 20f);
        towerT.position = new Vector3(BattleSim.TowerX, W.Height(BattleSim.TowerX, sim.towerZ) + 7.5f, sim.towerZ); towerT.localScale = new Vector3(7f, 15f, 7f);
        float tp = sim.tunnelOpen ? 1f : sim.tunnelProg; float2 tm = BattleSim.TunnelMouth; float th = W.Height(tm.x, tm.y);
        tunnelT.gameObject.SetActive(tp > 0); tunnelRim.gameObject.SetActive(sim.tunnelOpen);
        tunnelT.position = new Vector3(tm.x, th + .2f * tp, tm.y); tunnelT.localScale = new Vector3(2f + 6f * tp, .25f * tp + .01f, 2f + 6f * tp);
        float rim = sim.tunnelDone ? .6f : 4.5f * (1 - sim.TunnelCollapse * .7f);
        tunnelRim.position = new Vector3(tm.x, th + .27f, tm.y); tunnelRim.localScale = new Vector3(rim, .05f, rim);
        bool up = !sim.LordDown;
        for (int k = 0; k < ring.Count; k++)
        {
            float ang = k * PI * 2 / ring.Count + Time.time * .2f; float x = a.pos.x + sin(ang) * BattleSim.AuraR, z = a.pos.z + cos(ang) * BattleSim.AuraR;
            ring[k].gameObject.SetActive(up);
            ring[k].position = new Vector3(x, W.Height(x, z) + .1f, z); ring[k].localScale = new Vector3(.25f, .08f, 2.6f); ring[k].rotation = Quaternion.Euler(0, degrees(ang) + 90f, 0);
        }
    }

    // ---------------- render extras: thrown men, the lord's banner ----------------
    void LordRenderFx()
    {
        float now = sim.time;
        foreach (var (i, dir, t) in sim.knocks)
        {
            float age = now - t; const float dur = .6f;
            if (age < 0 || age > dur) continue;
            float p = age / dur, e = 1f - (1f - p) * (1f - p);
            float3 off = -dir * 3.6f * (1f - e) + float3(0, 2.4f * length(dir) * sin(PI * p), 0);
            var m = capM[i]; if (m.c3.w != 0) { m.c3.xyz += off; capM[i] = m; }
            for (int k = 0; k < 6; k++) { var b = boxM[i * 6 + k]; if (b.c3.w != 0) { b.c3.xyz += off; boxM[i * 6 + k] = b; } }
        }
        if (sim.lordU >= 0 && sim.lordSq >= 0 && !sim.LordDown)
        {
            var a = sim.u[sim.lordU]; float3 p = a.pos;
            float3 back = -float3(sin(a.yaw), 0, cos(a.yaw)) * .5f;
            boxM[offBanner + sim.lordSq * 2] = Unity.Mathematics.float4x4.TRS(p + back * 1.6f + float3(0, 3.4f, 0), Unity.Mathematics.quaternion.identity, float3(.1f, 3.6f, .1f));
            boxM[offBanner + sim.lordSq * 2 + 1] = Unity.Mathematics.float4x4.TRS(p + back * 2.9f + float3(0, 4.7f, 0), Unity.Mathematics.quaternion.RotateY(a.yaw + PI * .5f + .25f * sin(Time.time * 4f)), float3(.05f, .9f, 1.3f));
            boxC[offBanner + sim.lordSq * 2 + 1] = float4(1f, .8f, .15f, 1);
        }
    }

    // ---------------- HUD ----------------
    static Color Sev(float s) => s < .35f ? Color.Lerp(new Color(.35f, .8f, .35f), new Color(1f, .8f, .2f), s / .35f) : Color.Lerp(new Color(1f, .8f, .2f), new Color(1f, .25f, .2f), (s - .35f) / .65f);

    string ThreatInfo(int k)
    {
        switch (k)
        {
            case 0: return sim.gateOpen ? $"BREACHED  {sim.gateInside} in" : $"RAM  gate {sim.GateHpFrac * 100:0}%";
            case 1: return (sim.towerUp ? "TOWER UP" : $"tower {sim.TowerProgress * 100:0}%") + $"  {sim.eastOver} over";
            default:
                if (sim.tunnelDone) return $"COLLAPSED  {sim.westInside} in";
                if (sim.tunnelOpen) return $"TUNNEL OPEN  {sim.westInside} in";
                return sim.time < BattleSim.TunnelStart ? "quiet" : $"DIGGING {sim.tunnelProg * 100:0}%";
        }
    }

    void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white; }
    void Disc(Vector2 c, float rad, Color col) { GUI.color = col; GUI.DrawTexture(new Rect(c.x - rad, c.y - rad, rad * 2, rad * 2), dot); GUI.color = Color.white; }

    void LordGui()
    {
        float U = Ui, W0 = Screen.width, H0 = Screen.height;
        if (flash > 0) Fill(new Rect(0, 0, W0, H0), new Color(1, 1, .85f, flash * .5f));
        // time to dawn + the lord's strength
        float left = max(0, BattleSim.LordTime - sim.time);
        var tr = new Rect(W0 * .5f - 85 * U, 4, 170 * U, 30 * U);
        Fill(tr, new Color(0, 0, 0, .5f)); GUI.Label(tr, $"DAWN IN {(int)left / 60}:{(int)left % 60:00}", stBig2);
        Fill(new Rect(tr.x, 36 * U, tr.width, 8 * U), new Color(0, 0, 0, .5f));
        Fill(new Rect(tr.x, 36 * U, tr.width * sim.LordHpFrac, 8 * U), Color.Lerp(new Color(1, .2f, .2f), new Color(1, .85f, .25f), sim.LordHpFrac));
        // threat cards
        float cw = (W0 - 16) / 3f;
        for (int k = 0; k < 3; k++)
        {
            float sv = sim.sev[k]; var r = new Rect(4 + k * (cw + 4), 48 * U, cw, 50 * U);
            Fill(r, new Color(0, 0, 0, .55f));
            float pulse = sv > .6f ? .55f + .45f * Mathf.Sin(Time.time * 10f) : 1f;
            Fill(new Rect(r.x, r.yMax - 7 * U, r.width * max(.04f, sv), 7 * U), Sev(sv) * new Color(1, 1, 1, pulse));
            float eta = distance(sim.LordPos, BattleSim.ThreatAt[k]) / BattleSim.LordMax;
            GUI.Label(new Rect(r.x + 4, r.y + 1, r.width - 8, r.height), $"<b>{BattleSim.ThreatName[k]}</b>  <size={(int)(10 * U)}>{eta:0}s ride</size>\n<size={(int)(11 * U)}>{ThreatInfo(k)}</size>", st);
        }
        LordMinimap(new Rect(4, 102 * U, 190 * U, 88 * U));
        // edge markers: where the trouble is, how bad
        var ctr = new Vector2(W0 * .5f, H0 * .5f);
        var inner = new Rect(36 * U, 205 * U, W0 - 72 * U, H0 - 205 * U - 190 * U);
        for (int k = 0; k < 3; k++)
        {
            float sv = sim.sev[k]; if (sv < .12f) continue;
            float2 t = BattleSim.ThreatAt[k];
            Vector3 sp = cam.WorldToScreenPoint(new Vector3(t.x, W.Height(t.x, t.y) + 6f, t.y));
            Vector2 g = new Vector2(sp.x, H0 - sp.y);
            if (!(sp.z > 0 && inner.Contains(g)))
            {
                Vector2 d = sp.z > 0 ? g - ctr : ctr - g; if (d.sqrMagnitude < 1) d = Vector2.up;
                float sx = d.x != 0 ? ((d.x > 0 ? inner.xMax : inner.xMin) - ctr.x) / d.x : 1e9f;
                float sy = d.y != 0 ? ((d.y > 0 ? inner.yMax : inner.yMin) - ctr.y) / d.y : 1e9f;
                g = ctr + d * Mathf.Min(sx, sy);
            }
            float rad = (10 + 14 * sv) * U * (sv > .6f ? 1f + .2f * Mathf.Sin(Time.time * 12f) : 1f);
            Disc(g, rad + 3 * U, new Color(0, 0, 0, .6f)); Disc(g, rad, Sev(sv));
            GUI.Label(new Rect(g.x - 60 * U, g.y + rad, 120 * U, 30 * U), $"<b>{BattleSim.ThreatName[k]}</b> {sv * 100:0}%", stTag);
        }
        // the stick (in the demo: the bot's thumb)
        Vector2 so = new Vector2(115 * U, H0 - 135 * U);
        if (stickId != -99)
        {
            Vector2 o = G(stickO), kn = G(stickP); if ((kn - o).magnitude > 60 * U) kn = o + (kn - o).normalized * 60 * U;
            Disc(o, 66 * U, new Color(1, 1, 1, .14f)); Disc(kn, 28 * U, new Color(1, 1, 1, .5f));
        }
        else if (lordBot >= 0)
        {
            float yr = radians(camYaw); float2 f = float2(sin(yr), cos(yr)), r = float2(f.y, -f.x);
            Vector2 kn = so + new Vector2(dot(sim.lordIn, r), -dot(sim.lordIn, f)) * 60 * U;
            Disc(so, 66 * U, new Color(1, 1, 1, .14f)); Disc(kn, 28 * U, new Color(1, 1, 1, .5f));
        }
        else Disc(so, 66 * U, new Color(1, 1, 1, .07f));
        // charge
        var cr = ChargeR; float cd = sim.chargeCd / BattleSim.ChargeCd;
        Disc(cr.center, cr.width * .5f, sim.chargeT > 0 ? new Color(1, .85f, .3f, .95f) : cd <= 0 ? new Color(.85f, .25f, .15f, .9f) : new Color(.3f, .3f, .3f, .7f));
        if (cd > 0) Disc(cr.center, cr.width * .5f * cd, new Color(0, 0, 0, .35f));
        GUI.Label(cr, cd > 0 ? $"{sim.chargeCd:0.0}" : "CHARGE", stBig2);
        // horn
        var hr = HornR; bool canHorn = sim.CanHorn;
        Fill(hr, canHorn ? new Color(.2f, .35f, .8f, .85f) : new Color(.25f, .25f, .25f, .6f));
        GUI.Label(hr, $"HORN\n<size={(int)(10 * U)}>{(canHorn ? "120 horse" : sim.hornCalls > 0 ? "used" : "-")}</size>", stBig2);
        if (Time.time - hornMsgT < 3f || (lordBot >= 0 && sim.hornCalls > 0 && sim.time - sim.hornT[0] < 3f)) GUI.Label(new Rect(0, H0 * .3f, W0, 40 * U), "The relief horse rides out of the gate!", stBig2);
        // squad orders
        if (lordSel >= 0 && sim.sq[lordSel].alive > 0)
        {
            var q = sim.sq[lordSel];
            string[] nm = { "FOLLOW", "HOLD HERE", "ATTACK" };
            GUI.Label(new Rect(CmdR(0).x - 10 * U, CmdR(0).y - 26 * U, 140 * U, 24 * U), $"{(lordSel == sim.guardSq ? "KNIGHTS" : ShortQ(q))} {q.alive}{(sim.Following(lordSel) ? " · following" : "")}", stTag);
            for (int k = 0; k < 3; k++) { Fill(CmdR(k), new Color(.15f, .3f, .6f, .85f)); GUI.Label(CmdR(k), nm[k], stBig2); }
        }
        else if (lordBot < 0 && sim.time < 40f) GUI.Label(new Rect(W0 - 280 * U, H0 - 300 * U, 160 * U, 30 * U), "tap a blue banner\nto give orders", stTag);
        if (sim.time < 10f && lordBot < 0)
            GUI.Label(new Rect(0, H0 * .40f, W0, 80 * U), "LEFT thumb: ride   RIGHT thumb: look\nCHARGE into them — ride to the RED markers\nHold the castle till dawn", stBig2);
        if (sim.outcome != 0)
        {
            Fill(new Rect(0, H0 * .3f - 10 * U, W0, 90 * U), new Color(0, 0, 0, .6f));
            string why = sim.outcome == 1 ? "DAWN — THE CASTLE HOLDS" : sim.LordDown ? "THE LORD HAS FALLEN" : "THE KEEP HAS FALLEN";
            GUI.Label(new Rect(0, H0 * .3f, W0, 40 * U), why, stBig);
            if (lordBot < 0) GUI.Label(new Rect(0, H0 * .3f + 44 * U, W0, 30 * U), "tap to ride again", stBig2);
        }
    }

    void LordMinimap(Rect r)
    {
        Fill(r, new Color(0, 0, 0, .5f));
        float x0 = -175, x1 = 175, z0 = W.WallZ - 80, z1 = W.WallZ + 70;
        Vector2 P(float2 w) => new Vector2(r.x + (w.x - x0) / (x1 - x0) * r.width, r.yMax - (w.y - z0) / (z1 - z0) * r.height);
        Vector2 a0 = P(float2(-160, W.WallZ)), a1 = P(float2(160, W.WallZ));
        Fill(new Rect(a0.x, a0.y - 1, a1.x - a0.x, 2), new Color(.8f, .8f, .75f));
        Vector2 gp = P(float2(W.GateX, W.WallZ)); Fill(new Rect(gp.x - 3, gp.y - 3, 6, 6), sim.gateOpen ? Color.red : new Color(.6f, .4f, .2f));
        Vector2 kp = P(float2(W.KeepX, W.KeepZ)); Fill(new Rect(kp.x - 5, kp.y - 5, 10, 10), new Color(.7f, .7f, .65f));
        for (int s = 0; s < sim.S; s++)
        {
            var q = sim.sq[s]; if (q.alive == 0) continue;
            Disc(P(q.centroid), 1.5f + Mathf.Sqrt(q.alive) * .35f, q.team == 0 ? new Color(1, .3f, .25f, .9f) : sim.IsHorn(s) ? new Color(.55f, .75f, 1f) : new Color(.35f, .55f, 1f, .9f));
        }
        for (int k = 0; k < 3; k++) if (sim.sev[k] > .12f) { var c = Sev(sim.sev[k]); c.a = .5f + .5f * Mathf.Sin(Time.time * 8f); Disc(P(BattleSim.ThreatAt[k]), 7, c); }
        if (!sim.LordDown) { Disc(P(sim.LordPos), 5, new Color(1, .85f, .2f)); Disc(P(sim.LordPos + sim.LordFwd * 10f), 2.5f, new Color(1, .85f, .2f)); }
    }

    // ---------------- recorded demo: the roaming bot rides, the camera and HUD are the player's ----------------
    IEnumerator LordRecord()
    {
        Begin(null); LordSetup();
        lordBot = 2;
        float ff = float.Parse(Arg("-warFF", "95"), System.Globalization.CultureInfo.InvariantCulture);
        while (sim.time < ff && sim.outcome == 0) { sim.LordBot(2); sim.Step(.05f); }   // off camera, exactly as the bot test plays it
        lastImpacts = sim.lordImpacts; lastKnocks = sim.lordKnocks;
        camYaw = degrees(sim.lordYaw);
        Time.captureFramerate = 30;
        if (recDir != "") { Directory.CreateDirectory(recDir); StartCoroutine(Capture()); }
        while (recFrame < 900 && recDir != "") yield return null;
        if (recDir == "") yield return Wait(30f);
        Quit();
    }
}
