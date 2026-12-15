using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using static Unity.Mathematics.math;
using IPhase = UnityEngine.InputSystem.TouchPhase;

// Gate 5b: the self-play check (-warSelfPlay dir -warSave file [-warDpi n]). The game plays itself through simulated touches
// on a virtual touchscreen (the same input path as a phone): a fresh save, only what the on-screen guide asks in the first
// day, wave 1 with the stick, ALL FOLLOW and CHARGE, the wave's end, the next day. It never touches the camera. It keeps
// frames, the frame times, how the camera moved, whether the lord was ever hidden, every English word drawn, and the
// buttons' sizes, and writes results.md. The statics live on across the scene reloads of the real game flow.
public partial class BattleView
{
    static string spDir = "", spGuide = "", spLastGuide = "";
    static Touchscreen spTs;
    static float spT0 = -1f; static int spShots, spTaps, spDays, spNights, spFrames, spHidden, spJumps, spCamFrames;
    static float spLeadMax, spLeadT, spIdle, spNear;   // gate 5b: the lord's speed over his slowest following squad's jog, while leading (no gallop, no charge)
    static float spYawMax, spYawRateMax;
    static readonly List<float> spDt = new List<float>();
    static readonly List<string> spLog = new List<string>(), spGuides = new List<string>();
    static readonly Dictionary<string, string> spEnglish = new Dictionary<string, string>();
    static readonly Dictionary<string, float> spBtnMin = new Dictionary<string, float>();
    static readonly HashSet<string> spOverlap = new HashSet<string>();
    static readonly Regex spTag = new Regex("<[^>]*>"), spWord = new Regex("[A-Za-z]{2,}");
    static readonly HashSet<string> spOk = new HashSet<string> { "Lv", "HP" };
    bool spStick, spCmp; Vector2 spStickO; float spLastYaw = -999f; int spSceneFrames;

    static void TextAudit(string t)
    {
        if (!Loc.Ko || spEnglish.Count > 60) return;
        var plain = spTag.Replace(t, "");
        foreach (Match m in spWord.Matches(plain)) if (!spOk.Contains(m.Value) && !spEnglish.ContainsKey(m.Value)) spEnglish[m.Value] = plain.Replace("\n", " / ");
    }

    void SelfPlayStart()
    {
        spDir = Arg("-warSelfPlay", ""); if (spDir == "") return;
        Directory.CreateDirectory(Path.Combine(spDir, "frames"));
        if (spTs == null) spTs = InputSystem.AddDevice<Touchscreen>();
        if (spT0 < 0) { spT0 = Time.realtimeSinceStartup; spLog.Add($"start: {Screen.width}x{Screen.height}, targetFrameRate {Application.targetFrameRate}, vSync {QualitySettings.vSyncCount}, dpi as {dpiOv}"); }
        StartCoroutine(SelfPlay()); StartCoroutine(SpFrames());
    }

    void SpShot(string n) { spShots++; ScreenCapture.CaptureScreenshot(Path.Combine(spDir, n + ".png")); }
    float SpNow => Time.realtimeSinceStartup - spT0;

    // every frame: the frame time, the camera's turn, whether he can be seen
    void SelfPlayFrame()
    {
        spSceneFrames++;
        if (spSceneFrames > 30) spDt.Add(Time.unscaledDeltaTime * 1000f);
        if (spGuide != spLastGuide) { spLastGuide = spGuide; if (spGuide != "") spGuides.Add($"{SpNow:0}s  {spGuide}"); }
        spGuide = "";
        if (!lordMode || sim == null || sim.lordU < 0 || fp || cam == null) return;
        float y = cam.transform.eulerAngles.y;
        if (spLastYaw > -900f && spSceneFrames > 30 && !spCmp && ffTo <= sim.time && !tac && Time.frameCount - camCutFrame > 1)
        {
            float d = abs(Mathf.DeltaAngle(spLastYaw, y)); spCamFrames++;
            spYawMax = max(spYawMax, d); spYawRateMax = max(spYawRateMax, d / max(Time.unscaledDeltaTime, 1e-3f));
            var a = sim.u[sim.lordU];
            if (d > 3f) { spJumps++; if (spJumps < 25) spLog.Add($"{SpNow:0.0}s camera turned {d:0.0} deg in a frame (lord at {a.pos.x:0},{a.pos.z:0}, speed {sim.lordSpeed:0.0}, mode {camMode}, scene frame {spSceneFrames})"); }
            if (!day && !sim.lordSprint && sim.chargeT <= 0 && sim.lordSpeed > .5f)
            {
                float slow = 99f; for (int q = 0; q < sim.S; q++) if (sim.Following(q) && sim.sq[q].alive > 0 && math.distance(sim.sq[q].centroid, a.pos.xz) < 60f) slow = Mathf.Min(slow, W.S(sim.sq[q].typ).speed * BattleSim.FollowJog);
                if (slow < 99f) { spLeadMax = Mathf.Max(spLeadMax, sim.lordSpeed / slow); spLeadT += Time.deltaTime; }
            }
            if (!SegClear(new Vector3(a.pos.x, a.pos.y + 1.6f, a.pos.z), cam.transform.position)) { spHidden++; if (spHidden % 30 == 1 && spHidden < 400) spLog.Add($"{SpNow:0.0}s lord hidden at {a.pos.x:0},{a.pos.z:0} (camera {cam.transform.position.x:0},{cam.transform.position.y:0},{cam.transform.position.z:0})"); }
        }
        spLastYaw = y;
    }

