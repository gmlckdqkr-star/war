using System;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Unity.Mathematics.math;

// Gate 2: the lord's five nights. Each night is a battle; each day the castle is seen from above (the tactical view, time
// stopped): read the night's report, pick one of three lord perks, build at the marked sites, mend, recruit, set the
// garrison where it should stand, then NIGHT FALLS. The scene reloads for the night so the castle is built as it now is.
public partial class BattleView
{
    bool day;                 // the day before a night: the sim is built but does not step
    int dayStage;             // 0 the night's report, 1 the perk, 2 building and placing, 3 the end
    int daySite = -1; string dayNote = ""; float dayNoteT = -10;
    static bool nightNext;    // survives the scene reload: the next load is the night
    static bool dayAgain; static string dayAgainNote;   // gate 2b: the garrison was re-formed; reload straight back into the day
    bool dayForm;             // the troop panel is open
    readonly List<GameObject> dressed = new List<GameObject>();
    readonly Rect[] siteR = new Rect[LordCampaign.SiteCount];

    static string LordSavePath => Path.Combine(Application.persistentDataPath, "lordcampaign.json");
    static void SaveLord(CampaignState c) { try { File.WriteAllText(LordSavePath, JsonUtility.ToJson(c, true)); } catch (Exception e) { Debug.LogWarning(e.Message); } }
    static CampaignState LoadLord()
    {
        try { if (File.Exists(LordSavePath)) { var c = JsonUtility.FromJson<CampaignState>(File.ReadAllText(LordSavePath)); if (c != null && c.version == 1 && c.mode == 1) { LordCampaign.Normalize(c); return c; } } }
        catch (Exception e) { Debug.LogWarning(e.Message); }
        return null;
    }

    void LordCampaignOpen(CampaignState c = null, bool? night = null)
    {
        camp = c ?? LoadLord() ?? LordCampaign.New();
        bool isNight = night ?? nightNext; nightNext = false;
        Begin(camp); LordSetup();
        CastleDress(!isNight);
        if (isNight) { day = false; return; }
        day = true; TacToggle(true); tacK = 1f; daySite = -1;
        dayStage = camp.Over ? 3 : camp.results.Count > 0 ? 0 : camp.offer.Length > 0 ? 1 : 2;
        if (dayAgain) { dayAgain = false; dayStage = 2; dayForm = true; if (dayAgainNote != null) Note(dayAgainNote); dayAgainNote = null; }
    }

