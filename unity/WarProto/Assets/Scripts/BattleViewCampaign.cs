using System;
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

// Stage 8: the campaign around the battles. Before each battle an upkeep screen (grey-box IMGUI) spends the last battle's
// spoils on the castle and the garrison; the castle in the background shows what the walls look like now.
// After a battle CONTINUE carries everything over (Campaign.AfterBattle), saves, and reloads the scene for the next upkeep.
public partial class BattleView
{
    CampaignState camp;
    int upSec = -1;                          // wall section picked on the upkeep screen
    string upNote = "";
    readonly GameObject[] towerObj = new GameObject[Campaign.TowerX.Length];

    static string SavePath => Path.Combine(Application.persistentDataPath, "campaign.json");
    static void SaveCampaign(CampaignState c) { try { File.WriteAllText(SavePath, JsonUtility.ToJson(c, true)); } catch (Exception e) { Debug.LogWarning(e.Message); } }
    static CampaignState LoadCampaign()
    {
        try { if (File.Exists(SavePath)) { var c = JsonUtility.FromJson<CampaignState>(File.ReadAllText(SavePath)); if (c != null && c.version == 1) return c; } }
        catch (Exception e) { Debug.LogWarning(e.Message); }
        return null;
    }

    void OpenCampaign()
    {
        camp = LoadCampaign() ?? new CampaignState();
        Campaign.Derive(camp); WallFromCampaign(camp); UpkeepCamera();
    }

    void UpkeepCamera() { pivot = float3(0, 0, W.WallZ - 40f); yaw = 0; pitch = 34; dist = 175; UpdateCamera(); }

