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

// Gate 1b view: you are the lord, in the saddle.
// Left thumb holds the reins: up = on, down = pull up, sideways = turn (fast on the spot, wide at a gallop). The camera
// always sits behind the horse's head, so the screen and the stick never disagree. The right thumb only glances around;
// let go and the view swings back in 0.4 s. First person by default (VIEW switches to third).
// Squads are cards along the bottom: tap one, then a big FOLLOW / HOLD HERE / ATTACK button right above it; or drag the
// card onto the minimap (or tap the minimap) to send it there; ALL FOLLOW calls every free squad nearby.
public partial class BattleView
{
    // camera and feel
    bool fp = false;   // gate 1c: high third-person chase by default (VIEW switches to the saddle)
    int offFx; const int FxMax = 760; int lastWaveSeen; float waveMsgT = -10; int waveMsg;
    float overviewT; const float OverviewDur = 4.5f;
    float camYaw = 180f, lookYaw, lookPitch, hitstop, shake, flash, hornMsgT = -10, gallopPh, chargeKick, fovNow = 60f;
    int lastImpacts, lastKnocks, lastBump, lastChargeId;
    // input
    int stickId = -99, lookId = -99, cardId = -99; Vector2 stickO, stickP, cardDown, cardNow; bool cardDrag; int cardSq = -1;
    Vector2 stick;
    int lordSel = -1, lordBot = -1;
    readonly Dictionary<int, float> ack = new Dictionary<int, float>();
    readonly List<int> cards = new List<int>();
    // demo
    Vector2 demoFinger; float demoFingerT = -10;
    // world props
    Transform towerT, tunnelT, tunnelRim, rig; readonly List<Transform> ring = new List<Transform>();
    Transform earL, earR, mane, bannerPole, bannerTip, bannerFlag;
    // streaks
    readonly Vector3[] streak = new Vector3[30];   // x: angle, y: radius 0..1, z: speed
    readonly Vector4[] dust = new Vector4[16];     // x,y screen fraction, z,w velocity

    void LordStart()
    {
        if (Arg("-warCampaign", "1") == "1") { if (Arg("-warRealm", "1") == "1") RealmOpen(); else LordCampaignOpen(); return; }   // gate 3: the realm (gate 2: -warRealm 0, the lord's five nights)
        Begin(null); LordSetup();
    }

    void LordSetup()
    {
        Material M(Color c) { var m = new Material(flatShader); m.SetColor("_BaseColor", c); m.SetFloat("_Ground", 0); return m; }
        var wood = M(new Color(.42f, .3f, .18f)); var gold = M(new Color(1f, .82f, .25f)); var dark = M(new Color(.1f, .08f, .06f));
        var dirt = M(new Color(.42f, .32f, .2f)); var horseM = M(new Color(.4f, .29f, .19f)); var maneM = M(new Color(.18f, .12f, .08f)); var steel = M(new Color(.78f, .78f, .8f));
        Transform Prim(PrimitiveType t, Material m, string n, Transform parent = null)
        {
            var g = GameObject.CreatePrimitive(t); Destroy(g.GetComponent<Collider>()); g.GetComponent<MeshRenderer>().sharedMaterial = m; g.name = n;
            if (parent != null) g.transform.SetParent(parent, false);
            return g.transform;
        }
        towerT = Prim(PrimitiveType.Cube, wood, "SiegeTower");
        if (HasArt) { towerT.GetComponent<MeshFilter>().sharedMesh = Art("SiegeTower"); towerT.GetComponent<MeshRenderer>().sharedMaterial = ArtMat(Color.white); }
        tunnelT = Prim(PrimitiveType.Cylinder, dirt, "TunnelMound"); tunnelRim = Prim(PrimitiveType.Cylinder, dark, "TunnelMouth");
        for (int k = 0; k < 32; k++) ring.Add(Prim(PrimitiveType.Cube, gold, "Aura"));
        // first-person rig, riding on the horse: ears and mane at the end of the neck, the banner lance in the right hand
        rig = new GameObject("LordRig").transform;
        earL = Prim(PrimitiveType.Cube, horseM, "EarL", rig); earR = Prim(PrimitiveType.Cube, horseM, "EarR", rig);
        mane = Prim(PrimitiveType.Cube, maneM, "Mane", rig);
        bannerPole = Prim(PrimitiveType.Cube, wood, "BannerPole", rig); bannerTip = Prim(PrimitiveType.Cube, steel, "BannerTip", rig);
        bannerFlag = Prim(PrimitiveType.Cube, gold, "BannerFlag", rig);
        foreach (var t in new[] { earL, earR, mane, bannerPole, bannerTip, bannerFlag }) t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        camYaw = degrees(sim.lordYaw);
        var a = sim.u[sim.lordU]; cam.transform.position = new Vector3(a.pos.x, a.pos.y + 3f, a.pos.z);
        cam.nearClipPlane = .08f;
        sim.lordTank = false; ControlsLoad();   // gate 5b: no reins: the stick is the screen
        var rng = new Unity.Mathematics.Random(7);
        for (int k = 0; k < streak.Length; k++) streak[k] = new Vector3(rng.NextFloat(0, 2 * PI), rng.NextFloat(.2f, 1f), rng.NextFloat(.8f, 1.6f));
        for (int k = 0; k < dust.Length; k++) dust[k] = new Vector4(rng.NextFloat(), rng.NextFloat(.7f, 1f), rng.NextFloat(-.6f, .6f), rng.NextFloat(.2f, .6f));
    }

    // ---------------- per frame (before the step) ----------------
    void LordFrame()
    {
        if (sim.lordU < 0) return;
        if (lordBot >= 0) { if (sim.realmPrep) sim.PrepBot(lordBot); else sim.LordBot(lordBot); return; }
        if (tac && !day && sim.outcome != 0) TacToggle(false);
        if (tac || (day && !realmPrepView)) TacInput(); else LordInput();
    }

    float LordDt(float dt)
    {
        if (sim.lordImpacts != lastImpacts)
        {
            lastImpacts = sim.lordImpacts; hitstop = .1f; shake = max(shake, .8f); flash = .22f;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (lordBot < 0) Handheld.Vibrate();   // the one buzz: the charge lands
#endif
        }
        if (sim.lordKnocks != lastKnocks) { shake = min(1.2f, shake + (sim.lordKnocks - lastKnocks) * .05f); lastKnocks = sim.lordKnocks; }
        if (sim.lordBump != lastBump) { shake = max(shake, .45f); lastBump = sim.lordBump; }
        if (sim.chargeId != lastChargeId) { lastChargeId = sim.chargeId; chargeKick = 1f; }
        float real = Time.deltaTime;
        shake = max(0, shake - real * 2.2f); flash = max(0, flash - real); chargeKick = max(0, chargeKick - real * 2.2f);
        if (hitstop > 0) { hitstop -= real; return dt * .05f; }   // the blow lands: everything holds for a beat
        float k = DuelScale(real);
        if (tac && !tacNoSlow) k = min(k, TacSlow);   // the tactical view: a quarter speed
        return dt * k;
    }