    // the first 90 seconds: a frame each second
    IEnumerator SpFrames()
    {
        while (SpNow < 92f) { int n = (int)SpNow; if (n > spFrames) { spFrames = n; ScreenCapture.CaptureScreenshot(Path.Combine(spDir, "frames", $"f{n:000}.png")); } yield return null; }
    }

    // ---- simulated touches (GUI coordinates in, screen coordinates out) ----
    static void TouchEv(int id, IPhase ph, Vector2 gp) => InputSystem.QueueStateEvent(spTs, new TouchState { touchId = id, phase = ph, position = new Vector2(gp.x, Screen.height - gp.y) });
    IEnumerator STap(Vector2 gp)
    {
        spTaps++; demoFinger = gp; demoFingerT = Time.time;
        if (dayStage != 2 && spTaps % 5 == 0) spLog.Add($"{SpNow:0}s tap {gp.x:0},{gp.y:0}: touches {UnityEngine.InputSystem.EnhancedTouch.Touch.activeTouches.Count}, tac {tac}, lordU {sim?.lordU}, bot {lordBot}, set {setOpen}");
        TouchEv(9, IPhase.Began, gp); yield return null; yield return null; TouchEv(9, IPhase.Ended, gp); yield return null; yield return null;
    }
    void StickTo(Vector2 d)
    {
        if (!spStick) { spStick = true; spStickO = new Vector2(Screen.width * .19f, Screen.height * .68f); TouchEv(3, IPhase.Began, spStickO); return; }
        TouchEv(3, IPhase.Moved, spStickO + d * StickRad * .95f);
    }
    void StickOff() { if (!spStick) return; spStick = false; TouchEv(3, IPhase.Ended, spStickO); }
    // a direction on the ground, as the thumb would push it on the screen (the camera's facing)
    Vector2 ScreenDir(float2 d)
    {
        float yr = radians(cam.transform.eulerAngles.y); float2 rt = float2(cos(yr), -sin(yr)), fw = float2(sin(yr), cos(yr)); d = normalizesafe(d);
        return new Vector2(dot(d, rt), -dot(d, fw));
    }
    // through the gate when the wall stands between him and where he is going (as a player would ride)
    float2 RouteVia(float2 p)
    {
        float2 l = sim.LordPos; bool lin = l.y > W.WallZ + .5f, tin = p.y > W.WallZ;
        if (lin == tin) return p;
        float2 gin = float2(W.GateX, W.WallZ + 8f), gout = float2(W.GateX, W.WallZ - 8f);
        if (abs(l.x - W.GateX) < 3f && abs(l.y - W.WallZ) < 9f) return lin ? gout : gin;
        return lin ? gin : gout;
    }
    IEnumerator RideTo(float2 p, float stopR, float maxT)
    {
        float t = 0;
        while (t < maxT && sim.outcome == 0) { float2 d = RouteVia(p) - sim.LordPos; float l = length(d); if (length(p - sim.LordPos) < stopR) break; StickTo(ScreenDir(d) * (l > 7f ? 1f : .55f)); t += Time.deltaTime; yield return null; }
        StickOff(); yield return null;
    }