    // ---------------- the castle as the campaign left it ----------------
    void WallFromCampaign(CampaignState c)
    {
        for (int col = 0; col < W.Cols; col++)
        {
            if (wallBlk[col, 0] == null) continue;
            bool tw = Campaign.TowerCol(c, col);
            int rows = tw ? 0 : Campaign.Rows(Campaign.ColNow(c, col), Campaign.ColMax(c, col));
            for (int r = 0; r < 5; r++) wallBlk[col, r].SetActive(r < rows);
            if (merlon[col] != null) merlon[col].SetActive(rows == 5);
        }
        var txs = Campaign.TowersOf(c);
        for (int k = 0; k < txs.Length; k++)
        {
            if (!c.tower[k] || towerObj[k] != null) continue;
            if (HasArt && Art("Tower") != null)
            {   // the round tower model, a little smaller than the corner towers
                var g = new GameObject("CampaignTower"); g.transform.position = new Vector3(txs[k], 0, W.WallZ); g.transform.localScale = Vector3.one * .82f;
                g.AddComponent<MeshFilter>().sharedMesh = Art("Tower"); g.AddComponent<MeshRenderer>().sharedMaterial = ArtMat(Color.white);
                towerObj[k] = g; continue;
            }
            var mat = FindBlockMat();
            var t = GameObject.CreatePrimitive(PrimitiveType.Cylinder); t.name = "CampaignTower";
            t.transform.position = new Vector3(txs[k], 6.6f, W.WallZ); t.transform.localScale = new Vector3(7f, 6.6f, 7f);
            t.GetComponent<MeshRenderer>().sharedMaterial = mat;
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder); cap.transform.SetParent(t.transform, false);
            cap.transform.localPosition = new Vector3(0, 1.02f, 0); cap.transform.localScale = new Vector3(1.12f, .04f, 1.12f);
            cap.GetComponent<MeshRenderer>().sharedMaterial = mat;
            towerObj[k] = t;
        }
    }

    Material FindBlockMat()
    {
        foreach (var g in wallBlk) if (g != null) return g.GetComponent<MeshRenderer>().sharedMaterial;
        return null;
    }

    void CampaignView(CampaignState c) => WallFromCampaign(c);

    // ---------------- upkeep screen ----------------
    struct UpBtn { public string key, label; public Rect r; public bool on; public Func<bool> act; }
    readonly List<UpBtn> upBtns = new List<UpBtn>();
    Rect upPanel;

    void UpkeepLayout()
    {
        upBtns.Clear();
        float W0 = Screen.width, H = Screen.height, u = Ui, pad = 8 * u;
        upPanel = new Rect(0, H * .40f, W0, H * .60f);
        float y = upPanel.y + 92 * u, bw = (W0 - pad * 4) / 3f, bh = 44 * u;
        void Btn(string key, string label, int col, int ncols, bool on, Func<bool> act)
        {
            float w = (W0 - pad * (ncols + 1)) / ncols;
            upBtns.Add(new UpBtn { key = key, label = label, r = new Rect(pad + col * (w + pad), y, w, bh), on = on, act = act });
        }
        var c = camp;
        if (c.Over) { y = H - 70 * u; Btn("new", "NEW CAMPAIGN", 0, 1, true, () => { camp = new CampaignState(); Campaign.Derive(camp); SaveCampaign(camp); ResetWalls(); return true; }); return; }
        // wall sections: tap a bar to pick it
        float sw = (W0 - pad * 2) / Campaign.Sections;
        for (int k = 0; k < Campaign.Sections; k++) { int kk = k; upBtns.Add(new UpBtn { key = "sec" + k, label = "", r = new Rect(pad + k * sw, y, sw - 2 * u, 46 * u), on = true, act = () => { upSec = kk; return true; } }); }
        y += 54 * u;
        if (upSec >= 0)
        {
            int k = upSec; var (rs, rw) = Campaign.ReinforceCost(c, k); int rc = Campaign.RepairCost(c, k);
            Btn("repair", rc > 0 ? $"REPAIR s{k + 1}\n<size={(int)(10 * u)}>{rc} stone</size>" : $"s{k + 1} intact", 0, 2, rc > 0 && c.stone >= rc, () => Campaign.Repair(c, k));
            Btn("reinforce", c.secLvl[k] < 2 ? $"REINFORCE s{k + 1} → Lv{c.secLvl[k] + 1}\n<size={(int)(10 * u)}>{rs} stone {rw} wood</size>" : $"s{k + 1} max Lv", 1, 2, c.secLvl[k] < 2 && c.stone >= rs && c.wood >= rw, () => Campaign.Reinforce(c, k));
        }
        else { Btn("hint", "tap a wall section", 0, 1, false, () => false); }
        y += bh + pad;
        string[] tn = { "WEST", "CENTRE", "EAST" };
        bool afford = c.gold >= Campaign.TowerGold && c.wood >= Campaign.TowerWood && c.stone >= Campaign.TowerStone;
        for (int k = 0; k < Campaign.TowerX.Length; k++)
        {
            int kk = k;
            Btn("tower" + k, c.tower[k] ? $"{tn[k]} TOWER\n<size={(int)(10 * u)}>built (+20 archers)</size>" : $"TOWER {tn[k]}\n<size={(int)(10 * u)}>{Campaign.TowerStone}st {Campaign.TowerWood}wd {Campaign.TowerGold}g</size>", k, 3, !c.tower[k] && afford, () => Campaign.BuildTower(c, kk));
        }
        y += bh + pad;
        int gr = Campaign.GateRepairCost(c); var (gw, gg) = Campaign.GateLvlCost(c);
        Btn("gaterep", gr > 0 ? $"REPAIR GATE\n<size={(int)(10 * u)}>{gr} wood</size>" : "gate intact", 0, 2, gr > 0 && c.wood >= gr, () => Campaign.RepairGate(c));
        Btn("gatelvl", c.gateLvl < 2 ? $"GATE → Lv{c.gateLvl + 1}\n<size={(int)(10 * u)}>{gw} wood {gg} gold</size>" : "gate max Lv", 1, 2, c.gateLvl < 2 && c.wood >= gw && c.gold >= gg, () => Campaign.ReinforceGate(c));
        y += bh + pad;
        int rcost = Campaign.RecruitCost(c);
        Btn("recruit", rcost > 0 ? $"RECRUIT {Campaign.GarrisonSize(c) - Campaign.GarrisonMen(c)}\n<size={(int)(10 * u)}>{rcost} gold</size>" : "ranks full", 0, 4, rcost > 0 && c.gold >= 2, () => Campaign.RecruitAll(c));
        string[] cn = { "SPEAR", "SWORD", "ARCHER" };
        for (byte k = 0; k < 3; k++)
        {
            byte kk = k; int lv = c.classLvl[k], cost = Campaign.UpgradeCost(c, k);
            Btn("arm" + k, lv < 2 ? $"{cn[k]} ARMOUR {lv + 1}\n<size={(int)(10 * u)}>{cost} gold</size>" : $"{cn[k]} max", k + 1, 4, lv < 2 && c.gold >= cost, () => Campaign.Upgrade(c, kk));
        }
        y = H - 58 * u;
        Btn("auto", "AUTO SPEND", 0, 2, true, () => { var d = Campaign.BotSpend(c); upNote = d.Count > 0 ? string.Join(", ", d) : "nothing affordable"; return true; });
        Btn("fight", $"FIGHT  ▶  battle {c.battle}", 1, 2, true, () => { StartBattle(); return true; });
    }

    void ResetWalls()
    {
        for (int col = 0; col < W.Cols; col++) { if (wallBlk[col, 0] == null) continue; for (int r = 0; r < 5; r++) wallBlk[col, r].SetActive(true); if (merlon[col] != null) merlon[col].SetActive(true); }
        for (int k = 0; k < towerObj.Length; k++) if (towerObj[k] != null) { Destroy(towerObj[k]); towerObj[k] = null; }
    }

    void StartBattle()
    {
        if (demo == "") SaveCampaign(camp);
        Begin(camp);
        sim.autoDefend = demo != "";   // the player commands; the demo lets the bot command
        if (demo == "") { pivot = float3(10, 0, 140); yaw = 180; pitch = 40; dist = 130; }
    }

    void UpkeepInput()
    {
        var ts = ETouch.activeTouches;
        if (ts.Count == 1 && ts[0].phase == TPhase.Ended) { UpkeepTap(ts[0].screenPosition); return; }
        var m = Mouse.current;
        if (ts.Count == 0 && m != null && m.leftButton.wasReleasedThisFrame) UpkeepTap(m.position.ReadValue());
    }

    void UpkeepTap(Vector2 sp)
    {
        if (camp == null) return;
        UpkeepLayout();
        var g = new Vector2(sp.x, Screen.height - sp.y);
        foreach (var b in upBtns)
            if (b.r.Contains(g) && b.on)
            {
                if (b.act()) { if (!b.key.StartsWith("sec") && b.key != "auto" && b.key != "fight") upNote = ""; if (sim == null) { Campaign.Derive(camp); WallFromCampaign(camp); } }
                return;
            }
    }

    Vector2 UpkeepPoint(string key)   // screen point (y up) of a button, for the scripted demo
    {
        UpkeepLayout();
        foreach (var b in upBtns) if (b.key == key) return new Vector2(b.r.center.x, Screen.height - b.r.center.y);
        return Vector2.zero;
    }

    void UpkeepGui()
    {
        var white = Texture2D.whiteTexture; var c = camp; float u = Ui, W0 = Screen.width;
        UpkeepLayout();
        GUI.color = new Color(.05f, .06f, .08f, .86f); GUI.DrawTexture(upPanel, white); GUI.color = Color.white;
        float y = upPanel.y + 6 * u;
        string head = c.Over ? (c.results.Count > 0 && c.results[c.results.Count - 1] == 2 ? $"THE CASTLE FELL — battle {c.results.Count}" : "CAMPAIGN WON — three sieges held")
                             : $"UPKEEP — before battle {c.battle}/{Campaign.Battles}   <size={(int)(11 * u)}>enemy army ×{Campaign.AttackScale(c.battle):0.00}</size>";
        GUI.Label(new Rect(10 * u, y, W0 - 20 * u, 26 * u), head, stBig2);
        y += 26 * u;
        GUI.Label(new Rect(10 * u, y, W0 - 20 * u, 22 * u), $"<color=#ffd76a>GOLD {c.gold}</color>    <color=#d9a46a>WOOD {c.wood}</color>    <color=#c8c8c8>STONE {c.stone}</color>    garrison {Campaign.GarrisonMen(c)}/{Campaign.GarrisonSize(c)}", st);
        y += 20 * u;
        string last = upNote != "" ? upNote : c.log.Count > 0 ? c.log[c.log.Count - 1] : "the first assault is coming: spend the treasury";
        GUI.Label(new Rect(10 * u, y, W0 - 20 * u, 40 * u), $"<size={(int)(10 * u)}>{last}</size>", st);
        foreach (var b in upBtns)
        {
            if (b.key.StartsWith("sec"))
            {
                int k = int.Parse(b.key.Substring(3));
                float hp = 0, mx = 0;
                for (int col = k * Campaign.ColsPerSec; col < (k + 1) * Campaign.ColsPerSec && col < W.Cols; col++) if (Campaign.Wallable(c, col)) { hp += Campaign.ColNow(c, col); mx += Campaign.ColMax(c, col); }
                float f = mx > 0 ? hp / mx : 1f; int rows = c.secRows[k];
                GUI.color = upSec == k ? new Color(1, 1, 1, .35f) : new Color(1, 1, 1, .12f); GUI.DrawTexture(b.r, white);
                GUI.color = rows >= 5 ? new Color(.45f, .8f, .45f) : rows >= 3 ? new Color(.95f, .8f, .3f) : new Color(.95f, .35f, .3f);
                float bh = (b.r.height - 14 * u) * f; GUI.DrawTexture(new Rect(b.r.x + 3 * u, b.r.yMax - 12 * u - bh, b.r.width - 6 * u, bh), white);
                GUI.color = Color.white;
                GUI.Label(new Rect(b.r.x, b.r.yMax - 13 * u, b.r.width, 13 * u), $"{k + 1}{new string('+', c.secLvl[k])}", stTag);
                continue;
            }
            GUI.color = b.key == "fight" ? new Color(.75f, .2f, .15f, .95f) : b.on ? new Color(.22f, .3f, .42f, .95f) : new Color(.2f, .2f, .22f, .8f);
            GUI.DrawTexture(b.r, white); GUI.color = b.on ? Color.white : new Color(1, 1, 1, .45f);
            GUI.Label(b.r, b.label, stBig2); GUI.color = Color.white;
        }
        foreach (var p in demoPtr) { GUI.color = new Color(1, 1, 1, .8f); GUI.DrawTexture(new Rect(p.x - 14 * u, Screen.height - p.y - 14 * u, 28 * u, 28 * u), dot); }
        GUI.color = Color.white;
    }

    // ---------------- during a campaign battle ----------------
    Rect ContinueRect => new Rect(Screen.width * .25f, Screen.height * .42f, Screen.width * .5f, 50 * Ui);

    void CampaignGui(Texture2D white)
    {
        if (camp == null) return;
        GUI.Label(new Rect(Screen.width - 150 * Ui, 6, 144 * Ui, 20 * Ui), $"battle {camp.battle}/{Campaign.Battles}  ×{Campaign.AttackScale(camp.battle):0.00}", st);
        if (sim.outcome == 0 || demo != "") return;
        GUI.color = new Color(.22f, .3f, .42f, .95f); GUI.DrawTexture(ContinueRect, white); GUI.color = Color.white;
        GUI.Label(ContinueRect, "CONTINUE ▶ upkeep", stBig2);
    }

    bool CampaignTap(Vector2 sp)
    {
        if (camp == null || sim.outcome == 0 || demo != "") return false;
        if (!ContinueRect.Contains(new Vector2(sp.x, Screen.height - sp.y))) return false;
        Campaign.AfterBattle(camp, sim); SaveCampaign(camp);
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        return true;
    }

    // ---------------- stage 8 video: upkeep after battle 1, then battle 2 with the stronger castle ----------------
    IEnumerator Record()
    {
        camp = new CampaignState();
        var b1 = new BattleSim { autoDefend = true };   // battle 1 off camera, exactly as the headless campaign test plays it
        b1.Build(Campaign.AttackScale(1), seed * 10u + 1u, camp);
        while (b1.time < 900f && b1.outcome == 0) b1.Step(.05f);
        Campaign.AfterBattle(camp, b1); b1.Dispose();
        Campaign.Derive(camp); WallFromCampaign(camp); UpkeepCamera();
        upSec = -1;
        Time.captureFramerate = 30;
        if (recDir != "") { Directory.CreateDirectory(recDir); StartCoroutine(Capture()); }
        yield return Wait(2f);
        int worst = 0; for (int k = 1; k < Campaign.Sections; k++) if (Campaign.SecMissing(camp, k) > Campaign.SecMissing(camp, worst)) worst = k;
        yield return Tap(UpkeepPoint("recruit")); yield return Wait(.6f);
        yield return Tap(UpkeepPoint("sec" + worst)); yield return Wait(.5f);
        yield return Tap(UpkeepPoint("repair")); yield return Wait(.6f);
        yield return Tap(UpkeepPoint("tower1")); yield return Wait(.8f);
        yield return Tap(UpkeepPoint("gaterep")); yield return Wait(.5f);
        yield return Tap(UpkeepPoint("arm0")); yield return Wait(.5f);
        yield return Tap(UpkeepPoint("sec3")); yield return Wait(.4f);
        yield return Tap(UpkeepPoint("reinforce")); yield return Wait(1.2f);
        yield return Tap(UpkeepPoint("fight"));
        // battle 2: fast-forward (not recorded) to the assault on the walls, then watch the new tower and the mended wall
        recPause = true; sim.botHorn = true;
        ffTo = 400f; float2 cc;
        while (sim.time < ffTo && !(sim.time > 70f && sim.WallCrowd(out cc) >= 200) && sim.outcome == 0) yield return null;
        ffTo = 0;
        pivot = float3(Campaign.TowerX[1], 0, W.WallZ - 6f); yaw = 20; pitch = 28; dist = 70; UpdateCamera();
        recPause = false;
        yield return CamTo(float3(Campaign.TowerX[1] + 15f, 0, W.WallZ - 10f), -25, 32, 90, 6f);
        yield return CamTo(float3(0, 0, W.WallZ - 30f), 0, 45, 170, 5f);
        while (recFrame < 900 && recDir != "") yield return null;
        if (recDir == "") yield return Wait(3f);
        Quit();
    }
}