    // the garrison changed (a squad formed, retrained or sent home): save and rebuild the castle's men for the day
    void DayReform(string note)
    {
        if (demo != "") { Rebegin(camp); CastleDress(true); TacToggle(true); tacK = 1f; tsel.Clear(); RefreshCards(); dayForm = true; Note(note); return; }   // the video: no reload
        SaveLord(camp); dayAgain = true; dayAgainNote = note; nightNext = false; SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    void Note(string s) { dayNote = s; dayNoteT = Time.time; }

    // the night is over: the morning's sums, then the day
    void LordNightOver()
    {
        if (camp != null && camp.mode == 2) { RealmWaveOver(); return; }   // gate 3
        if (camp != null && camp.mode == 1 && sim.outcome != 0)
        {
            LordCampaign.AfterNight(camp, sim);
            if (demo == "") SaveLord(camp);
        }
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // ---- the castle as it stands: palisade or stone, the outer wall, towers, the day's buildings and build stakes ----
    void CastleDress(bool stakes)
    {
        foreach (var g in dressed) if (g != null) Destroy(g); dressed.Clear();
        if (!HasArt || camp == null) return;
        var mat = ArtMat(Color.white);
        GameObject Put(string name, float x, float z, float yaw = 0, float sc = 1)
        {
            var m = Art(name); if (m == null) return null;
            var g = new GameObject(name); g.transform.position = new Vector3(x, W.Height(x, z), z); g.transform.rotation = Quaternion.Euler(0, yaw, 0); g.transform.localScale = Vector3.one * sc;
            g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat; dressed.Add(g); return g;
        }
        bool pal = camp.wallStage == 0;
        var blk = Art(pal ? "PalisadeBlock" : "WallBlock"); var top = Art(pal ? "PalisadeTop" : "Merlon");
        for (int col = 0; col < W.Cols; col++)
        {
            if (wallBlk[col, 0] == null) continue;
            for (int r = 0; r < 5; r++) if (blk != null) wallBlk[col, r].GetComponent<MeshFilter>().sharedMesh = blk;
            var mg = merlon[col]; if (mg == null || top == null) continue;
            mg.GetComponent<MeshFilter>().sharedMesh = top;
            float xc = W.ColX(col);
            mg.transform.position = pal ? new Vector3(xc, W.WallTop + .6f, W.WallZ) : new Vector3(xc, W.WallTop + .6f, W.WallZ - 1.1f);
            mg.transform.localScale = pal ? new Vector3(W.ColW, 1.2f, 1f) : new Vector3(1.4f, 1.2f, .8f);
        }
        if (camp.wallStage >= 2)
        {   // the outer curtain, 14 m out, with a gap at the gate
            float z = W.WallZ - BattleSim.OuterGap;
            for (float x = -148f; x <= 148f; x += 8f) if (abs(x - W.GateX) > 8f) Put("OuterWall", x, z);
            Put("OuterPost", W.GateX - 6f, z); Put("OuterPost", W.GateX + 6f, z);
        }
        if (camp.barracks > 0) Put("Barracks", LordCampaign.SitePos[(int)LordCampaign.Site.Barracks].x, LordCampaign.SitePos[(int)LordCampaign.Site.Barracks].y);
        if (camp.smithy > 0) Put("Smithy", LordCampaign.SitePos[(int)LordCampaign.Site.Smithy].x, LordCampaign.SitePos[(int)LordCampaign.Site.Smithy].y);
        if (camp.infirmary > 0) Put("Infirmary", LordCampaign.SitePos[(int)LordCampaign.Site.Infirmary].x, LordCampaign.SitePos[(int)LordCampaign.Site.Infirmary].y);
        if (camp.mode == 2) for (int k = 0; k < Realm.Plots; k++) if (camp.prod[k] > 0)
        {   // gate 4a: the works where the player put them; a watchtower beside one that has it
            Put(Realm.ProdMesh[Realm.PlotKind[k]], Realm.PlotPos[k].x, Realm.PlotPos[k].y, 180f, .8f + .2f * camp.prod[k]);
            if (camp.watch != null && k < camp.watch.Length && camp.watch[k]) Put("PalisadeBlock", Realm.PlotPos[k].x + 9f, Realm.PlotPos[k].y + 9f, 0f, 1.4f);
        }
        if (camp.mode == 2 && camp.blds != null) foreach (var b in camp.blds) Put(Realm.BldMesh[b.kind], b.x, b.z, 180f, .9f + .15f * b.lvl);   // gate 5
        if (!stakes || camp.mode == 2) return;
        for (int k = 0; k < LordCampaign.SiteCount; k++)
        {
            if (k == (int)LordCampaign.Site.Wall || k == (int)LordCampaign.Site.Gate || LordCampaign.Cost(camp, k) < 0) continue;
            var p = LordCampaign.SitePos[k]; Put("BuildStake", p.x + (k <= 3 ? 0 : 0), p.y + (k >= 1 && k <= 3 ? 9f : 0));
        }
    }

    void DayRefresh() { Campaign.Derive(camp); WallFromCampaign(camp); CastleDress(true); }

    // ---- placing the garrison in the day: at once, and remembered for the night ----
    void DayPlace(int s, float2 at, float2 face)
    {
        var q = sim.sq[s];
        if (q.wall != 0) { Note("the wall archers keep the wall"); return; }
        sim.PlaceSquad(s, at, face, FilesOf(s));
        int g = sim.GarrisonIndex(s); if (g >= 0) LordCampaign.Post(camp, g, at);
        ack[s] = Time.time;
    }

    // ---- layout ----
    float DayBtnH => max(50 * Ui, Mm(9f));
    Rect DayBtnR(int k) { float w = 170 * Ui; return new Rect(Screen.width - w - 6 * Ui, max(62 * Ui, LangR.yMax + 8 * Ui) + k * (DayBtnH + 6 * Ui), w, DayBtnH); }
    Rect SitePanel => new Rect(6 * Ui, 62 * Ui, min(330 * Ui, Screen.width * .5f), 150 * Ui);
    Rect SiteBuildR { get { var p = SitePanel; return new Rect(p.x + 8 * Ui, p.yMax - DayBtnH - 8 * Ui, p.width - 16 * Ui, DayBtnH); } }
    Rect PerkR(int k) { float gap = 10 * Ui, w = (Screen.width - 24 * Ui - 2 * gap) / 3f; return new Rect(12 * Ui + k * (w + gap), Screen.height * .26f, w, Screen.height * .34f); }
    Rect DayCenterBtn => new Rect(Screen.width * .5f - 120 * Ui, Screen.height * .66f, 240 * Ui, DayBtnH);
    byte ArmCls => tsel.Count > 0 ? sim.sq[tsel[0]].typ : (byte)Tp.Militia;
    // the troop panel: every kind of troop, the ones the walls have unlocked first
    // gate 2b: 7 rows of troop kinds + the send-home row under a header; on a short screen the rows shrink so nothing overlaps
    float FormRowH => min(DayBtnH * .8f, (min(Screen.height - 150 * Ui, 8 * (DayBtnH * .8f + 4 * Ui) + 52 * Ui) - 52 * Ui) / 8f - 4 * Ui);
    Rect FormPanel { get { float w = min(360 * Ui, Screen.width * .55f), h = 8 * (FormRowH + 4 * Ui) + 52 * Ui; return new Rect(6 * Ui, 62 * Ui, w, h); } }
    Rect FormR(int k) { var p = FormPanel; float bh = FormRowH, w = (p.width - 24 * Ui) / 2f; return new Rect(p.x + 8 * Ui + (k % 2) * (w + 8 * Ui), p.y + 40 * Ui + (k / 2) * (bh + 4 * Ui), w, bh); }
    int SelGarrison() { if (tsel.Count != 1) return -1; int g = sim.GarrisonIndex(tsel[0]); return g >= 0 && g < camp.squads.Length && !camp.squads[g].guard ? g : -1; }
    bool FormPress(Vector2 gp)
    {
        int g = SelGarrison();
        for (int k = 0; k < LordCampaign.Roster.Length; k++)
        {
            if (!FormR(k).Contains(gp)) continue;
            byte t = LordCampaign.Roster[k];
            if (!LordCampaign.Unlocked(camp, t)) { Note(LordCampaign.Tier(t) == 1 ? "needs the stone wall" : "needs the outer wall"); return true; }
            if (g >= 0)
            {
                if (camp.squads[g].typ == t) { Note("they are that already"); return true; }
                int c = LordCampaign.RetrainCost(camp, g, t);
                if (LordCampaign.Retrain(camp, g, t)) DayReform($"retrained as {LordCampaign.TypeName[t]}"); else Note($"not enough gold ({c})");
            }
            else
            {
                if (LordCampaign.Squads(camp) >= LordCampaign.Slots(camp)) { Note("no room: build the barracks, or send a squad home"); return true; }
                int c = LordCampaign.FormCost(camp, t);
                if (LordCampaign.Form(camp, t)) DayReform($"{LordCampaign.TypeName[t]} formed"); else Note($"not enough gold ({c})");
            }
            return true;
        }
        if (DisbandR.Contains(gp))
        {
            if (g < 0) Note("pick one squad to send home"); else if (LordCampaign.Disband(camp, g)) DayReform("squad sent home"); 
            return true;
        }
        return FormPanel.Contains(gp);
    }
    Rect DisbandR { get { var p = FormPanel; return new Rect(p.x + 8 * Ui, p.yMax - FormRowH - 8 * Ui, p.width - 16 * Ui, FormRowH); } }

    Rect LangR => new Rect(Screen.width - 84 * Ui, 4 * Ui, 78 * Ui, max(22 * Ui, Mm(7.8f)));   // gate 5b: 48 dp at least
    void LangToggle() { PlayerPrefs.SetString("lang", Loc.Ko ? "en" : "ko"); PlayerPrefs.Save(); st = null; }   // Styles() runs again next frame
    bool DayPress(Vector2 gp)
    {
        if (realmPrepView) return RealmPress(gp);   // gate 3
        if (LangR.Contains(gp)) { LangToggle(); return true; }
        if (dayStage == 0) { if (DayCenterBtn.Contains(gp)) dayStage = camp.Over ? 3 : camp.offer.Length > 0 ? 1 : 2; return true; }
        if (dayStage == 1) { for (int k = 0; k < camp.offer.Length; k++) if (PerkR(k).Contains(gp)) { LordCampaign.Take(camp, camp.offer[k]); dayStage = 2; SaveLord(camp); } return true; }
        if (dayStage == 3)
        {
            if (DayCenterBtn.Contains(gp)) { var c = LordCampaign.New(); SaveLord(c); nightNext = false; SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); }
            return true;
        }
        if (dayForm && FormPress(gp)) return true;
        // build site panel
        if (daySite >= 0 && SiteBuildR.Contains(gp))
        {
            int cost = LordCampaign.Cost(camp, daySite);
            if (cost < 0) Note("nothing more to build there");
            else if (cost > camp.gold) Note($"not enough gold ({cost})");
            else if (LordCampaign.Build(camp, daySite)) { Note(LordCampaign.SiteName[daySite] + " built"); DayRefresh(); SaveLord(camp); }
            return true;
        }
        if (daySite >= 0 && SitePanel.Contains(gp)) return true;
        // actions
        for (int k = 0; k < 5; k++)
        {
            if (!DayBtnR(k).Contains(gp)) continue;
            if (k == 4) { dayForm = !dayForm; if (dayForm) daySite = -1; return true; }
            switch (k)
            {
                case 0: { int c = LordCampaign.RepairCost(camp); if (c <= 0) Note("the walls are whole"); else if (LordCampaign.Repair(camp)) { Note("mended"); DayRefresh(); } else Note("no gold to mend"); break; }
                case 1: { int m = LordCampaign.Missing(camp); if (m <= 0) Note("every squad is full"); else if (LordCampaign.Recruit(camp)) Note("recruits arrive at nightfall"); else Note("no gold for recruits"); break; }
                case 2: { int c = LordCampaign.ArmourCost(camp, ArmCls); if (camp.smithy == 0) Note("build the smithy first"); else if (c < 0) Note("best armour already"); else if (LordCampaign.Armour(camp, ArmCls)) Note($"{LordCampaign.TypeName[ArmCls]} armour improved"); else Note("not enough gold"); break; }
                case 3: SaveLord(camp); nightNext = true; SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); break;
            }
            SaveLord(camp);
            return true;
        }
        for (int k = 0; k < LordCampaign.SiteCount; k++) if (siteR[k].Contains(gp)) { daySite = daySite == k ? -1 : k; dayForm = false; return true; }
        return false;
    }