    void SpButtons(string when)
    {
        float dpi = dpiOv > 0 ? dpiOv : Screen.dpi > 0 ? Screen.dpi : 160f;
        var l = ButtonRects();
        foreach (var (n, r) in l)
        {
            float dp = min(r.width, r.height) * 160f / dpi; string k = Regex.Replace(n, "[0-9]+$", "#");
            if (!spBtnMin.TryGetValue(k, out var v) || dp < v) spBtnMin[k] = dp;
        }
        for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++) if (l[i].Item2.Overlaps(l[j].Item2)) spOverlap.Add($"{when}: {l[i].Item1} x {l[j].Item1}");
    }

    // the old camera and the two new ones, at the same moment
    IEnumerator CamCompare(string tag)
    {
        spCmp = true; int keep = camMode;
        foreach (int m in new[] { 2, 1, 0 }) { camMode = m; camInit = false; if (m == 2) camYaw = degrees(sim.lordYaw); yield return Wait(.7f); SpShot($"cam_{tag}_{CamName[m].Replace(' ', '_').ToLower()}"); yield return null; }
        camMode = keep; camInit = false; yield return null; spCmp = false;
    }

    IEnumerator SelfPlay()
    {
        TouchEv(3, IPhase.Ended, Vector2.one); TouchEv(9, IPhase.Ended, Vector2.one);   // nothing held over from the last scene
        while (sim == null || !lordMode) yield return null;
        yield return Wait(1.2f);
        while (true)
        {
            if (!realmPrepView && !day && sim.outcome == 0 && camp != null && camp.inWave) { yield return SpNight(); yield break; }
            if (sim.outcome != 0) { yield return Wait(1.5f); SpShot($"n{spNights}_end"); yield return STap(new Vector2(Screen.width * .5f, Screen.height * .5f)); yield return Wait(2f); continue; }
            if (dayStage == 0) { SpShot($"d{spDays + 1}_report"); spLog.Add($"{SpNow:0}s report screen"); yield return STap(DayCenterBtn.center); yield return Wait(1f); continue; }
            if (dayStage == 1) { SpShot($"d{spDays + 1}_perk"); yield return STap(PerkR(0).center); yield return Wait(1f); continue; }
            if (dayStage == 3) { SpFinish("the chapter ended"); yield break; }
            if (realmPrepView && dayStage == 2) { spDays++; if (spDays == 1) yield return SpDayOne(); else { yield return SpDayTwo(); yield break; } yield return Wait(3f); continue; }
            yield return null;
        }
    }

    // a fresh save: only what the guide bar asks
    IEnumerator SpDayOne()
    {
        spLog.Add($"{SpNow:0}s day 1 (guide {(GuideOn ? "on" : "off")})");
        yield return Wait(1f); SpShot("d1_1_start"); SpButtons("day start");
        yield return CamCompare("day");
        float t0 = Time.time;
        while (camp.blds.Count == 0 && Time.time - t0 < 60f)
        {
            if (ctx == 1 && distance(ctxCell, GuideCell) < 1f)
            {
                yield return Wait(.5f); SpShot("d1_2_offer"); SpButtons("build offer");
                var b = CtxBtn(Realm.Barracks, 3).center; yield return STap(b); spLog.Add($"{SpNow:0}s tapped BARRACKS"); yield return Wait(1f); break;
            }
            yield return RideTo(GuideCell, 2.2f, 25f); yield return Wait(.6f);
        }
        spLog.Add($"{SpNow:0}s buildings {camp.blds.Count}");
        SpShot("d1_3_built");
        // the CONTROLS panel, once
        yield return STap(SetR.center); yield return Wait(.5f); SpShot("d1_4_controls"); SpButtons("controls panel"); yield return STap(SetClose.center); yield return Wait(.5f);
        yield return STap(WaveNowR.center); spLog.Add($"{SpNow:0}s tapped WAVE NOW");
    }

    IEnumerator SpNight()
    {
        spNights++; spLog.Add($"{SpNow:0}s night {spNights}");
        yield return Wait(1.5f); SpShot($"n{spNights}_1_start"); SpButtons("night");
        if (spNights == 1) yield return CamCompare("night");
        // the guide: push the stick, then ALL FOLLOW and CHARGE
        float t0 = Time.time, charged = -99f; bool followed = false; int shots = 0;
        while (sim.outcome == 0 && Time.time - t0 < 150f)
        {
            if (!followed && (spLastGuide.Contains("STEP 5") || (!GuideOn && Time.time - t0 > 4f))) { StickOff(); yield return STap(FollowR.center); followed = true; spLog.Add($"{SpNow:0}s tapped ALL FOLLOW"); continue; }
            int e = sim.NearestSquad(0, sim.LordPos, q => q.alive > 0 && q.order != (byte)Ord.Rout, 400f);
            if (e < 0) { StickOff(); yield return null; continue; }
            float2 d = sim.sq[e].centroid - sim.LordPos; float l = length(d);
            if (followed && l < 24f && sim.chargeCd <= 0 && sim.stam >= BattleSim.ChargeStam && Time.time - charged > 3f) { yield return STap(ChargeR.center); charged = Time.time; spLog.Add($"{SpNow:0}s tapped CHARGE at {l:0} m"); if (shots < 3) { yield return Wait(.6f); SpShot($"n{spNights}_charge{shots++}"); } continue; }
            float2 w = RouteVia(sim.sq[e].centroid) - sim.LordPos;
            if (l > 10f || length(w) > 3f) StickTo(ScreenDir(w)); else StickOff();
            if ((int)(Time.time - t0) % 40 == 20 && Time.time - t0 - (int)(Time.time - t0) < Time.deltaTime) SpShot($"n{spNights}_t{(int)(Time.time - t0)}");
            yield return null;
        }
        StickOff();
        spLog.Add($"{SpNow:0}s night {spNights}: {Time.time - t0:0}s by hand, then the bot to the end");
        lordBot = 2; ffTo = sim.time + 900f;
        while (sim.outcome == 0) yield return null;
        ffTo = 0; lordBot = -1;
        spLog.Add($"{SpNow:0}s night {spNights} over: outcome {sim.outcome}"); spIdle += sim.idleNearT; spNear += sim.nearT;
        yield return Wait(1.5f); SpShot($"n{spNights}_2_end");
        yield return STap(new Vector2(Screen.width * .5f, Screen.height * .5f));   // the scene reloads: the next self-play goes on from the report
    }

    IEnumerator SpDayTwo()
    {
        spLog.Add($"{SpNow:0}s day 2");
        yield return Wait(1.5f); SpShot("d2_1_start");
        // a second building on its own: an archery range on the next free square to the west of the first
        float2 cell = float2(-24f, 192f);   // the second square the bots use: open ground west of the gate
        yield return RideTo(cell, 2.2f, 25f); yield return Wait(.8f);
        if (ctx == 1) { SpShot("d2_2_offer"); yield return STap(CtxBtn(Realm.Range, 3).center); yield return Wait(1f); }
        SpShot("d2_3_built"); spLog.Add($"{SpNow:0}s day 2 buildings {camp.blds.Count}");
        SpFinish("done: day 1, wave 1, day 2");
    }

    void SpFinish(string why)
    {
        var o = new List<string> { "# Gate 5b self-play", "", $"Ended: {why}. Run time {SpNow:0} s, {spTaps} taps, {spShots} key shots, {spFrames + 1} frames.", "" };
        o.Add("## Log"); o.AddRange(spLog.Select(s => "- " + s)); o.Add("");
        o.Add("## Guide bar, as shown"); o.AddRange(spGuides.Select(s => "- " + s)); o.Add("");
        var dt = spDt.OrderBy(x => x).ToList();
        if (dt.Count > 0) o.Add($"## Frame time ({Screen.width}x{Screen.height}, this PC)\n- frames {dt.Count}, mean {dt.Average():0.0} ms, median {dt[dt.Count / 2]:0.0} ms, 95th {dt[(int)(dt.Count * .95f)]:0.0} ms, worst {dt[dt.Count - 1]:0.0} ms\n- Application.targetFrameRate {Application.targetFrameRate}, vSyncCount {QualitySettings.vSyncCount}\n");
        o.Add($"## Squads\n- idle near a foe: {spIdle:0} squad-seconds standing without fighting with a foe within 20 m, of {spNear:0} squad-seconds with one within 20 m\n- leading ({spLeadT:0} s, no gallop or charge): the lord at most {spLeadMax * 100f:0}% of his slowest following squad's jog\n");
        o.Add($"## Camera (the self-play never touched it)\n- frames checked {spCamFrames}; largest turn in one frame {spYawMax:0.0} deg; fastest {spYawRateMax:0} deg/s; frames turning more than 3 deg {spJumps}\n- frames the lord was hidden by the wall, a tower, the keep or a building {spHidden}\n");
        o.Add("## Buttons (smallest side, dp, laid out as on a " + (dpiOv > 0 ? $"{dpiOv:0} dpi" : "this") + " screen)");
        foreach (var kv in spBtnMin.OrderBy(k => k.Value)) o.Add($"- {kv.Key}: {kv.Value:0} dp{(kv.Value < 48f ? "  **< 48**" : "")}");
        o.Add(""); o.Add("## Buttons overlapping"); if (spOverlap.Count == 0) o.Add("- none"); else o.AddRange(spOverlap.Select(s => "- " + s));
        o.Add(""); o.Add("## English drawn on the Korean screen"); if (spEnglish.Count == 0) o.Add("- none"); else o.AddRange(spEnglish.Select(kv => $"- `{kv.Key}` in: {kv.Value}"));
        File.WriteAllText(Path.Combine(spDir, "results.md"), string.Join("\n", o) + "\n");
        Application.Quit();
    }
}