    // ---------------- layout (GUI coordinates: y down) ----------------
    float Mm(float mm) => dpiOv > 0 ? dpiOv * mm / 25.4f : Screen.dpi > 0 ? Screen.dpi * mm / 25.4f : mm * 6f * Ui;   // ~9 mm buttons: hard to miss
    float CardH => max(50 * Ui, Mm(8f));   // gate 4b: the squad cards are the second way to give orders: smaller
    float CardsTop => Screen.height - CardH - 6 * Ui;
    float CmdH => max(70 * Ui, Mm(11f));
    float MenuTop => lordSel >= 0 ? CardsTop - CmdH - 8 * Ui : CardsTop;
    Rect CardR(int k) { int n = cards.Count + 1; float gap = 5 * Ui, w = (Screen.width - 12 * Ui - gap * (n - 1)) / n; return new Rect(6 * Ui + k * (w + gap), CardsTop, w, CardH); }
    Rect AllR => CardR(cards.Count);
    Rect CmdR(int k) { float gap = 6 * Ui, w = (Screen.width - 12 * Ui - 2 * gap) / 3f; return new Rect(6 * Ui + k * (w + gap), CardsTop - CmdH - 8 * Ui, w, CmdH); }
    Rect ChargeR { get { float d = max(128 * Ui, Mm(15f)); return new Rect(Screen.width - d - 14 * Ui, MenuTop - d - 12 * Ui, d, d); } }
    Rect HornR { get { var c = ChargeR; float h = max(60 * Ui, Mm(9f)); return new Rect(c.x + c.width * .1f, c.y - h - 10 * Ui, c.width * .8f, h); } }
    Rect ViewR => new Rect(Screen.width - 116 * Ui, 114 * Ui, 110 * Ui, max(50 * Ui, Mm(9f)));
    Rect MapR => new Rect(4, 58 * Ui, 200 * Ui, 92 * Ui);   // gate 5b: up under the top bar (the threat band is gone)
    static Vector2 G(Vector2 screen) => new Vector2(screen.x, Screen.height - screen.y);   // screen (y up) -> GUI (y down)
    // gate 4b: a fixed stick, always drawn; push it and the lord rides that way on the screen
    float StickRad => max(66 * Ui, Mm(11f));
    Vector2 StickBase => new Vector2(18 * Ui + StickRad * 1.25f, CardsTop - 14 * Ui - StickRad * 1.25f);
    Rect FollowR { get { var h = HornR; return new Rect(h.x, h.y - h.height - 10 * Ui, h.width, h.height); } }
    int seenRescues; float rescueT = -9f;
    float stickRefYaw, stickDownT = -9f; bool sprintHeld, sprintKey;
    bool StickZone(Vector2 gp) => gp.x < Screen.width * .45f && gp.y > max(Screen.height * .3f, MapR.yMax + 8 * Ui) && gp.y < MenuTop - 4 * Ui;
    // gate 5b: the stick appears where the thumb lands (kept whole on the screen)
    Vector2 StickAt(Vector2 gp) { float r = StickRad; return new Vector2(clamp(gp.x, r + 6 * Ui, Screen.width - r), clamp(gp.y, max(Screen.height * .3f, MapR.yMax + 8 * Ui) + r * .5f, MenuTop - r * .6f)); }

    void RefreshCards()
    {
        cards.Clear();
        if (sim.guardSq >= 0 && sim.sq[sim.guardSq].alive > 0) cards.Add(sim.guardSq);
        for (int s = 0; s < sim.S && cards.Count < 6; s++) if (s != sim.guardSq && sim.OrderSquadOk(s)) cards.Add(s);
        if (lordSel >= 0 && !cards.Contains(lordSel)) lordSel = -1;
    }

    float2 MapToWorld(Vector2 gp)
    {
        var r = MapR; float x0 = -175, x1 = 175, z0 = W.WallZ - 80, z1 = W.WallZ + 70;
        return float2(x0 + (gp.x - r.x) / r.width * (x1 - x0), z0 + (r.yMax - gp.y) / r.height * (z1 - z0));
    }

    void Order(int s, int cmd) { sim.LordOrder(s, cmd); ack[s] = Time.time; }
    void OrderAt(int s, float2 p) { sim.LordOrderAt(s, p); ack[s] = Time.time; }

    // a press on the UI: true if it was taken
    bool LordPress(Vector2 gp, int id)
    {
        if (sim.outcome != 0) { LordNightOver(); return true; }
        if (SetPress(gp)) return true;   // gate 5b: the CONTROLS panel
        if (lordBot < 0 && SprintR.Contains(gp)) { sprintId = id; return true; }
        if (realmPrepView && dayStage == 2 && PrepPress(gp)) return true;   // gate 5: the day's buttons
        if (!RealmWave && !realmPrepView && TacR.Contains(gp)) { TacToggle(true); return true; }   // gate 3: no view from above in a wave (gate 5: nor in the day)
        if (!realmPrepView && RallyR.Contains(gp)) { DoRally(); return true; }
        if (!realmPrepView && FlagR.Contains(gp)) { DoFlag(); return true; }
        if (ChargeR.Contains(gp)) { sim.lordChargeReq = true; guideCalled = true; return true; }
        if (FollowR.Contains(gp)) { if (sim.LordFollowAll() > 0) foreach (var s in cards) if (sim.Following(s)) ack[s] = Time.time; lordSel = -1; guideCalled = true; return true; }
        if (!realmPrepView && HornR.Contains(gp)) { if (sim.LordHorn()) hornMsgT = Time.time; return true; }
        // gate 5b: the view button is gone from the screen (first person is in CONTROLS)
        if (lordSel >= 0) for (int k = 0; k < 3; k++) if (CmdR(k).Contains(gp)) { Order(lordSel, k); lordSel = -1; return true; }
        if (AllR.Contains(gp)) { if (sim.LordFollowAll() > 0) foreach (var s in cards) if (sim.Following(s)) ack[s] = Time.time; lordSel = -1; return true; }
        for (int k = 0; k < cards.Count; k++) if (CardR(k).Contains(gp)) { cardId = id; cardSq = cards[k]; cardDown = cardNow = gp; cardDrag = false; return true; }
        if (MapR.Contains(gp)) { if (lordSel >= 0) { OrderAt(lordSel, MapToWorld(gp)); lordSel = -1; } return true; }
        return false;
    }

    void CardMove(Vector2 gp) { cardNow = gp; if ((gp - cardDown).magnitude > 18 * Ui) cardDrag = true; }
    void CardUp(Vector2 gp)
    {
        if (cardDrag) { if (MapR.Contains(gp)) { OrderAt(cardSq, MapToWorld(gp)); lordSel = -1; } }
        else lordSel = lordSel == cardSq ? -1 : cardSq;   // tap: open (or close) its orders
        cardId = -99; cardSq = -1; cardDrag = false;
    }

    void Look(Vector2 d) { lookYaw = fp ? clamp(lookYaw + d.x * .22f / Ui, -110f, 110f) : Mathf.Repeat(lookYaw + d.x * .22f / Ui + 180f, 360f) - 180f; lookPitch = clamp(lookPitch - d.y * .12f / Ui, -25f, 35f); }