    // ---- the day's screen ----
    void DayGui()
    {
        if (realmPrepView) { RealmGui(); return; }   // gate 3
        float U = Ui, W0 = Screen.width, H0 = Screen.height; var c = camp;
        RefreshCards();
        // header
        Fill(new Rect(0, 0, W0, 54 * U), new Color(.05f, .04f, .02f, .7f));
        string head = dayStage == 3 ? "THE CHRONICLE ENDS" : $"DAY — before night {c.battle} of {LordCampaign.Nights}";
        Lb(new Rect(0, 2, W0, 28 * U), $"<b>{head}</b>", stBig2);
        Fill(LangR, new Color(.2f, .2f, .25f, .9f)); GUI.Label(LangR, Loc.Ko ? "English" : "한국어", stTag);   // the other language, in its own words (not through Loc)
        Lb(new Rect(0, 28 * U, W0, 24 * U), $"<size={(int)(12 * U)}><color=#ffd34a>GOLD {c.gold}</color>    walls: {new[] { "timber palisade", "stone", "stone + outer wall" }[c.wallStage]}    enemy x{LordCampaign.NightScale(c.battle):0.00}    perks {c.perks.Count}</size>", stBig2);
        if (dayStage == 0)
        {
            var r = new Rect(W0 * .08f, H0 * .2f, W0 * .84f, H0 * .42f); Fill(r, new Color(0, 0, 0, .72f));
            int last = c.results.Count > 0 ? c.results[c.results.Count - 1] : 0;
            string res = last == 2 ? "<color=#ff6050>THE CASTLE FELL</color>" : "<color=#9fe08a>THE CASTLE HELD</color>";
            Lb(new Rect(r.x, r.y + 10 * U, r.width, r.height), $"<b><size={(int)(22 * U)}>NIGHT {c.battle - 1}: {res}</size></b>\n\n" +
                $"<size={(int)(13 * U)}>enemies killed {c.lastKills}\nour fallen {c.lastFallen}" + (c.infirmary > 0 ? $"  (back from the infirmary {c.lastBack})" : "") +
                $"\nchampions you cut down {c.champsByLord}\n\n<color=#ffd34a>+{c.lastIncome} gold</color></size>", stBig2);
            Fill(DayCenterBtn, new Color(.25f, .45f, .25f, .95f)); Lb(DayCenterBtn, "<b>CONTINUE</b>", stBig2);
            return;
        }
        if (dayStage == 1)
        {
            Lb(new Rect(0, H0 * .18f, W0, 30 * U), "<b>The lord learns from the night — choose one</b>", stBig2);
            for (int k = 0; k < c.offer.Length; k++)
            {
                var r = PerkR(k); Fill(r, new Color(.12f, .1f, .06f, .9f)); Fill(new Rect(r.x, r.y, r.width, 6 * U), new Color(1f, .8f, .25f));
                Lb(new Rect(r.x + 6, r.y + 16 * U, r.width - 12, r.height), $"<b><size={(int)(16 * U)}>{BattleSim.PerkName[c.offer[k]]}</size></b>\n\n<size={(int)(12 * U)}>{BattleSim.PerkInfo[c.offer[k]]}</size>", stBig2);
            }
            return;
        }
        if (dayStage == 3)
        {
            bool won = c.results.Count >= LordCampaign.Nights && c.results[c.results.Count - 1] != 2;
            var r = new Rect(0, H0 * .3f, W0, 90 * U); Fill(r, new Color(0, 0, 0, .7f));
            Lb(r, won ? $"<b><size={(int)(24 * U)}>THE CASTLE STOOD FIVE NIGHTS</size></b>\n<size={(int)(13 * U)}>champions cut down by your hand: {c.champsByLord}</size>"
                             : $"<b><size={(int)(24 * U)}>THE CASTLE FELL ON NIGHT {c.results.Count}</size></b>\n<size={(int)(13 * U)}>build stronger walls sooner</size>", stBig2);
            Fill(DayCenterBtn, new Color(.6f, .45f, .15f, .95f)); Lb(DayCenterBtn, "<b>NEW CAMPAIGN</b>", stBig2);
            return;
        }
        // build sites
        for (int k = 0; k < LordCampaign.SiteCount; k++)
        {
            int cost = LordCampaign.Cost(c, k);
            var p = Scr(LordCampaign.SitePos[k] + (k >= 1 && k <= 3 ? float2(0, 9f) : 0), 5f);
            if (p.x < -999) { siteR[k] = default; continue; }
            var r = new Rect(p.x - 58 * U, p.y - 22 * U, 116 * U, 36 * U); siteR[k] = r;
            bool can = cost >= 0 && cost <= c.gold;
            Fill(r, k == daySite ? new Color(1f, .8f, .25f, .95f) : cost < 0 ? new Color(.15f, .3f, .15f, .75f) : can ? new Color(.12f, .1f, .06f, .85f) : new Color(.25f, .1f, .08f, .8f));
            Lb(r, $"<b><size={(int)(10 * U)}>{LordCampaign.SiteName[k]}</size></b>\n<size={(int)(10 * U)}>{(cost < 0 ? "done" : cost + " gold")}</size>", stTag);
        }
        if (daySite >= 0)
        {
            var pr = SitePanel; Fill(pr, new Color(0, 0, 0, .78f));
            int cost = LordCampaign.Cost(c, daySite);
            Lb(new Rect(pr.x + 8, pr.y + 4, pr.width - 16, pr.height), $"<b>{LordCampaign.SiteName[daySite]}</b>\n<size={(int)(11 * U)}>{LordCampaign.Next(c, daySite)}</size>", st);
            var br = SiteBuildR; Fill(br, cost < 0 ? new Color(.3f, .3f, .3f, .8f) : cost <= c.gold ? new Color(.7f, .5f, .12f, .95f) : new Color(.4f, .15f, .1f, .9f));
            Lb(br, cost < 0 ? "BUILT" : $"<b>BUILD</b>  {cost} gold", stBig2);
        }
        // actions
        int rc = LordCampaign.RepairCost(c), miss = LordCampaign.Missing(c), ac = LordCampaign.ArmourCost(c, ArmCls);
        string[] lab =
        {
            rc > 0 ? $"<b>REPAIR</b>  {rc}" : "walls whole",
            miss > 0 ? $"<b>RECRUIT</b> {miss} men\n<size={(int)(9 * U)}>{LordCampaign.RecruitPrice(c, ArmCls)} gold each</size>" : "squads full",
            c.smithy == 0 ? "ARMOUR\n<size=" + (int)(9 * U) + ">needs smithy</size>" : ac < 0 ? "best armour" : $"<b>ARMOUR</b> {LordCampaign.TypeName[ArmCls]}\n<size={(int)(9 * U)}>{ac} gold</size>",
            $"<b>NIGHT FALLS ▶</b>\n<size={(int)(9 * U)}>night {c.battle}</size>",
            $"<b>TROOPS</b> {LordCampaign.Squads(c)}/{LordCampaign.Slots(c)}\n<size={(int)(9 * U)}>form · retrain · send home</size>",
        };
        if (dayForm) FormGui(c, U);
        for (int k = 0; k < 5; k++) { var r = DayBtnR(k); Fill(r, k == 3 ? new Color(.55f, .15f, .12f, .95f) : k == 4 && dayForm ? new Color(.85f, .62f, .15f, .95f) : new Color(.12f, .1f, .06f, .88f)); Lb(r, lab[k], stTag); }
        // cards for picking squads
        for (int k = 0; k < cards.Count; k++)
        {
            int s = cards[k]; var q = sim.sq[s]; var r = CardR(k); bool kn = s == sim.guardSq;
            Fill(r, tsel.Contains(s) ? new Color(.85f, .62f, .15f, .95f) : new Color(0, 0, 0, .6f));
            Fill(new Rect(r.x, r.y, r.width, 5 * U), IconC(q, kn));
            int g = sim.GarrisonIndex(s); bool posted = g >= 0 && c.posted != null && g < c.posted.Length && c.posted[g];
            Lb(new Rect(r.x, r.y + 4 * U, r.width, r.height), $"<b><size={(int)(11 * U)}>{Icon(q, kn)}</size></b>\n{q.alive}\n<size={(int)(9 * U)}>{(posted ? "posted" : "at muster")}</size>", stTag);
        }
        Fill(AllR, new Color(.15f, .3f, .55f, .85f)); Lb(AllR, "<b>ALL</b>\npick", stTag);
        if (Time.time - dayNoteT < 2.5f) Lb(new Rect(0, H0 * .4f, W0, 30 * U), $"<b>{dayNote}</b>", stBig2);
    }

