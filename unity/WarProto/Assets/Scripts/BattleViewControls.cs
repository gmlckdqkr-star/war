using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

// Gate 5b: the controls. A follow camera that keeps its angle and never swings, a stick that appears under the thumb,
// a GALLOP button, and a small CONTROLS panel (the horse's feel, the camera, its distance; saved).
public partial class BattleView
{
    int feel, camMode; float camDist = 1f; bool setOpen; int sprintId = -99;
    static float dpiOv;   // -warDpi n: lay the buttons out as on a phone of that density (the self-play check)
    int camCutFrame = -9;   // the frame of a cut (a new scene, the report closed, a camera picked): not a swing
    Vector3 camTgt, camVel; float camD = -1f, camPitchAdd; bool camInit;
    static readonly string[] FeelName = { "QUICK", "SMOOTH", "OLD HORSE" };
    static readonly string[] FeelInfo = { "turns and stops at once", "a little softer", "wide turns, slow to stop" };
    static readonly string[] CamName = { "FROM ABOVE", "BEHIND", "OLD CAMERA", "FIRST PERSON" };
    static readonly string[] CamInfo = { "high and steady, never turns", "lower, turns slowly with him", "as in gate 5", "through his eyes" };
    int SetN(int row) => row == 1 ? 4 : 3;

    void ControlsLoad()
    {
        feel = PlayerPrefs.GetInt("feel", 0); camMode = PlayerPrefs.GetInt("cam", 0); camDist = PlayerPrefs.GetFloat("camDist", 1f);
        string a = Arg("-warCam", ""), f = Arg("-warFeel", "");
        if (a != "") camMode = int.Parse(a); if (f != "") feel = int.Parse(f);
        camMode = Mathf.Clamp(camMode, 0, 3); fp = camMode == 3; feel = Mathf.Clamp(feel, 0, 2); camDist = Mathf.Clamp(camDist, .6f, 1.6f);
        camInit = false;
    }
    void ControlsSave() { PlayerPrefs.SetInt("feel", feel); PlayerPrefs.SetInt("cam", camMode); PlayerPrefs.SetFloat("camDist", camDist); PlayerPrefs.Save(); }