    void LordInput()
    {
        RefreshCards();
        var ts = ETouch.activeTouches;
        foreach (var t in ts)
        {
            Vector2 gp = G(t.screenPosition); int id = t.touchId;
            if (t.phase == TPhase.Began)
            {
                if (LordPress(gp, id)) continue;
                if (StickZone(gp) && stickId == -99) { stickId = id; stickO = StickAt(gp); stickP = gp; stickRefYaw = camYaw + lookYaw; stickDownT = Time.time; }
                else if (lookId == -99) lookId = id;
            }
            else if (t.phase == TPhase.Moved || t.phase == TPhase.Stationary)
            {
                if (id == stickId) stickP = gp;
                if (id == lookId) Look(new Vector2(t.delta.x, t.delta.y));
                if (id == cardId) CardMove(gp);
            }
            else if (t.phase == TPhase.Ended || t.phase == TPhase.Canceled)
            {
                if (id == stickId) stickId = -99;
                if (id == sprintId) sprintId = -99;
                if (id == lookId) lookId = -99;
                if (id == cardId) CardUp(gp);
            }
        }
        Vector2 key = Vector2.zero;
        if (ts.Count == 0)
        {   // mouse + keyboard (desktop, editor)
            var m = Mouse.current; var kb = Keyboard.current;
            if (m != null)
            {
                Vector2 gp = G(m.position.ReadValue());
                if (m.leftButton.wasPressedThisFrame) { if (!LordPress(gp, -1)) { if (StickZone(gp)) { stickId = -1; stickO = StickAt(gp); stickP = gp; stickRefYaw = camYaw + lookYaw; stickDownT = Time.time; } else lookId = -1; } }
                else if (m.leftButton.isPressed) { if (stickId == -1) stickP = gp; if (lookId == -1) Look(m.delta.ReadValue()); if (cardId == -1) CardMove(gp); }
                else if (m.leftButton.wasReleasedThisFrame) { if (cardId == -1) CardUp(gp); stickId = lookId = -99; if (sprintId == -1) sprintId = -99; }
                if (m.rightButton.isPressed) { Look(m.delta.ReadValue()); lookId = -2; } else if (lookId == -2) lookId = -99;
            }
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) key.y += 1;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) key.y -= 1;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) key.x += 1;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) key.x -= 1;
                if (kb.spaceKey.wasPressedThisFrame) sim.lordChargeReq = true;
                if (kb.hKey.wasPressedThisFrame && sim.LordHorn()) hornMsgT = Time.time;
                if (kb.vKey.wasPressedThisFrame) fp = !fp;
                if (kb.fKey.wasPressedThisFrame) { sim.LordFollowAll(); guideCalled = true; }
                if (kb.tKey.wasPressedThisFrame && !RealmWave && !realmPrepView) TacToggle(true);
                sprintKey = kb.leftShiftKey.isPressed;
                if (kb.rKey.wasPressedThisFrame) DoRally();
                if (kb.bKey.wasPressedThisFrame) DoFlag();
                if (lordSel >= 0) { if (kb.digit1Key.wasPressedThisFrame) Order(lordSel, 0); if (kb.digit2Key.wasPressedThisFrame) Order(lordSel, 1); if (kb.digit3Key.wasPressedThisFrame) Order(lordSel, 2); }
            }
        }
        if (key != Vector2.zero && stick == Vector2.zero) stickRefYaw = camYaw + lookYaw;   // keys: the screen as it was when they went down
        stick = key;
        if (stickId != -99) { Vector2 d = (stickP - stickO) / StickRad; d.y = -d.y; stick = d.magnitude > 1f ? d.normalized : d; }
        if (camMode != 2 && !fp) stickRefYaw = camYaw + lookYaw;   // gate 5b: the camera never swings, so the stick is the screen as it is now
        if (stick.magnitude > 1f) stick.Normalize();
        // gate 4b: the stick is the screen, not the reins: push it and he rides that way (as the screen was when the thumb went
        // down, so the camera swinging round behind him does not keep turning him). A small dead zone; let go and he stops.
        float mag = stick.magnitude < .12f ? 0 : (stick.magnitude - .12f) / .88f;   // a small dead zone, then as far as the thumb goes
        float yr = radians(stickRefYaw);
        float2 fw = float2(sin(yr), cos(yr)), rt = float2(cos(yr), -sin(yr));
        float2 dir = mag > 0 ? normalizesafe(rt * stick.x + fw * stick.y) * mag : 0;
        sim.lordTank = false; sim.lordIn = dir; sim.lordTurn = 0; sim.lordThrottle = 0;
        sim.lordSprint = sprintId != -99 || sprintKey;   // gate 5b: GALLOP held (or Shift): the squads left behind
        sim.lordFeel = feel;
    }

    // ---------------- camera ----------------
    void LordCamera()
    {
        if (sim.lordU < 0) { UpdateCamera(); return; }
        var a = sim.u[sim.lordU];
        float dt = Time.deltaTime, spd = sim.lordSpeed, sp01 = saturate(spd / BattleSim.LordMax);
        if (overviewT > 0) overviewT -= dt;
        if (lookId == -99 && (fp || camMode == 2))
        {   // first person: let go and the eyes come back ahead in ~0.4 s. Third person (gate 4b): the view you turned stays,
            // and only drifts back behind him (in ~2 s) while he rides
            float k = fp ? 1f - Mathf.Exp(-dt * 10f) : spd > 1.5f ? 1f - Mathf.Exp(-dt * .8f) : 0f;
            lookYaw -= lookYaw * k; lookPitch -= lookPitch * k;
        }
        gallopPh += dt * (spd > .4f ? lerp(6f, 14f, sp01) : 0f);
        float yawDeg = degrees(sim.lordYaw);
        if (fp || camMode == 2) camYaw = Mathf.LerpAngle(camYaw, yawDeg, 1f - Mathf.Exp(-dt * (fp ? 30f : 7f)));   // always behind the horse (gate 5b: only first person and the old camera)
        float yr = radians(camYaw + lookYaw);
        Vector3 fwd = new Vector3(sin(yr), 0, cos(yr));
        Vector3 hf = new Vector3(sin(sim.lordYaw), 0, cos(sim.lordYaw));
        float bob = Mathf.Sin(gallopPh) * (.025f + .07f * sp01), hoof = Mathf.Abs(Mathf.Sin(gallopPh * 2f)) * .012f * sp01;
        float roll = clamp(-sim.lordYawRate * 5f, -8f, 8f);
        Vector3 cp; Quaternion rot;
        if (overviewT > 0)
        {   // recorded demo: a slow pass over the castle before the ride
            float k = 1f - overviewT / OverviewDur, ang = radians(lerp(205f, 160f, k));
            Vector3 c0 = new Vector3(20f, 0, 150f);
            cp = c0 + new Vector3(sin(ang) * 120f, lerp(95f, 60f, k), cos(ang) * 120f);
            rot = Quaternion.LookRotation(c0 + new Vector3(0, 8f, 30f) - cp);
        }
        else if (fp)
        {   // the lord's eyes: the neck, the ears, the lance point ahead
            cp = new Vector3(a.pos.x, a.pos.y + 2.78f + bob + hoof, a.pos.z) + hf * (.15f + chargeKick * .45f);
            float wd = abs(cp.z - W.WallZ), pull = abs(cp.x) < W.WallHX + 2f ? saturate((3.8f - wd) / 3.8f) : 0;   // nose to the wall: step the eye back
            cp += -hf * pull * 2.6f + Vector3.up * pull * 1.1f;
            float pitch = 9f + lookPitch + Mathf.Sin(gallopPh) * .9f * sp01 + chargeKick * 7f + pull * 8f;
            rot = Quaternion.Euler(pitch, camYaw + lookYaw, roll);
        }
        else if (camMode != 2) { FollowCam(new Vector3(a.pos.x, a.pos.y, a.pos.z), dt, out cp, out rot); bob = 0; }   // gate 5b
        else
        {   // gate 1c: high chase, 8 m behind, 5 m up, looking 20 degrees down
            Vector3 hp = new Vector3(a.pos.x, a.pos.y, a.pos.z);
            cp = hp - fwd * (8f + spd * .18f) + Vector3.up * 5f;
            bool lin = a.pos.z > W.WallZ;
            if (lin && cp.z < W.WallZ + 4f) { cp.y += 3f + (W.WallZ + 4f - cp.z) * 1.2f; cp.z = W.WallZ + 4f; }   // look down over the wall, not into it
            if (!lin && cp.z > W.WallZ - 4f) { cp.y += 3f + (cp.z - (W.WallZ - 4f)) * 1.2f; cp.z = W.WallZ - 4f; }
            cp.y = Mathf.Max(cp.y, W.Height(cp.x, cp.z) + 1.5f) + bob * .4f;
            float lift = cp.y - (a.pos.y + 5f);   // raised over a wall: tip down to keep him in view
            rot = Quaternion.Euler(20f + lookPitch + chargeKick * 4f + Mathf.Atan2(Mathf.Max(0, lift), 9f) * Mathf.Rad2Deg, camYaw + lookYaw, roll * .4f);
        }
        if (shake > 0) { float s = shake * shake * (fp ? .22f : .5f); cp += new Vector3(UnityEngine.Random.Range(-s, s), UnityEngine.Random.Range(-s, s), UnityEngine.Random.Range(-s, s)); }
        cam.transform.SetPositionAndRotation(cp, rot);
        fovNow = Mathf.Lerp(fovNow, !fp && camMode != 2 ? 50f + 5f * sp01 + chargeKick * 3f : 60f + 15f * sp01 + chargeKick * 6f, 1f - Mathf.Exp(-dt * 6f));
        cam.fieldOfView = fovNow;
        pivot = float3(a.pos.x, a.pos.y, a.pos.z);
        // the rig rides on the horse (only seen in first person)
        bool up = !sim.LordDown;
        rig.gameObject.SetActive(fp && up);
        rig.SetPositionAndRotation(new Vector3(a.pos.x, a.pos.y + Mathf.Sin(gallopPh + .9f) * .05f * sp01, a.pos.z), Quaternion.Euler(0, yawDeg, 0));
        float ear = Mathf.Sin(gallopPh * .5f) * 6f;
        earL.localPosition = new Vector3(-.1f, 2.2f, 1.5f); earL.localRotation = Quaternion.Euler(-15 + ear, 0, -12); earL.localScale = new Vector3(.06f, .2f, .08f);
        earR.localPosition = new Vector3(.1f, 2.2f, 1.5f); earR.localRotation = Quaternion.Euler(-15 - ear, 0, 12); earR.localScale = new Vector3(.06f, .2f, .08f);
        mane.localPosition = new Vector3(0, 1.98f, 1.1f); mane.localRotation = Quaternion.Euler(-40f, 0, 0); mane.localScale = new Vector3(.08f, .1f, .95f);
        // the banner lance in the right hand, point forward and up, its pennant streaming
        float couch = chargeKick > 0 || sim.chargeT > 0 ? 1f : 0f;   // levelled for the charge
        float el = lerp(13f, 5f, couch);
        bannerPole.localPosition = new Vector3(.62f, 2.55f - couch * .2f, 2.1f); bannerPole.localRotation = Quaternion.Euler(-el, -7f, 0); bannerPole.localScale = new Vector3(.05f, .05f, 4.4f);
        Vector3 tip = bannerPole.localPosition + bannerPole.localRotation * new Vector3(0, 0, 2.35f);
        bannerTip.localPosition = tip; bannerTip.localRotation = bannerPole.localRotation * Quaternion.Euler(0, 0, 45f); bannerTip.localScale = new Vector3(.08f, .08f, .4f);
        bannerFlag.localPosition = bannerPole.localPosition + bannerPole.localRotation * new Vector3(.02f, -.22f, 1.75f);
        bannerFlag.localRotation = bannerPole.localRotation * Quaternion.Euler(0, Mathf.Sin(Time.time * (6f + 6f * sp01)) * (6f + 6f * sp01), 0); bannerFlag.localScale = new Vector3(.025f, .4f, .65f);
        // world props: the siege tower, the tunnel, the banner's reach
        towerT.gameObject.SetActive(sim.time > 20f);
        if (HasArt) { towerT.position = new Vector3(BattleSim.TowerX, W.Height(BattleSim.TowerX, sim.towerZ), sim.towerZ); towerT.localScale = Vector3.one; }
        else { towerT.position = new Vector3(BattleSim.TowerX, W.Height(BattleSim.TowerX, sim.towerZ) + 7.5f, sim.towerZ); towerT.localScale = new Vector3(7f, 15f, 7f); }
        float tp = sim.tunnelOpen ? 1f : sim.tunnelProg; float2 tm = BattleSim.TunnelMouth; float th = W.Height(tm.x, tm.y);
        tunnelT.gameObject.SetActive(tp > 0); tunnelRim.gameObject.SetActive(sim.tunnelOpen);
        tunnelT.position = new Vector3(tm.x, th + .2f * tp, tm.y); tunnelT.localScale = new Vector3(2f + 6f * tp, .25f * tp + .01f, 2f + 6f * tp);
        float rim = sim.tunnelDone ? .6f : 4.5f * (1 - sim.TunnelCollapse * .7f);
        tunnelRim.position = new Vector3(tm.x, th + .27f, tm.y); tunnelRim.localScale = new Vector3(rim, .05f, rim);
        for (int k = 0; k < ring.Count; k++)
        {
            float ang = k * PI * 2 / ring.Count + Time.time * .2f; float x = a.pos.x + sin(ang) * BattleSim.AuraR, z = a.pos.z + cos(ang) * BattleSim.AuraR;
            ring[k].gameObject.SetActive(up && !realmPrepView);   // gate 5b: the aura is a night thing
            ring[k].position = new Vector3(x, W.Height(x, z) + .1f, z); ring[k].localScale = new Vector3(.25f, .08f, 2.6f); ring[k].rotation = Quaternion.Euler(0, degrees(ang) + 90f, 0);
        }
        // streaks of wind and dirt: they speed up with the horse
        for (int k = 0; k < streak.Length; k++) { var s = streak[k]; s.y += dt * s.z * (.4f + 2.2f * sp01); if (s.y > 1.1f) { s.y = UnityEngine.Random.Range(.25f, .5f); s.x = UnityEngine.Random.Range(0f, 2 * PI); } streak[k] = s; }
        for (int k = 0; k < dust.Length; k++) { var d = dust[k]; d.x += d.z * dt * sp01; d.y += d.w * dt * (.5f + sp01); if (d.y > 1.05f || d.x < -.05f || d.x > 1.05f) d = new Vector4(UnityEngine.Random.Range(.15f, .85f), UnityEngine.Random.Range(.72f, .85f), UnityEngine.Random.Range(-.7f, .7f), UnityEngine.Random.Range(.3f, .7f)); dust[k] = d; }
        TacBlend();
    }

    // ---------------- render extras: thrown men, the lord's banner, the lord hidden in first person ----------------
    void LordRenderFx()
    {
        float now = sim.time;
        foreach (var (i, dir, t) in sim.knocks)
        {
            float age = now - t; const float dur = .6f;
            if (age < 0 || age > dur) continue;
            float p = age / dur, e = 1f - (1f - p) * (1f - p);
            float3 off = -dir * 3.6f * (1f - e) + float3(0, 2.4f * length(dir) * sin(PI * p), 0);
            if (HasArt) { int s = unitSlot[i]; var am = artM[s]; if (am.c3.w != 0) { am.c3.xyz += off; artM[s] = am; } continue; }
            var m = capM[i]; if (m.c3.w != 0) { m.c3.xyz += off; capM[i] = m; }
            for (int k = 0; k < 6; k++) { var b = boxM[i * 6 + k]; if (b.c3.w != 0) { b.c3.xyz += off; boxM[i * 6 + k] = b; } }
        }
        LordFx();
        if (HasArt && sim.lordU >= 0)
        {   // the model carries the great banner; in the saddle the rig stands in for him
            if (sim.lordSq >= 0) { boxM[offBanner + sim.lordSq * 2] = Unity.Mathematics.float4x4.zero; boxM[offBanner + sim.lordSq * 2 + 1] = Unity.Mathematics.float4x4.zero; }
            if (fp && overviewT <= 0) artM[unitSlot[sim.lordU]] = Unity.Mathematics.float4x4.zero;
            return;
        }
        if (sim.lordU >= 0 && sim.lordSq >= 0 && !sim.LordDown)
        {
            var a = sim.u[sim.lordU]; float3 p = a.pos;
            float3 back = -float3(sin(a.yaw), 0, cos(a.yaw)) * .5f;
            int bb = offBanner + sim.lordSq * 2;
            if (fp)
            {   // in the saddle: no rider, no lance of his own (the rig draws the banner lance), no banner behind the head
                capM[sim.lordU] = Unity.Mathematics.float4x4.zero; boxM[sim.lordU * 6 + 4] = Unity.Mathematics.float4x4.zero; boxM[sim.lordU * 6 + 5] = Unity.Mathematics.float4x4.zero;
                boxM[bb] = Unity.Mathematics.float4x4.zero; boxM[bb + 1] = Unity.Mathematics.float4x4.zero;
            }
            else
            {
                boxM[bb] = Unity.Mathematics.float4x4.TRS(p + back * 1.6f + float3(0, 3.4f, 0), Unity.Mathematics.quaternion.identity, float3(.1f, 3.6f, .1f));
                boxM[bb + 1] = Unity.Mathematics.float4x4.TRS(p + back * 2.9f + float3(0, 4.7f, 0), Unity.Mathematics.quaternion.RotateY(a.yaw + PI * .5f + .25f * sin(Time.time * 4f)), float3(.05f, .9f, 1.3f));
                boxC[bb + 1] = float4(1f, .8f, .15f, 1);
            }
        }
    }

    // world markers: a tall column over each threat (yellow -> red), the enemy's way in before each wave, sword cuts
    void LordFx()
    {
        int n = 0;
        void P(float3 c, Unity.Mathematics.quaternion r, float3 s, float4 col) { if (n < FxMax) { boxM[offFx + n] = Unity.Mathematics.float4x4.TRS(c, r, s); boxC[offFx + n] = col; n++; } }
        float now = Time.time, t = sim.time;
        for (int k = 0; k < 3; k++)
        {
            float sv = sim.sev[k]; if (sv < .12f || sim.outcome != 0) continue;
            float2 p = BattleSim.ThreatAt[k]; float h = W.Height(p.x, p.y);
            var c = Sev(sv); float pulse = sv > .6f ? .75f + .25f * sin(now * 9f) : 1f;
            float4 col = float4(c.r, c.g, c.b, 1) * pulse; col.w = 1;
            float wdt = .7f + .9f * sv;
            P(float3(p.x, h + 40f, p.y), Unity.Mathematics.quaternion.identity, float3(wdt, 64f, wdt), col);   // starts 8 m up: never in the way of the fight under it
            P(float3(p.x, h + 70.5f, p.y), Unity.Mathematics.quaternion.RotateY(now), float3(wdt * 3f, 1.2f, wdt * 3f), col);
            for (int j = 0; j < 10; j++)
            {
                float a = j * PI * .2f + now * .5f, rr = 6f + 2f * sv;
                P(float3(p.x + cos(a) * rr, h + .3f, p.y + sin(a) * rr), Unity.Mathematics.quaternion.RotateY(-a), float3(.35f, .2f, 2.6f), col);
            }
        }
        // the way they will come: for the first 10 s, and again 10 s before each later wave arrives
        float lead = t < 10f ? 1f : 0f;
        foreach (float wt in new[] { 110f, 200f }) if (t > wt - 10f && t < wt + 2f) lead = 1f;
        if (lead > 0 && sim.outcome == 0)
        {
            var paths = new[] { (float2(20, 98), float2(20, 176)), (float2(124, 62), float2(124, 176)), (float2(-100, 46), float2(-100, 172)) };
            for (int k = 0; k < 3; k++)
            {
                if (k == 2 && t < BattleSim.TunnelStart - 10f) continue;   // the sappers come later
                var (a, b) = paths[k]; float L = distance(a, b); float2 d = (b - a) / L;
                float yaw = atan2(d.x, d.y);
                for (float s = (now * 9f) % 8f; s < L; s += 8f)
                {
                    float2 q = a + d * s; float h = W.Height(q.x, q.y) + .35f; float fade = saturate(s / 10f) * saturate((L - s) / 6f);
                    float4 col = float4(1f, lerp(.55f, .2f, s / L), .1f, 1);
                    for (int sd = -1; sd <= 1; sd += 2)
                        P(float3(q.x, h, q.y) + float3(cos(yaw), 0, -sin(yaw)) * sd * .9f * fade, Unity.Mathematics.quaternion.RotateY(yaw + sd * .7f), float3(.45f, .25f, 2.4f) * fade, col);
                }
            }
        }
        foreach (var (sp, dir, st) in sim.slashes)
        {
            float age = t - st; if (age < 0 || age > .2f) continue;
            float k = age / .2f; float yaw = atan2(dir.x, dir.z);
            for (int j = 0; j < 5; j++)
            {
                float a = yaw + (j - 2) * .35f + k * .8f;
                float3 c = sp + float3(0, 1.3f + (j - 2) * .12f, 0) - dir * .6f + float3(sin(a), 0, cos(a)) * .9f;
                P(c, Unity.Mathematics.quaternion.RotateY(a + PI * .5f), float3(.06f, .06f, .55f) * (1f - k * .6f), float4(1, 1, .95f, 1));
            }
        }
        // gate 3: the dragon's fire (a stream from the beast, flames on the wall for 3 s); smoke over a work being plundered
        if (sim.Fantasy)
        {
            float ba = t - sim.breathAtT;
            if (ba >= 0 && ba < 3f)
            {
                float2 b = sim.breathAt; float h = W.Height(b.x, b.y) + (abs(b.y - W.WallZ) < 2f ? W.WallTop : 0);
                for (int j = 0; j < 48; j++)
                {
                    float a = j * 2.4f + now * 3f, rr = (j % 8) * 1.1f, up = ((now * 4f + j * .37f) % 1f) * 5f * (1f - ba / 3f);
                    P(float3(b.x + cos(a) * rr, h + up, b.y + sin(a) * rr), Unity.Mathematics.quaternion.RotateY(a), float3(.8f, 1.2f, .8f) * (1.2f - up / 6f), float4(1f, .4f + .3f * ((j % 3) / 2f), .06f, 1));
                }
                if (ba < 1.1f && sim.dragonU >= 0)
                {
                    float3 from = sim.u[sim.dragonU].pos + float3(0, 1.5f, 0), to = float3(b.x, h, b.y);
                    for (int j = 0; j < 20; j++) { float f = j / 19f; P(lerp(from, to, f) + float3(sin(now * 20f + j), 0, cos(now * 17f + j)) * f, Unity.Mathematics.quaternion.RotateY(now * 5f + j), float3(1.4f, 1.4f, 1.4f) * (.4f + 1.2f * f), float4(1f, .65f - .45f * f, .1f, 1)); }
                }
            }
            for (int k = 0; k < Realm.Plots; k++)
            {
                if (!sim.plundered[k]) continue;
                var w = Realm.PlotPos[k]; float h = W.Height(w.x, w.y);
                for (int j = 0; j < 12; j++) { float up = ((now * .8f + j * .083f) % 1f) * 16f; P(float3(w.x + sin(j * 1.7f) * 3f, h + 2f + up, w.y + cos(j * 2.3f) * 3f), Unity.Mathematics.quaternion.RotateY(j), float3(1.6f, 1.6f, 1.6f) * (1f + up * .08f), j % 3 == 0 ? float4(1f, .5f, .1f, 1) : float4(.24f, .22f, .2f, 1)); }
            }
        }
        n = GeneralFx(n, FxMax); n = TacFx(n, FxMax);
        for (; n < FxMax; n++) boxM[offFx + n] = Unity.Mathematics.float4x4.zero;
    }

    // a small class sign on each squad card: spear, shield, bow, lance
    void ClassIcon(Rect r, Squad q, bool knights)
    {
        Color c = new Color(1, 1, 1, .9f); var m = new Vector2(r.center.x, r.center.y);
        float s = r.width * .5f;
        if (knights || q.cls == (byte)Cls.Cavalry)
        {   // horse head and lance
            Line(m + new Vector2(-s * .6f, s * .8f), m + new Vector2(-s * .1f, -s * .5f), 3 * Ui, c);
            Line(m + new Vector2(-s * .1f, -s * .5f), m + new Vector2(s * .5f, -s * .2f), 3 * Ui, c);
            Line(m + new Vector2(-s, s * .2f), m + new Vector2(s, -s), 1.5f * Ui, new Color(1, .85f, .3f));
        }
        else if (q.cls == (byte)Cls.Spear) { Line(m + new Vector2(0, s), m + new Vector2(0, -s), 2 * Ui, c); Line(m + new Vector2(-s * .3f, -s * .5f), m + new Vector2(0, -s), 2 * Ui, c); Line(m + new Vector2(s * .3f, -s * .5f), m + new Vector2(0, -s), 2 * Ui, c); }
        else if (q.cls == (byte)Cls.Archer) { Line(m + new Vector2(-s * .2f, -s), m + new Vector2(s * .4f, 0), 2 * Ui, c); Line(m + new Vector2(s * .4f, 0), m + new Vector2(-s * .2f, s), 2 * Ui, c); Line(m + new Vector2(-s * .2f, -s), m + new Vector2(-s * .2f, s), 1 * Ui, c); }
        else { Fill(new Rect(m.x - s * .6f, m.y - s * .8f, s * 1.2f, s * 1.1f), c); Line(m + new Vector2(-s * .6f, s * .3f), m + new Vector2(0, s), 2 * Ui, c); Line(m + new Vector2(s * .6f, s * .3f), m + new Vector2(0, s), 2 * Ui, c); }
    }

    // ---------------- HUD ----------------
    static Color Sev(float s) => s < .35f ? Color.Lerp(new Color(.35f, .8f, .35f), new Color(1f, .8f, .2f), s / .35f) : Color.Lerp(new Color(1f, .8f, .2f), new Color(1f, .25f, .2f), (s - .35f) / .65f);

    string ThreatInfo(int k)
    {
        switch (k)
        {
            case 0: return sim.gateOpen ? $"BREACHED  {sim.gateInside} inside" : $"RAM  gate {sim.GateHpFrac * 100:0}%";
            case 1: return (sim.towerUp ? "TOWER UP" : $"tower {sim.TowerProgress * 100:0}%") + $"  {sim.eastOver} over";
            default:
                if (sim.tunnelDone) return $"COLLAPSED  {sim.westInside} inside";
                if (sim.tunnelOpen) return $"TUNNEL OPEN  {sim.westInside} inside";
                return sim.time < BattleSim.TunnelStart ? "quiet" : $"DIGGING {sim.tunnelProg * 100:0}%";
        }
    }

    void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white; }
    void Disc(Vector2 c, float rad, Color col) { GUI.color = col; GUI.DrawTexture(new Rect(c.x - rad, c.y - rad, rad * 2, rad * 2), dot); GUI.color = Color.white; }
    void Line(Vector2 a, Vector2 b, float w, Color c)
    {
        var d = b - a; float len = d.magnitude; if (len < 1) return;
        var m = GUI.matrix; GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        Fill(new Rect(a.x, a.y - w * .5f, len, w), c); GUI.matrix = m;
    }
    Vector2 Scr(float2 w, float h) { var s = cam.WorldToScreenPoint(new Vector3(w.x, W.Height(w.x, w.y) + h, w.y)); return s.z > 0 ? G(s) : new Vector2(-9999, -9999); }

    static readonly string[] IconName = { "SPEARS", "SWORDS", "ARCHERS", "HORSE", "LADDERS", "LORD", "CREW", "MILITIA", "HUNTERS", "XBOWS", "PIKES", "LONGBOWS", "H.HORSE", "OIL", "ENGINEERS", "BALLISTA", "PLATE", "ORCS", "GOBLINS", "TROLLS", "SKELETONS", "HARPIES", "CHIEF", "DRAGON" };
    static string Icon(Squad q, bool knights) => knights ? "KNIGHTS" : q.typ < IconName.Length ? IconName[q.typ] : "MEN";
    static Color TypeC(byte t)
    {
        switch (t)
        {
            case (byte)Tp.Spear: case (byte)Tp.Militia: case (byte)Tp.Pike: return new Color(.55f, .75f, 1f);
            case (byte)Tp.Sword: return new Color(.7f, .9f, .7f);
            case (byte)Tp.Archer: case (byte)Tp.Hunter: case (byte)Tp.Crossbow: case (byte)Tp.Longbow: return new Color(.95f, .85f, .5f);
            case (byte)Tp.Cavalry: case (byte)Tp.HeavyCav: return new Color(1f, .6f, .3f);
            case (byte)Tp.Oil: case (byte)Tp.Engineer: case (byte)Tp.Ballista: return new Color(.85f, .55f, .85f);
            default: return new Color(.85f, .85f, .85f);
        }
    }
    static Color IconC(Squad q, bool knights) => knights ? new Color(1f, .8f, .25f) : TypeC(q.typ);

    void LordGui()
    {
        if (day && (tac || !realmPrepView)) { DayGui(); TacGui(); if (Time.time - demoFingerT < .6f) { Disc(demoFinger, 26 * Ui, new Color(1, 1, 1, .55f)); Disc(demoFinger, 16 * Ui, new Color(1, 1, 1, .8f)); } return; }
        if (lordBot >= 0) RefreshCards();
        float U = Ui, W0 = Screen.width, H0 = Screen.height;
        float sp01 = saturate(sim.lordSpeed / BattleSim.LordMax);
        // speed: wind streaks from the vanishing point, dirt flying off the hooves
        float wa = saturate((sim.lordSpeed - 3.5f) / 5f) * (fp ? .38f : .22f) + chargeKick * .25f;
        if (wa > .01f)
        {
            var vp = new Vector2(W0 * .5f, H0 * .45f); float R = Mathf.Max(W0, H0) * .75f;
            foreach (var s in streak) { var dir = new Vector2(Mathf.Cos(s.x), Mathf.Sin(s.x)); float r0 = s.y * R, r1 = r0 + (40 + 120 * sp01) * U * s.y; Line(vp + dir * r0, vp + dir * r1, (1.5f + 2f * s.y) * U, new Color(1, 1, 1, wa * s.y)); }
            if (fp) foreach (var d in dust) Disc(new Vector2(d.x * W0, d.y * H0), (2 + 4 * d.y) * U, new Color(.45f, .35f, .22f, wa * 1.4f * (1.1f - d.y)));
        }
        if (flash > 0) Fill(new Rect(0, 0, W0, H0), new Color(1, 1, .85f, flash * .5f));
        if (realmPrepView) PrepHud(); else {   // gate 5: the day in the lord's view
        // the wave, the enemies still standing (break all three to win), dawn as the cap, the lord's strength
        float left = max(0, BattleSim.LordTime - sim.time);
        var tr = new Rect(W0 * .5f - 120 * U, 4, 240 * U, 28 * U);
        int wn = sim.WaveNow;
        string head = wn < BattleSim.Waves ? $"WAVE {wn + 1}/{BattleSim.Waves}" : "ALL WAVES BROKEN", tail = $"dawn {(int)left / 60}:{(int)left % 60:00}";
        if (camp != null && camp.mode == 2)
        {   // gate 3: the realm wave (or the raiders of a preparation)
            if (realmPrepView) { head = "RAIDERS"; float pl = max(0, camp.prepLeft); tail = $"NEXT WAVE IN <b>{(int)pl / 60}:{(int)pl % 60:00}</b>"; }
            else { head = $"WAVE {camp.battle}/{Realm.Waves}" + (wn < BattleSim.Waves ? $" · PART {wn + 1}/{BattleSim.Waves}" : "") + (camp.battle % 5 == 0 ? " BOSS" : ""); }
        }
        Fill(tr, new Color(0, 0, 0, .5f)); Lb(tr, head + $"   <size={(int)(11 * U)}>{tail}</size>", stBig2);
        float ef = sim.enemyTotal > 0 ? (float)sim.enemyLeft / sim.enemyTotal : 0;
        Fill(new Rect(tr.x, 33 * U, tr.width, 11 * U), new Color(0, 0, 0, .55f));
        Fill(new Rect(tr.x, 33 * U, tr.width * ef, 11 * U), new Color(.85f, .2f, .15f, .95f));
        for (int w = 1; w < BattleSim.Waves; w++) { float x = 0; for (int k = 0; k < w; k++) x += sim.waveSize[k]; Fill(new Rect(tr.x + tr.width * x / max(1, sim.enemyTotal), 33 * U, 2, 11 * U), new Color(0, 0, 0, .8f)); }
        Lb(new Rect(tr.x, 31 * U, tr.width, 14 * U), $"<size={(int)(9 * U)}>ENEMIES LEFT {sim.enemyLeft}</size>", stTag);
        Fill(new Rect(tr.x, 46 * U, tr.width, 7 * U), new Color(0, 0, 0, .5f));
        Fill(new Rect(tr.x, 46 * U, tr.width * sim.LordHpFrac, 7 * U), Color.Lerp(new Color(1, .2f, .2f), new Color(1, .85f, .25f), sim.LordHpFrac));
        for (int w = 0; w < BattleSim.Waves; w++) if (sim.waveDoneT[w] >= 0 && w >= lastWaveSeen) { lastWaveSeen = w + 1; waveMsg = w; waveMsgT = Time.time; }
        if (Time.time - waveMsgT < 3.2f)
        {
            float k = Time.time - waveMsgT, sc = k < .25f ? 1.6f - 2.4f * k : 1f;
            var mr = new Rect(0, H0 * .24f, W0, 70 * U);
            Fill(new Rect(0, mr.y, W0, mr.height), new Color(0, 0, 0, .45f));
            Lb(mr, $"<size={(int)(26 * U * sc)}><b>WAVE {waveMsg + 1} BROKEN</b></size>\n<size={(int)(13 * U)}>they run for their camp</size>", stBig2);
        }
        // threat cards
        float cw = Mathf.Min((W0 - 16) / 3f, 150f * U), cx0 = (W0 - 3 * cw - 8) * .5f;   // gate 5b: three slim chips under the wave bar, not a full-width band
        for (int k = 0; k < 3; k++)
        {
            float sv = sim.sev[k]; var r = new Rect(cx0 + k * (cw + 4), 58 * U, cw, 40 * U);
            Fill(r, new Color(0, 0, 0, sv < .35f ? .3f : .5f));
            float pulse = sv > .6f ? .55f + .45f * Mathf.Sin(Time.time * 10f) : 1f;
            Fill(new Rect(r.x, r.yMax - 7 * U, r.width * max(.04f, sv), 7 * U), Sev(sv) * new Color(1, 1, 1, pulse));
            float eta = distance(sim.LordPos, BattleSim.ThreatAt[k]) / BattleSim.LordMax;
            Lb(new Rect(r.x + 4, r.y + 1, r.width - 8, r.height - 7 * U), $"<size={(int)(11 * U)}><b>{BattleSim.ThreatName[k]}</b>  {eta:0}s ride</size>\n<size={(int)(10 * U)}>{ThreatInfo(k)}</size>", st);
        }
        }
        LordMinimap(MapR);
        IntentMarks();   // gate 5: what each squad near him is doing
        // view switch
        // gate 5b: no view button: Fill(ViewR, new Color(0, 0, 0, .55f)); Lb(ViewR, fp ? "VIEW\n<size=" + (int)(10 * U) + ">1st person</size>" : "VIEW\n<size=" + (int)(10 * U) + ">3rd person</size>", stBig2);
        // edge markers
        var ctr = new Vector2(W0 * .5f, H0 * .5f);
        var inner = new Rect(36 * U, 215 * U, W0 - 72 * U, MenuTop - 215 * U - 40 * U);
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
            Lb(new Rect(g.x - 60 * U, g.y + rad, 120 * U, 30 * U), $"<b>{BattleSim.ThreatName[k]}</b> {sv * 100:0}%", stTag);
        }
        // order confirmations: an arrow over the squad and a short line to where it is going
        foreach (var kv in ack)
        {
            float age = Time.time - kv.Value; if (age > 1.8f) continue;
            var q = sim.sq[kv.Key]; if (q.alive == 0) continue;
            float al = 1f - age / 1.8f;
            Vector2 a0 = Scr(q.centroid, 6.5f + .6f * Mathf.Sin(age * 9f));
            if (a0.x < -999) continue;
            Disc(a0, 9 * U, new Color(1, .9f, .3f, al)); Line(a0 + new Vector2(-9, -14) * U, a0, 4 * U, new Color(1, .9f, .3f, al)); Line(a0 + new Vector2(9, -14) * U, a0, 4 * U, new Color(1, .9f, .3f, al));
            float2 dst = sim.Following(kv.Key) ? sim.LordPos : q.dest;
            for (int j = 1; j <= 8; j++) { var pt = Scr(lerp(q.centroid, dst, j / 8f), .5f); if (pt.x > -999) Disc(pt, 3.5f * U, new Color(1, .9f, .3f, al * .9f)); }
        }
        if (tacK < .5f) {
        // the stick (in the demo: the bot's thumb)
        Vector2 so = StickBase; float sr = StickRad;
        if (stickId != -99)
        {
            Vector2 kn = stickP; if ((kn - stickO).magnitude > sr) kn = stickO + (kn - stickO).normalized * sr;
            Disc(stickO, sr * 1.04f, new Color(0, 0, 0, .25f)); Disc(stickO, sr, new Color(1, 1, 1, .28f)); Disc(stickO, sr * .12f, new Color(1, 1, 1, .35f)); Disc(kn, sr * .44f, new Color(0, 0, 0, .3f)); Disc(kn, sr * .4f, new Color(1, 1, 1, .85f));
        }
        else if (lordBot >= 0)
        {
            float rate = Mathf.Lerp(3.4f, 1f, sp01);
            Vector2 kn = so + new Vector2(clamp(sim.lordYawRate / rate, -1f, 1f), -sp01) * 60 * U;
            Disc(so, 66 * U, new Color(1, 1, 1, .14f)); Disc(kn, 28 * U, new Color(1, 1, 1, .5f));
        }
        else { Disc(so, sr, new Color(1, 1, 1, .12f)); Disc(so, sr * .4f, new Color(1, 1, 1, .3f)); Lb(new Rect(so.x - 110 * U, so.y - sr - 30 * U, 220 * U, 26 * U), "touch and drag on the left", stTag); }
        if (lordBot < 0)
        {   // gate 5b: GALLOP, held
            var gr = SprintR; bool on = sim.lordSprint;
            Fill(gr, on ? new Color(1f, .78f, .25f, .95f) : new Color(.55f, .4f, .12f, .88f));
            Lb(gr, on ? "<b>GALLOP</b>\n<size=" + (int)(10 * U) + ">the squads fall behind</size>" : "<b>GALLOP</b>\n<size=" + (int)(10 * U) + ">hold</size>", stBig2);
        }
        // charge, horn
        var cr = ChargeR; float cd = sim.chargeCd / BattleSim.ChargeCd;
        Disc(cr.center, cr.width * .5f, sim.chargeT > 0 ? new Color(1, .85f, .3f, .95f) : cd <= 0 ? new Color(.85f, .25f, .15f, .9f) : new Color(.3f, .3f, .3f, .7f));
        if (cd > 0) Disc(cr.center, cr.width * .5f * cd, new Color(0, 0, 0, .35f));
        Lb(cr, cd > 0 ? $"{sim.chargeCd:0.0}" : "CHARGE", stBig2);
        var hr = HornR; bool canHorn = sim.CanHorn;
        if (!realmPrepView) Fill(hr, canHorn ? new Color(.2f, .35f, .8f, .85f) : new Color(.25f, .25f, .25f, .6f));
        if (!realmPrepView) Lb(hr, $"HORN\n<size={(int)(10 * U)}>{(canHorn ? "120 horse" : sim.hornCalls > 0 ? "used" : "-")}</size>", stBig2);
        { var fr = FollowR; Fill(fr, new Color(.15f, .35f, .7f, .9f)); Lb(fr, $"ALL FOLLOW\n<size={(int)(10 * U)}>squads to me</size>", stBig2); }   // gate 4b
        if (Time.time - hornMsgT < 3f || (lordBot >= 0 && sim.hornCalls > 0 && sim.time - sim.hornT[0] < 3f)) Lb(new Rect(0, H0 * .3f, W0, 40 * U), "The relief horse rides out of the gate!", stBig2);
        if (sim.lordRescues != seenRescues) { seenRescues = sim.lordRescues; rescueT = Time.time; }   // gate 5b
        if (Time.time - rescueT < 4f) { Fill(new Rect(0, H0 * .36f - 6 * U, W0, 64 * U), new Color(0, 0, 0, .55f)); Lb(new Rect(0, H0 * .36f, W0, 50 * U), "<b>The lord fell — his men carried him back to the keep</b>\n<size=" + (int)(12 * U) + ">on the first night he rides out again</size>", stBig2); }
        }
        // squad cards along the bottom
        for (int k = 0; k < cards.Count; k++)
        {
            int s = cards[k]; var q = sim.sq[s]; var r = CardR(k); bool kn = s == sim.guardSq;
            if (cardDrag && s == cardSq) r = new Rect(cardNow.x - r.width * .5f, cardNow.y - r.height * .5f, r.width, r.height);
            float fl = ack.TryGetValue(s, out var t0) ? Mathf.Clamp01(1f - (Time.time - t0) / .8f) : 0;
            Color bg = s == lordSel || tsel.Contains(s) ? new Color(.25f, .4f, .75f, .95f) : new Color(0, 0, 0, .6f);
            if (fl > 0) bg = Color.Lerp(bg, new Color(1, .9f, .35f, .95f), fl * (.5f + .5f * Mathf.Sin(Time.time * 30f)));
            Fill(r, bg);
            Fill(new Rect(r.x, r.y, r.width, 5 * U), IconC(q, kn));
            ClassIcon(new Rect(r.x + 3 * U, r.y + 7 * U, 18 * U, 18 * U), q, kn);
            string state = sim.Following(s) || (kn && !sim.guardHold) ? "following" : q.order == (byte)Ord.Attack ? "fighting" : q.order == (byte)Ord.Rout ? "RUNNING" : "holding";
            float dm = distance(q.centroid, sim.LordPos);
            Lb(new Rect(r.x, r.y + 4 * U, r.width, r.height), $"<b><size={(int)(11 * U)}>{Icon(q, kn)}</size></b>\n{q.alive}  <size={(int)(10 * U)}>{dm:0}m</size>\n<size={(int)(9 * U)}>{state}</size>", stTag);
        }
        Fill(AllR, new Color(.15f, .3f, .55f, .85f));
        Lb(AllR, $"<b>ALL</b>\nFOLLOW\n<size={(int)(9 * U)}>within 70m</size>", stTag);
        if (cardDrag) Lb(new Rect(MapR.x, MapR.yMax + 2, MapR.width, 20 * U), "drop on the map to send them there", stTag);
        if (lordSel >= 0)
        {
            string[] nm = { "FOLLOW\n<size=" + (int)(10 * U) + ">ride with me</size>", "HOLD HERE\n<size=" + (int)(10 * U) + ">or tap the map</size>", "ATTACK\n<size=" + (int)(10 * U) + ">nearest ahead</size>" };
            Color[] cc = { new Color(.2f, .45f, .85f, .92f), new Color(.25f, .55f, .3f, .92f), new Color(.75f, .25f, .2f, .92f) };
            for (int k = 0; k < 3; k++) { Fill(CmdR(k), cc[k]); Lb(CmdR(k), nm[k], stBig2); }
        }
        TacGui(); GeneralGui(); GuideNightGui(); SetGui();
        // demo finger
        if (Time.time - demoFingerT < .6f) { Disc(demoFinger, 26 * U, new Color(1, 1, 1, .55f)); Disc(demoFinger, 16 * U, new Color(1, 1, 1, .8f)); }
        if (sim.time < 8f && lordBot < 0 && tacK < .5f && !realmPrepView && !GuideOn)
            Lb(new Rect(0, H0 * .30f, W0, 80 * U), "LEFT side: touch and drag, the lord rides that way\nCHARGE into them — ride to the RED markers", stBig2);
        if (sim.outcome != 0)
        {
            Fill(new Rect(0, H0 * .3f - 10 * U, W0, 90 * U), new Color(0, 0, 0, .6f));
            string why = sim.repelledAll ? "VICTORY — ALL THREE WAVES BROKEN" : sim.overrun ? "DAWN — BUT THE WALLS ARE THEIRS" : sim.outcome == 1 ? "DAWN — THE CASTLE HOLDS" : sim.LordDown ? "THE LORD HAS FALLEN" : "THE KEEP HAS FALLEN";
            Lb(new Rect(0, H0 * .3f, W0, 40 * U), why, stBig);
            if (lordBot < 0) Lb(new Rect(0, H0 * .3f + 44 * U, W0, 30 * U), camp != null && camp.mode >= 1 ? "tap: the morning after" : "tap to ride again", stBig2);
        }
    }

    void LordMinimap(Rect r)
    {
        Fill(r, new Color(0, 0, 0, lordSel >= 0 || cardDrag ? .75f : .5f));
        if (lordSel >= 0 || cardDrag) { Fill(new Rect(r.x, r.y, r.width, 2), new Color(1, .9f, .3f)); Fill(new Rect(r.x, r.yMax - 2, r.width, 2), new Color(1, .9f, .3f)); }
        float x0 = -175, x1 = 175, z0 = W.WallZ - 80, z1 = W.WallZ + 70;
        Vector2 P(float2 w) => new Vector2(r.x + (w.x - x0) / (x1 - x0) * r.width, r.yMax - (w.y - z0) / (z1 - z0) * r.height);
        Vector2 a0 = P(float2(-160, W.WallZ)), a1 = P(float2(160, W.WallZ));
        Fill(new Rect(a0.x, a0.y - 1, a1.x - a0.x, 2), new Color(.8f, .8f, .75f));
        Vector2 gp = P(float2(W.GateX, W.WallZ)); Fill(new Rect(gp.x - 3, gp.y - 3, 6, 6), sim.gateOpen ? Color.red : new Color(.6f, .4f, .2f));
        Vector2 kp = P(float2(W.KeepX, W.KeepZ)); Fill(new Rect(kp.x - 5, kp.y - 5, 10, 10), new Color(.7f, .7f, .65f));
        for (int s = 0; s < sim.S; s++)
        {
            var q = sim.sq[s]; if (q.alive == 0) continue;
            bool sel = s == lordSel || s == cardSq;
            Disc(P(q.centroid), (1.5f + Mathf.Sqrt(q.alive) * .35f) * (sel ? 1.8f : 1f), q.team == 0 ? new Color(1, .3f, .25f, .9f) : sel ? new Color(1, .9f, .3f) : sim.IsHorn(s) ? new Color(.55f, .75f, 1f) : new Color(.35f, .55f, 1f, .9f));
        }
        for (int k = 0; k < 3; k++) if (sim.sev[k] > .12f) { var c = Sev(sim.sev[k]); c.a = .5f + .5f * Mathf.Sin(Time.time * 8f); Disc(P(BattleSim.ThreatAt[k]), 7, c); }
        if (!sim.LordDown) { Disc(P(sim.LordPos), 5, new Color(1, .85f, .2f)); Disc(P(sim.LordPos + sim.LordFwd * 10f), 2.5f, new Color(1, .85f, .2f)); }
        if (lordSel >= 0) Lb(new Rect(r.x, r.yMax + 2, r.width, 20 * Ui), "tap the map: hold there", stTag);
    }

    // ---------------- frame-rate check: -warDemo lordfps (bot rides, uncapped, 15 s measured after 90 s of battle) ----------------
    IEnumerator LordFps()
    {
        int fpsNight = int.Parse(Arg("-warNight", "0")), fpsWave = int.Parse(Arg("-warWave", "0"));
        if (fpsWave > 0)
        {   // gate 3: a realm wave (10: the dragon) with a full garrison of the new troops
            var c = Realm.New(); c.battle = fpsWave; c.wallStage = 2; c.barracks = 2; c.smithy = 2; c.tower[0] = c.tower[1] = c.tower[2] = true;
            CampaignSquad Q(Tp t, int n, bool y = false) => new CampaignSquad { cls = W.Base((byte)t), typ = (byte)t, size = n, men = n, yard = y };
            c.squads = new[] { Q(Tp.Crossbow, 50), Q(Tp.Longbow, 50), Q(Tp.Crossbow, 50), Q(Tp.Pike, 50), Q(Tp.Sword, 50), Q(Tp.Pike, 50), Q(Tp.Spear, 50),
                Q(Tp.Ballista, 50), Q(Tp.Oil, 50), Q(Tp.Ballista, 50), Q(Tp.Archer, 50, true), new CampaignSquad { cls = (byte)Cls.Cavalry, typ = (byte)Cls.Cavalry, size = 30, men = 30, guard = true } };
            Campaign.Derive(c); camp = c; Begin(c); lordBot = 2; LordSetup(); CastleDress(false);
        }
        else if (fpsNight > 0)
        {   // gate 2b: a late campaign night: stone and outer wall, a full garrison of every troop kind, the enemy at that night's size
            var c = LordCampaign.New(); c.battle = fpsNight; c.wallStage = 2; c.barracks = 2; c.smithy = 2;
            CampaignSquad Q(Tp t, int n) => new CampaignSquad { cls = W.Base((byte)t), typ = (byte)t, size = n, men = n };
            c.squads = new[] { Q(Tp.Crossbow, 50), Q(Tp.Longbow, 50), Q(Tp.Crossbow, 50), Q(Tp.Pike, 50), Q(Tp.Sword, 50), Q(Tp.Pike, 50), Q(Tp.Spear, 50),
                Q(Tp.Ballista, 30), Q(Tp.Oil, 30), Q(Tp.Engineer, 30), Q(Tp.HeavyCav, 40), new CampaignSquad { cls = (byte)Cls.Cavalry, typ = (byte)Cls.Cavalry, size = 30, men = 30, guard = true } };
            Campaign.Derive(c); camp = c; Begin(c); lordBot = 2; LordSetup(); CastleDress(false);
        }
        else { Begin(null); lordBot = 2; LordSetup(); }
        float ff = float.Parse(Arg("-warFF", "90"), System.Globalization.CultureInfo.InvariantCulture);
        while (sim.time < ff && sim.outcome == 0) { sim.LordBot(2); sim.Step(.05f); }
        Application.targetFrameRate = -1; QualitySettings.vSyncCount = 0;
        float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < 2f) yield return null;
        int frames = 0, aliveSum = 0; float worst = 0; t0 = Time.realtimeSinceStartup; float last = t0;
        while (Time.realtimeSinceStartup - t0 < 15f)
        {
            yield return null; frames++;
            float now = Time.realtimeSinceStartup; worst = Mathf.Max(worst, now - last); last = now;
            int alive = 0; for (int i = 0; i < sim.N; i++) if (sim.u[i].state != 2) alive++; aliveSum += alive;
        }
        float secs = Time.realtimeSinceStartup - t0;
        long unitTris = HasArt ? ArtTris() : 0;
        var lines = new[]
        {
            $"lord-mode fps check  night {fpsNight}  realm wave {fpsWave}{(sim.dragonU >= 0 ? (sim.DragonFlying ? " (dragon in the air, " + sim.breaths + " fires)" : " (dragon down)") : "")}  screen {Screen.width}x{Screen.height}  battle time {ff:0}-{sim.time:0} s  {SystemInfo.graphicsDeviceName}",
            $"avg fps {frames / secs:0.0}   worst frame {worst * 1000:0} ms   units alive avg {aliveSum / max(1, frames)} of {sim.N}",
            $"model instances {artN}  unit+engine triangles submitted {unitTris}  scenery triangles {sceneryTris}",
        };
        File.WriteAllLines(outPath, lines);
        Quit();
    }

    // ---------------- recorded demo: gallop, turn, charge, then orders by the cards ----------------
    IEnumerator LordRecord()
    {
        Begin(null); fp = Arg("-warView", "3") == "1"; lordBot = 2; LordSetup();
        float ff = float.Parse(Arg("-warFF", "74"), System.Globalization.CultureInfo.InvariantCulture);
        while (sim.time < ff && sim.outcome == 0) { sim.LordBot(2); sim.Step(.05f); }   // off camera, exactly as the bot test plays it
        lastImpacts = sim.lordImpacts; lastKnocks = sim.lordKnocks; lastBump = sim.lordBump; lastChargeId = sim.chargeId;
        camYaw = degrees(sim.lordYaw);
        Time.captureFramerate = 30;
        if (recDir != "") { Directory.CreateDirectory(recDir); StartCoroutine(Capture()); }
        overviewT = OverviewDur;   // the castle from above first, threats marked, then down behind the lord
        yield return Wait(float.Parse(Arg("-warOrderAt", "12"), System.Globalization.CultureInfo.InvariantCulture));   // the bot rides: gallops, turns, charges what it meets
        RefreshCards();
        int pick = cards.Count > 1 ? 1 : 0;
        if (cards.Count > 0)
        {
            demoFinger = CardR(pick).center; demoFingerT = Time.time; lordSel = cards[pick]; yield return Wait(1.4f);
            demoFinger = CmdR(0).center; demoFingerT = Time.time; Order(lordSel, 0); lordSel = -1; yield return Wait(2.4f);
            demoFinger = AllR.center; demoFingerT = Time.time; if (sim.LordFollowAll() > 0) foreach (var s in cards) if (sim.Following(s)) ack[s] = Time.time;
        }
        while (recFrame < 900 && recDir != "") yield return null;
        if (recDir == "") yield return Wait(10f);
        Quit();
    }
}
