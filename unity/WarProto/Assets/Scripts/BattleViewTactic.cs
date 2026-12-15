using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using static Unity.Mathematics.math;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TPhase = UnityEngine.InputSystem.TouchPhase;
using F4 = Unity.Mathematics.float4x4;
using Q = Unity.Mathematics.quaternion;

// Gate 2: the tactical view. TACTIC lifts the camera high over the castle and slows the battle to a quarter
// (in the day nothing moves at all). Pick squads by card, by tapping them, or by dragging a box round them;
// tap the ground to send them, drag a line to have them walk it (they end facing the way the line ends);
// pinch to make the line wider or deeper. HOLD / CHARGE / FOLLOW act on the picked squads.
public partial class BattleView
{
    bool tac; float tacK;                         // tactical view on; 0..1 blend of the camera
    float3 tacPivot = float3(10, 0, 168), tacPv = float3(10, 0, 168); float tacDist = 250f, tacDv = 250f;
    readonly List<int> tsel = new List<int>();
    readonly List<float2> tpath = new List<float2>();
    int tId = -99; Vector2 tDown, tNow; bool tMoved, tBox; float2 tGround0;
    int t2a = -99, t2b = -99; float pinch0, pinchNow, tacDist0; Vector2 mid0; float3 pivot0; bool pinching;
    float widthMul = 1f, widthShow = -10f;
    const float TacSlow = .25f;

    Rect TacR => new Rect(Screen.width - 116 * Ui, 114 * Ui + max(50 * Ui, Mm(9f)) + 6 * Ui, 110 * Ui, max(50 * Ui, Mm(9f)));
    float TacBtnH => max(56 * Ui, Mm(9.5f));
    Rect TacBtnR(int k, int n) { float gap = 6 * Ui, w = (Screen.width - 12 * Ui - gap * (n - 1)) / n; return new Rect(6 * Ui + k * (w + gap), CardsTop - TacBtnH - 8 * Ui, w, TacBtnH); }
    static readonly string[] TacBtn = { "HOLD\n<size=10>stand here</size>", "CHARGE\n<size=10>nearest foe</size>", "FOLLOW\n<size=10>the lord</size>", "WIDER", "DEEPER", "CLEAR" };

    void TacToggle(bool on)
    {
        tac = on; tsel.Clear(); tpath.Clear(); tId = t2a = t2b = -99;
        if (on && sim != null && sim.lordU >= 0) { tacPivot = float3(clamp(sim.LordPos.x, -120f, 140f), 0, 168f); if (tacK < .05f) { tacPv = tacPivot; tacDv = tacDist; } }
    }