    // ---- layout (every button at least 48 dp: 7.6 mm) ----
    float TopBtnH => max(24 * Ui, Mm(7.8f));
    Rect SetR => new Rect(GuideR.x - 112 * Ui, 4 * Ui, 106 * Ui, TopBtnH);
    Rect SprintR { get { var r = FlagR; return new Rect(r.x, r.y - AbH - 8 * Ui, r.width, r.height); } }
    Rect SetPanel { get { float w = min(Screen.width * .72f, 780 * Ui), h = min(Screen.height * .86f, 440 * Ui); return new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f, w, h); } }
    float SetBh => max(56 * Ui, Mm(9f));
    Rect SetBtn(int row, int k)
    {
        var p = SetPanel; int n = SetN(row); float gap = 8 * Ui, bw = (p.width - 24 * Ui - (n - 1) * gap) / n, rowH = (p.height - TopBtnH - 16 * Ui) / 3f;
        return new Rect(p.x + 12 * Ui + k * (bw + gap), p.y + TopBtnH + 12 * Ui + row * rowH + rowH - SetBh - 4 * Ui, bw, SetBh);
    }
    Rect SetClose { get { var p = SetPanel; return new Rect(p.xMax - 116 * Ui, p.y + 6 * Ui, 110 * Ui, TopBtnH); } }

    // every button on screen now (the self-play check, and the squad tags keep off them)
    List<(string, Rect)> ButtonRects()
    {
        var l = new List<(string, Rect)>();
        if (sim == null || !lordMode || lordBot >= 0) return l;
        if (setOpen) { for (int r = 0; r < 3; r++) for (int k = 0; k < SetN(r); k++) l.Add(($"set{r}{k}", SetBtn(r, k))); l.Add(("close", SetClose)); return l; }
        if (day && !realmPrepView) return l;
        l.Add(("controls", SetR)); l.Add(("guide", GuideR)); l.Add(("charge", ChargeR)); l.Add(("follow", FollowR)); l.Add(("gallop", SprintR));
        if (realmPrepView)
        {
            l.Add(("lang", LangR)); l.Add(("wave now", WaveNowR));
            if (ctx == 1) for (int k = 0; k < 3; k++) l.Add(($"build{k}", CtxBtn(k, 3)));
            else if (ctx >= 3) l.Add(("context", CtxBtn(0, 1)));
        }
        else { l.Add(("horn", HornR)); l.Add(("war cry", RallyR)); l.Add(("banner", FlagR)); }
        for (int k = 0; k < cards.Count; k++) l.Add(($"card{k}", CardR(k)));
        return l;
    }
    bool OnButton(Rect r) { foreach (var (_, b) in ButtonRects()) if (b.Overlaps(r)) return true; return false; }

    // ---- the panel ----
    void SetGui()
    {
        if (lordBot >= 0 || sim == null) return;
        float U = Ui;
        var sr = SetR; Fill(sr, setOpen ? new Color(.85f, .62f, .15f, .95f) : new Color(0, 0, 0, .6f)); Lb(sr, "<b>CONTROLS</b>", stTag);
        if (!setOpen) return;
        Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .4f));
        var p = SetPanel; Fill(p, new Color(.08f, .09f, .12f, .97f));
        Lb(new Rect(p.x, p.y + 6 * U, p.width, TopBtnH), "<b>CONTROLS</b>", stBig2);
        string[] head = { "THE HORSE", "CAMERA", "CAMERA DISTANCE" };
        for (int row = 0; row < 3; row++)
        {
            var b0 = SetBtn(row, 0);
            Lb(new Rect(p.x, b0.y - 24 * U, p.width, 22 * U), $"<b>{head[row]}</b>", stTag);
            for (int k = 0; k < SetN(row); k++)
            {
                var r = SetBtn(row, k);
                if (row < 2)
                {
                    bool on = (row == 0 ? feel : camMode) == k;
                    Fill(r, on ? new Color(.2f, .45f, .85f, .95f) : new Color(.25f, .26f, .3f, .92f));
                    Lb(r, $"<b>{(row == 0 ? FeelName : CamName)[k]}</b>\n<size={(int)(10 * U)}>{(row == 0 ? FeelInfo : CamInfo)[k]}</size>", stBig2);
                }
                else if (k == 1) Lb(r, $"<b>{camDist * 100:0} %</b>", stBig2);
                else { Fill(r, new Color(.25f, .26f, .3f, .92f)); Lb(r, k == 0 ? "<b>- CLOSER</b>" : "<b>FARTHER +</b>", stBig2); }
            }
        }
        var cr = SetClose; Fill(cr, new Color(.6f, .2f, .15f, .95f)); Lb(cr, "<b>CLOSE</b>", stTag);
    }

    bool SetPress(Vector2 gp)
    {
        if (lordBot >= 0 || sim == null) return false;
        if (!setOpen) { if (SetR.Contains(gp)) { setOpen = true; return true; } return false; }
        for (int row = 0; row < 3; row++) for (int k = 0; k < SetN(row); k++)
        {
            if (!SetBtn(row, k).Contains(gp)) continue;
            if (row == 0) feel = k; else if (row == 1) { camMode = k; fp = k == 3; camInit = false; } else camDist = clamp(camDist + (k == 0 ? -.15f : k == 2 ? .15f : 0), .6f, 1.6f);
            ControlsSave(); return true;
        }
        setOpen = false; return true;   // CLOSE, or a touch outside: shut it
    }

    // ---- the follow camera ----
    static float TopYaw => 180f;   // from above: looking out over the gate, the enemy comes from the top of the screen

    void FollowCam(Vector3 lordPos, float dt, out Vector3 cp, out Quaternion rot)
    {
        Vector3 lp = lordPos + Vector3.up * 1.2f; bool first = !camInit; if (first) camCutFrame = Time.frameCount;
        if (!camInit) { camInit = true; camTgt = lp; camVel = Vector3.zero; camD = -1f; camPitchAdd = 0; if (camMode == 0) camYaw = TopYaw; lookYaw = 0; lookPitch = 0; }
        if (Vector3.Distance(camTgt, lp) > 40f) { camTgt = lp; camVel = Vector3.zero; }   // a jump: no long glide
        camTgt = Vector3.SmoothDamp(camTgt, lp, ref camVel, .12f, 300f, max(dt, 1e-4f));
        camYaw += lookYaw; lookYaw = 0;   // a drag turns the view, and it stays where it is left
        if (camMode == 1 && sim.lordSpeed > 1.5f && lookId == -99)
        {   // behind him, slowly, and only while he rides roughly away from the camera: never round when he rides across or back
            float rel = Mathf.DeltaAngle(camYaw, degrees(sim.lordYaw));
            if (abs(rel) < 55f) camYaw += clamp(rel * (1f - Mathf.Exp(-dt * 1.2f)), -35f * dt, 35f * dt);
        }
        float pitch0 = clamp((camMode == 0 ? 52f : 38f) + lookPitch, 25f, 80f), dist = (camMode == 0 ? 21f : 15f) * camDist;
        float yr = radians(camYaw); Vector3 fwd = new Vector3(sin(yr), 0, cos(yr));
        // walls, towers, the keep and the buildings must not hide him: tip the camera up, and only then come in closer
        float addWant = -1f, dWant = dist;
        for (float add = 0; add <= 30f && addWant < 0; add += 5f) if (CamClear(lp, fwd, min(84f, pitch0 + add), dist)) addWant = add;
        if (addWant < 0) { addWant = 30f; while (dWant > 6f && !CamClear(lp, fwd, min(84f, pitch0 + 30f), dWant)) dWant -= 1f; }
        if (first) { camPitchAdd = addWant; camD = dWant; }
        camPitchAdd = lerp(camPitchAdd, addWant, 1f - Mathf.Exp(-dt * (addWant > camPitchAdd ? 22f : 1.5f)));
        camD = camD < 0 ? dWant : lerp(camD, dWant, 1f - Mathf.Exp(-dt * (dWant < camD ? 12f : 1.5f)));
        float pr = radians(min(84f, pitch0 + camPitchAdd));
        cp = camTgt - fwd * cos(pr) * camD + Vector3.up * sin(pr) * camD;
        cp.y = max(cp.y, W.Height(cp.x, cp.z) + 1.5f);
        rot = Quaternion.LookRotation(camTgt - cp);
    }

    // is the line from him to the camera free of the wall, the towers, the keep and the buildings?
    bool CamClear(Vector3 t, Vector3 fwd, float pitch, float d)
    {
        float pr = radians(pitch); Vector3 c = t - fwd * cos(pr) * d + Vector3.up * sin(pr) * d;
        return SegClear(t, c);
    }
    bool SegClear(Vector3 t, Vector3 c)
    {
        float len = Vector3.Distance(t, c);
        for (int i = 1; i <= 24; i++)
        {
            if (len * i / 24f < 3f) continue;
            Vector3 p = Vector3.Lerp(t, c, i / 24f); float h = p.y - W.Height(p.x, p.z);
            if (abs(p.z - W.WallZ) < 2.6f && abs(p.x) < W.WallHX + 3f && abs(p.x - W.GateX) > W.GateHW + 1f && h < W.WallTop + 2.2f) return false;
            for (int k = 0; k < 5; k++) if (Sq(p.x - W.TowerX(k)) + Sq(p.z - W.WallZ) < 49f && h < 13f) return false;
            if (abs(p.x - W.KeepX) < 13.5f && abs(p.z - W.KeepZ) < 13.5f && h < 19f) return false;
            if (camp != null && camp.blds != null) foreach (var b in camp.blds) if (Sq(p.x - b.x) + Sq(p.z - b.z) < 42f && h < 8.5f) return false;
        }
        return true;
    }
    static float Sq(float v) => v * v;
}