    void FormGui(CampaignState c, float U)
    {
        var p = FormPanel; Fill(p, new Color(0, 0, 0, .82f));
        int g = SelGarrison();
        string head = g >= 0 ? $"<b>RETRAIN</b> {LordCampaign.TypeName[c.squads[g].typ]} ({c.squads[g].men} men) as:" : $"<b>FORM A SQUAD</b> of {LordCampaign.Cap(c)} men  ({LordCampaign.Squads(c)}/{LordCampaign.Slots(c)} squads)";
        Lb(new Rect(p.x + 8 * U, p.y + 6 * U, p.width - 16 * U, 30 * U), $"<size={(int)(12 * U)}>{head}</size>", st);
        for (int k = 0; k < LordCampaign.Roster.Length; k++)
        {
            byte t = LordCampaign.Roster[k]; var r = FormR(k); bool open = LordCampaign.Unlocked(c, t);
            int cost = g >= 0 ? LordCampaign.RetrainCost(c, g, t) : LordCampaign.FormCost(c, t);
            bool same = g >= 0 && c.squads[g].typ == t;
            Fill(r, !open ? new Color(.18f, .18f, .18f, .85f) : same ? new Color(.15f, .3f, .15f, .9f) : cost <= c.gold ? new Color(.12f, .1f, .06f, .95f) : new Color(.3f, .1f, .08f, .9f));
            Fill(new Rect(r.x, r.y, 4 * U, r.height), TypeC(t) * (open ? 1f : .5f));
            string sub = !open ? (LordCampaign.Tier(t) == 1 ? "stone wall" : "outer wall") : same ? "now" : $"{cost} gold";
            Lb(new Rect(r.x + 4 * U, r.y, r.width - 4 * U, r.height), $"<b><size={(int)(11 * U)}>{LordCampaign.TypeName[t]}</size></b>  <size={(int)(9 * U)}>{sub}</size>\n<size={(int)(8 * U)}>{LordCampaign.TypeInfo[t]}</size>", stTag);
        }
        var d = DisbandR; Fill(d, g >= 0 ? new Color(.45f, .2f, .1f, .95f) : new Color(.2f, .2f, .2f, .8f));
        Lb(d, g >= 0 ? "<b>SEND HOME</b> the picked squad" : "pick a squad to retrain it or send it home", stTag);
    }
}