    // ---- camera: blended from wherever the lord's camera is ----
    void TacBlend()
    {
        float dt = Time.unscaledDeltaTime;
        tacK = Mathf.MoveTowards(tacK, tac ? 1f : 0f, dt / .7f);
        if (tacK <= 0.0001f) return;
        float k = tacK * tacK * (3f - 2f * tacK);
        float sm = 1f - Mathf.Exp(-dt * 4f); tacPv = lerp(tacPv, tacPivot, sm); tacDv = lerp(tacDv, tacDist, sm);   // pans and zooms ease in
        float pr = radians(56f);
        Vector3 piv = new Vector3(tacPv.x, 0, tacPv.z);
        Vector3 tp = piv + new Vector3(0, sin(pr), -cos(pr)) * tacDv;
        Quaternion tr = Quaternion.LookRotation(piv - tp);
        cam.transform.SetPositionAndRotation(Vector3.Lerp(cam.transform.position, tp, k), Quaternion.Slerp(cam.transform.rotation, tr, k));
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, 50f, k);
        if (rig != null) rig.gameObject.SetActive(fp && k < .5f);
    }

    bool TacGround(Vector2 gp, out float2 w)
    {
        var ray = cam.ScreenPointToRay(new Vector3(gp.x, Screen.height - gp.y, 0));
        w = 0; if (ray.direction.y > -.02f) return false;
        float h = 0;
        for (int it = 0; it < 3; it++) { float t = (h - ray.origin.y) / ray.direction.y; var p = ray.origin + ray.direction * t; w = float2(p.x, p.z); h = W.Height(p.x, p.z); }
        return true;
    }

    int PickSquad(float2 w)
    {
        int best = -1; float bd = 9f;
        foreach (int s in cards) { var q = sim.sq[s]; if (q.alive == 0) continue; float d = distance(q.centroid, w) - sqrt(q.alive) * .3f; if (d < bd) { bd = d; best = s; } }
        return best;
    }

    // ---- orders to the picked squads: side by side along a line through the target, facing `face` ----
    int FilesOf(int s) { var q = sim.sq[s]; int f0 = max(1, (int)round(sqrt(q.alive * 2.5f))); return clamp((int)round(f0 * widthMul), 1, max(1, q.alive)); }
    float WidthOf(int s) => FilesOf(s) * sim.sq[s].spacing + 3f;

    void TacSend(float2 p, float2 face)
    {
        if (tsel.Count == 0) return;
        float2 right = float2(face.y, -face.x); float total = 0; foreach (int s in tsel) total += WidthOf(s);
        float x = -total * .5f;
        foreach (int s in tsel)
        {
            float wdt = WidthOf(s); float2 at = p + right * (x + wdt * .5f); x += wdt;
            if (day && !realmPrepView) { DayPlace(s, at, face); continue; }
            sim.TacMove(s, at, face, FilesOf(s)); ack[s] = Time.time;
        }
    }

    void TacSendPath(List<float2> pts)
    {
        if (tsel.Count == 0 || pts.Count < 2) return;
        var sm = Smooth(pts);
        float2 face = normalizesafe(sm[sm.Count - 1] - sm[sm.Count - 2], float2(0, -1));
        if (day && !realmPrepView) { TacSend(sm[sm.Count - 1], face); return; }
        float total = 0; foreach (int s in tsel) total += WidthOf(s);
        float x = -total * .5f;
        foreach (int s in tsel)
        {
            float wdt = WidthOf(s), off = x + wdt * .5f; x += wdt;
            var mine = new List<float2>();
            for (int k = 0; k < sm.Count; k++)
            {
                float2 d = normalizesafe(sm[min(k + 1, sm.Count - 1)] - sm[max(k - 1, 0)], face);
                mine.Add(sm[k] + float2(d.y, -d.x) * off);
            }
            sim.TacPath(s, mine, face, FilesOf(s)); ack[s] = Time.time;
        }
    }

    // a drawn line, resampled every 5 m and rounded off (two passes of corner cutting)
    static List<float2> Smooth(List<float2> pts)
    {
        var r = new List<float2> { pts[0] };
        for (int k = 1; k < pts.Count; k++) if (distance(pts[k], r[r.Count - 1]) >= 5f || k == pts.Count - 1) r.Add(pts[k]);
        for (int pass = 0; pass < 2 && r.Count > 2; pass++)
        {
            var o = new List<float2> { r[0] };
            for (int k = 0; k < r.Count - 1; k++) { o.Add(lerp(r[k], r[k + 1], .25f)); o.Add(lerp(r[k], r[k + 1], .75f)); }
            o.Add(r[r.Count - 1]); r = o;
        }
        return r;
    }

    void TacButton(int k)
    {
        switch (k)
        {
            case 0: foreach (int s in tsel) { if (!day || realmPrepView) sim.TacHold(s); ack[s] = Time.time; } break;
            case 1: foreach (int s in tsel) { if (!day || realmPrepView) sim.TacCharge(s); ack[s] = Time.time; } break;
            case 2: foreach (int s in tsel) { if (!day || realmPrepView) sim.TacFollow(s); ack[s] = Time.time; } break;
            case 3: case 4:
                widthMul = clamp(widthMul * (k == 3 ? 1.25f : .8f), .4f, 2.5f); widthShow = Time.time; Reform(); break;
            case 5: tsel.Clear(); break;
        }
    }

    // a new width for the picked squads, where they are going
    void Reform()
    {
        foreach (int s in tsel)
        {
            var q = sim.sq[s];
            if (day && !realmPrepView) { DayPlace(s, q.centroid, q.fwd); continue; }
            if (sim.HasPath(s)) continue;
            sim.TacMove(s, sim.HomeOf(s), q.destFwd, FilesOf(s));
        }
    }

    // ---- input ----
    bool TacPressUi(Vector2 gp)
    {
        if (!day && !RealmWave && TacR.Contains(gp)) { TacToggle(!tac); return true; }
        if (!tac) return false;
        if (tsel.Count > 0) for (int k = 0; k < 6; k++) { if (day && k <= 2) continue; if (TacBtnR(k, 6).Contains(gp)) { TacButton(k); return true; } }
        for (int k = 0; k < cards.Count; k++) if (CardR(k).Contains(gp)) { int s = cards[k]; if (tsel.Contains(s)) tsel.Remove(s); else tsel.Add(s); return true; }
        if (AllR.Contains(gp)) { tsel.Clear(); tsel.AddRange(cards); return true; }
        return false;
    }

    void TacDown(Vector2 gp, int id)
    {
        if (spDir != "") spLog.Add($"{SpNow:0}s tac press {gp.x:0},{gp.y:0} day {day} stage {dayStage} prep {realmPrepView}");
        if (day && DayPress(gp)) return;
        if (TacPressUi(gp)) return;
        tId = id; tDown = tNow = gp; tMoved = false; tpath.Clear();
        tBox = false;
        if (TacGround(gp, out var w)) { tGround0 = w; int s = PickSquad(w); tBox = tsel.Count == 0 && s < 0; if (!tBox) tpath.Add(w); }
    }
    void TacMove2(Vector2 gp)
    {
        tNow = gp; if ((gp - tDown).magnitude > 14 * Ui) tMoved = true;
        if (tMoved && !tBox && tsel.Count > 0 && TacGround(gp, out var w) && (tpath.Count == 0 || distance(w, tpath[tpath.Count - 1]) > 1.5f)) tpath.Add(w);
    }
    void TacUp(Vector2 gp)
    {
        if (!tMoved)
        {   // a tap: a squad picks it; the ground sends whoever is picked
            if (TacGround(gp, out var w))
            {
                int s = PickSquad(w);
                if (s >= 0) { if (tsel.Count == 1 && tsel[0] == s) tsel.Clear(); else if (tsel.Contains(s)) tsel.Remove(s); else { tsel.Clear(); tsel.Add(s); } }
                else if (tsel.Count > 0)
                {
                    float2 c = 0; foreach (int q in tsel) c += sim.sq[q].centroid; c /= tsel.Count;
                    float2 face = w.y > W.WallZ + 2f ? float2(0, -1) : normalizesafe(w - c, float2(0, -1));
                    TacSend(w, face);
                }
            }
        }
        else if (tBox)
        {
            var r = Rect.MinMaxRect(Mathf.Min(tDown.x, gp.x), Mathf.Min(tDown.y, gp.y), Mathf.Max(tDown.x, gp.x), Mathf.Max(tDown.y, gp.y));
            tsel.Clear(); foreach (int s in cards) if (sim.sq[s].alive > 0 && r.Contains(Scr(sim.sq[s].centroid, 1f))) tsel.Add(s);
        }
        else if (tsel.Count > 0 && tpath.Count >= 2) TacSendPath(new List<float2>(tpath));
        tId = -99; tpath.Clear(); tBox = false;
    }

    void TacInput()
    {
        RefreshCards();
        sim.lordTank = true; sim.lordTurn = 0; sim.lordThrottle = 0;   // the lord reins in while you look down on the field
        var ts = ETouch.activeTouches;
        if (ts.Count >= 2)
        {   // two fingers: pinch the picked squads' width, or zoom and pan
            var a = ts[0]; var b = ts[1];
            Vector2 pa = G(a.screenPosition), pb = G(b.screenPosition); float d = (pa - pb).magnitude; Vector2 mid = (pa + pb) * .5f;
            if (!pinching || a.touchId != t2a || b.touchId != t2b) { pinching = true; t2a = a.touchId; t2b = b.touchId; pinch0 = d; mid0 = mid; pivot0 = tacPivot; tacDist0 = tacDist; tId = -99; tpath.Clear(); }
            pinchNow = d;
            if (tsel.Count > 0) { widthShow = Time.time; }
            else { tacDist = clamp(tacDist0 * pinch0 / max(1f, d), 90f, 330f); var dm = (mid - mid0) * tacDist / (Screen.height * .9f); tacPivot = pivot0 + float3(-dm.x, 0, dm.y); }
            return;
        }
        if (pinching)
        {
            pinching = false;
            if (tsel.Count > 0 && pinch0 > 1f) { widthMul = clamp(widthMul * pinchNow / pinch0, .4f, 2.5f); Reform(); }
        }
        foreach (var t in ts)
        {
            Vector2 gp = G(t.screenPosition); int id = t.touchId;
            if (t.phase == TPhase.Began) TacDown(gp, id);
            else if ((t.phase == TPhase.Moved || t.phase == TPhase.Stationary) && id == tId) TacMove2(gp);
            else if ((t.phase == TPhase.Ended || t.phase == TPhase.Canceled) && id == tId) TacUp(gp);
        }
        if (ts.Count == 0)
        {
            var m = Mouse.current; var kb = Keyboard.current;
            if (m != null)
            {
                Vector2 gp = G(m.position.ReadValue());
                if (m.leftButton.wasPressedThisFrame) TacDown(gp, -1);
                else if (m.leftButton.isPressed && tId == -1) TacMove2(gp);
                else if (m.leftButton.wasReleasedThisFrame && tId == -1) TacUp(gp);
                if (m.rightButton.isPressed) { var dm = m.delta.ReadValue() * tacDist / (Screen.height * .9f); tacPivot += float3(-dm.x, 0, -dm.y); }
                float sc = m.scroll.ReadValue().y;
                if (sc != 0) { if (tsel.Count > 0) { widthMul = clamp(widthMul * (sc > 0 ? 1.1f : .9f), .4f, 2.5f); widthShow = Time.time; Reform(); } else tacDist = clamp(tacDist * (sc > 0 ? .9f : 1.1f), 90f, 330f); }
            }
            if (kb != null && kb.tKey.wasPressedThisFrame && !day && !RealmWave) TacToggle(!tac);
        }
        tacPivot = float3(clamp(tacPivot.x, -180f, 180f), 0, clamp(tacPivot.z, 40f, 240f));
    }

    // ---- world markers in the tactical view (FX boxes from `n` on) ----
    int TacFx(int n, int cap)
    {
        if (tacK < .05f) return n;
        void P(float3 c, Q r, float3 s, float4 col) { if (n < cap) { boxM[offFx + n] = F4.TRS(c, r, s); boxC[offFx + n] = col; n++; } }
        float now = Time.time;
        foreach (int s in tsel)
        {   // a gold ring round each picked squad, and its line to where it is going
            var q = sim.sq[s]; if (q.alive == 0) continue;
            float rr = 2f + sqrt(q.alive) * .9f;
            for (int j = 0; j < 12; j++) { float a = j * PI / 6 + now * .6f; float2 p = q.centroid + float2(cos(a), sin(a)) * rr; P(float3(p.x, W.Height(p.x, p.y) + .4f, p.y), Q.RotateY(-a), float3(.35f, .3f, 2.2f), float4(1, .85f, .2f, 1)); }
            // the front it will form at its destination: one bar per file
            float2 dst = sim.HomeOf(s), f = q.order == (byte)Ord.Move ? q.destFwd : q.fwd, rt = float2(f.y, -f.x); int F = FilesOf(s);
            float wdt = F * q.spacing;
            P(float3(dst.x, W.Height(dst.x, dst.y) + .3f, dst.y), Q.RotateY(atan2(rt.x, rt.y)), float3(.3f, .25f, wdt), float4(1, .95f, .5f, 1));
            P(float3(dst.x + f.x * 1.5f, W.Height(dst.x, dst.y) + .3f, dst.y + f.y * 1.5f), Q.RotateY(atan2(f.x, f.y)), float3(.3f, .25f, 2.2f), float4(1, .95f, .5f, 1));
        }
        // walking paths: chevrons running along them
        for (int s = 0; s < sim.S; s++)
        {
            if (!sim.HasPath(s)) continue; var path = sim.PathOf(s); float2 prev = sim.sq[s].anchor;
            float ph = (now * 6f) % 4f;
            for (int k = 0; k < path.Count; k++)
            {
                float2 b = path[k]; float L = distance(prev, b); float2 d = (b - prev) / max(L, 1e-3f); float yaw = atan2(d.x, d.y);
                for (float t = ph; t < L; t += 4f) { float2 p = prev + d * t; P(float3(p.x, W.Height(p.x, p.y) + .35f, p.y), Q.RotateY(yaw), float3(.5f, .2f, 1.6f), float4(.4f, .8f, 1f, 1)); }
                ph = (ph - L % 4f + 4f) % 4f; prev = b;
            }
        }
        // the line being drawn
        for (int k = 1; k < tpath.Count; k++) { float2 a = tpath[k - 1], b = tpath[k], m = (a + b) * .5f, d = b - a; P(float3(m.x, W.Height(m.x, m.y) + .5f, m.y), Q.RotateY(atan2(d.x, d.y)), float3(.5f, .25f, length(d) + .2f), float4(1, 1, 1, 1)); }
        return n;
    }

    // ---- GUI in the tactical view ----
    void TacGui()
    {
        float U = Ui;
        if (!day && !RealmWave) Fill(TacR, tac ? new Color(.85f, .65f, .15f, .9f) : new Color(0, 0, 0, .55f));
        if (!day && !RealmWave) Lb(TacR, tac ? "<b>TACTIC</b>\n<size=" + (int)(10 * U) + ">back to the lord</size>" : "<b>TACTIC</b>\n<size=" + (int)(10 * U) + ">view from above</size>", stTag);
        if (tacK < .5f || (day && dayStage != 2)) return;
        // squad tags
        foreach (int s in cards)
        {
            var q = sim.sq[s]; if (q.alive == 0) continue;
            var p = Scr(q.centroid, 4f); if (p.x < -100) continue;
            bool on = tsel.Contains(s);
            var r = new Rect(p.x - 34 * U, p.y - 16 * U, 68 * U, 20 * U);
            Fill(r, on ? new Color(.95f, .75f, .15f, .9f) : new Color(.1f, .2f, .45f, .7f));
            Lb(r, $"<size={(int)(10 * U)}>{Icon(q, s == sim.guardSq)} {q.alive}</size>", stTag);
        }
        if (tBox && tMoved) { var r = Rect.MinMaxRect(Mathf.Min(tDown.x, tNow.x), Mathf.Min(tDown.y, tNow.y), Mathf.Max(tDown.x, tNow.x), Mathf.Max(tDown.y, tNow.y)); Fill(r, new Color(1, .9f, .3f, .15f)); Fill(new Rect(r.x, r.y, r.width, 2), new Color(1, .9f, .3f)); Fill(new Rect(r.x, r.yMax - 2, r.width, 2), new Color(1, .9f, .3f)); Fill(new Rect(r.x, r.y, 2, r.height), new Color(1, .9f, .3f)); Fill(new Rect(r.xMax - 2, r.y, 2, r.height), new Color(1, .9f, .3f)); }
        if (tsel.Count > 0)
            for (int k = 0; k < 6; k++)
            {
                if (day && k <= 2) continue;
                var r = TacBtnR(k, 6); Color c = k == 0 ? new Color(.25f, .55f, .3f, .92f) : k == 1 ? new Color(.75f, .25f, .2f, .92f) : k == 2 ? new Color(.2f, .45f, .85f, .92f) : new Color(.15f, .15f, .15f, .85f);
                Fill(r, c); Lb(r, TacBtn[k].Replace("size=10", "size=" + (int)(10 * U)), stTag);
            }
        if (Time.time - widthShow < 1.2f && tsel.Count > 0) Lb(new Rect(0, Screen.height * .2f, Screen.width, 30 * U), $"line width x{(pinching && pinch0 > 1 ? widthMul * pinchNow / pinch0 : widthMul):0.0}", stBig2);
        string hint = day ? "DAY — tap squads (or drag a box), tap the ground to set them there. Tap a site to build."
            : tsel.Count == 0 ? "TACTIC — time runs at a quarter. Tap a squad or drag a box round them"
            : "tap the ground to send them · drag a line to walk it · pinch for a wider line";
        float hy = CardsTop - (tsel.Count > 0 ? TacBtnH + 8 * U : 0) - 30 * U;
        Fill(new Rect(0, hy, Screen.width, 24 * U), new Color(0, 0, 0, .35f));
        Lb(new Rect(0, hy, Screen.width, 24 * U), $"<size={(int)(11 * U)}>{hint}</size>", stBig2);
    }
}
