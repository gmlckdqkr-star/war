using System;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Unity.Mathematics.math;

// Gate 3: the realm on screen. Between waves the castle is seen from above while the sim runs in real time (the
// preparation): build, train, place, level the lord, and watch the works outside the walls; raiding bands come for them
// and the lord may ride out (RIDE OUT) or let them be. "NEXT WAVE IN" counts down at the top; at 0 the scene reloads
// into the wave, seen from the lord, with no view from above: only the squad cards at the bottom give orders.
// A held wave pays its reward; then the next preparation. Saved as JSON after every step (realm.json).
public partial class BattleView
{
    bool realmPrepView;                     // this scene is a preparation (the sim runs; the day's screen is up)
    bool RealmWave => camp != null && camp.mode == 2 && !realmPrepView && lordMode;
    static bool realmReport;                // the scene after a wave: show its report first
    float prepSimT, prepSaveT;
    CampaignSquad[] prepSquads;             // the garrison as the preparation's sim was built from it

    static string RealmSavePath => Arg("-warSave", "") != "" ? Arg("-warSave", "") : Path.Combine(Application.persistentDataPath, "realm.json");   // gate 5b: the self-play keeps its own save
    static void SaveRealm(CampaignState c) { try { File.WriteAllText(RealmSavePath, JsonUtility.ToJson(c, true)); } catch (Exception e) { Debug.LogWarning(e.Message); } }
    static CampaignState LoadRealm()
    {
        try { if (File.Exists(RealmSavePath)) { var c = JsonUtility.FromJson<CampaignState>(File.ReadAllText(RealmSavePath)); if (c != null && c.version == 1 && c.mode == 2) { Realm.Normalize(c); return c; } } }
        catch (Exception e) { Debug.LogWarning(e.Message); }
        return null;
    }

    void RealmOpen(CampaignState c = null)
    {
        camp = c ?? LoadRealm() ?? Realm.New();
        Realm.Normalize(camp);
        realmPrepView = !camp.inWave || camp.Over;
        Begin(camp); LordSetup();
        CastleDress(realmPrepView);
        if (!realmPrepView) { day = false; sim.lordRescue = camp.battle == 1; return; }   // gate 5b: the first wave forgives a fall
        day = true; daySite = -1; tacNoSlow = true;
        prepSquads = (CampaignSquad[])camp.squads.Clone(); prepSimT = 0; prepSaveT = 0;
        if (camp.prepLeft < 0) camp.prepLeft = Realm.PrepTime(camp.battle);
        dayStage = camp.Over ? 3 : realmReport && camp.results.Count > 0 ? 0 : camp.offer != null && camp.offer.Length > 0 ? 1 : 2;
        realmReport = false;
        TacToggle(dayStage != 2);   // gate 5: the report, the perk and the end are read from above; the day itself is ridden
        if (dayStage != 2) { tacPivot = tacPv = float3(0, 0, 120f); tacDist = tacDv = 260f; tacK = 1f; }
    }

    // every frame of a preparation (after the sim stepped)
    void RealmPrepTick()
    {
        if (realmPrepView && dayStage == 2 && tac) { TacToggle(false); tacK = 0f; camInit = false; }   // gate 5b: a cut into the saddle, not a swing   // gate 5: off the report: into the saddle
        if (!realmPrepView || sim == null || dayStage != 2) { if (sim != null) prepSimT = sim.time; return; }
        float d = sim.time - prepSimT; prepSimT = sim.time;
        if (d <= 0) return;
        Realm.Produce(camp, d, sim.plundered); Realm.Plunder(camp, d, sim.plundered);
        if (!GuideOn) camp.prepLeft -= d;   // gate 4b: the first preparation waits for you
        if (demo == "" && Time.time - prepSaveT > 5f) { prepSaveT = Time.time; SaveRealm(camp); }
        if (camp.prepLeft <= 0 || sim.outcome != 0) RealmStartWave();
    }

    void RealmStartWave()
    {
        Realm.AfterPrep(camp, sim, prepSquads);
        Realm.Recruit(camp);   // gate 5: the gaps are filled at dusk, with what food and gold there is
        camp.inWave = true; camp.prepLeft = -1f;
        if (demo != "") return;
        SaveRealm(camp); SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    void RealmWaveOver()
    {
        if (sim.outcome != 0) { camp.guide = 1; guideReplay = false; Realm.AfterWave(camp, sim); if (demo == "") SaveRealm(camp); }
        realmReport = true;
        if (demo == "") SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // the garrison changed in a preparation: it marches out with the next wave (the men on the field now stay as they are)
    void RealmNote(string s) { if (demo == "") SaveRealm(camp); Note(s); }

    // ---- layout ----
    Rect RideR => new Rect(6 * Ui, CardsTop - DayBtnH - 8 * Ui, 190 * Ui, DayBtnH);
    Rect ProdSiteR(int k)
    {
        var p = Scr(Realm.PlotPos[k], 6f);
        return p.x < -999 ? default : new Rect(p.x - 62 * Ui, p.y - 26 * Ui, 124 * Ui, 44 * Ui);
    }
    // gate 4a: a work's panel has two buttons: build / upgrade / mend on the left, the watchtower on the right
    Rect WorkBtnR { get { var b = SiteBuildR; return new Rect(b.x, b.y, b.width * .58f - 3 * Ui, b.height); } }
    Rect WatchR { get { var b = SiteBuildR; return new Rect(b.x + b.width * .58f + 3 * Ui, b.y, b.width * .42f - 3 * Ui, b.height); } }

    static string Mss(float t) { int s = max(0, (int)ceil(t)); return $"{s / 60}:{s % 60:00}"; }

    bool RealmPress(Vector2 gp)
    {
        var c = camp;
        if (LangR.Contains(gp)) { LangToggle(); return true; }
        if (dayStage == 2 && GuideR.Contains(gp)) { guideReplay = !guideReplay; guideStep = 0; return true; }   // gate 4b: HOW TO PLAY
        if (dayStage == 0) { if (DayCenterBtn.Contains(gp)) dayStage = c.Over ? 3 : c.offer != null && c.offer.Length > 0 ? 1 : 2; return true; }
        if (dayStage == 1) { for (int k = 0; k < c.offer.Length; k++) if (PerkR(k).Contains(gp)) { LordCampaign.Take(c, c.offer[k]); dayStage = 2; RealmNote(BattleSim.PerkName[c.offer.Length > 0 ? c.offer[0] : 0]); } return true; }
        if (dayStage == 3)
        {
            if (DayCenterBtn.Contains(gp)) { var n = Realm.New(); SaveRealm(n); SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); }
            return true;
        }
        if (RideR.Contains(gp)) { sim.RideOut(); TacToggle(false); return true; }
        if (dayForm && RealmFormPress(gp)) return true;
        if (daySite >= 10 && WatchR.Contains(gp))
        {
            int k = daySite - 10; var w = Realm.WatchCost(c, k);
            if (c.prod[k] == 0) Note("build the work first");
            else if (w.gold < 0) Note("it has its watchtower");
            else if (Realm.BuildWatch(c, k)) { RealmNote("watchtower built (12 bowmen, from the next preparation)"); CastleDress(true); }
            else Note($"not enough ({Realm.Str(w)})");
            return true;
        }
        if (daySite >= 10 && WorkBtnR.Contains(gp))
        {
            int k = daySite - 10;
            var mend = Realm.MendCost(c, k);
            if (mend.gold >= 0) { if (Realm.Mend(c, k)) RealmNote(Realm.PlotName(k) + " mended"); else Note($"not enough ({Realm.Str(mend)})"); }
            else { var p = Realm.ProdCost(c, k); if (p.gold == -1) Note("needs a stronger castle"); else if (p.gold == -2) Note($"no room for another work ({Realm.Works(c)}/{Realm.MaxWorks(c)}): a stronger castle allows more"); else if (Realm.BuildProd(c, k)) { guideStep = 1; RealmNote($"{Realm.PlotName(k)} Lv{c.prod[k]}"); CastleDress(true); } else Note($"not enough ({Realm.Str(p)})"); }
            return true;
        }
        if (daySite >= 0 && daySite < 10 && SiteBuildR.Contains(gp))
        {
            {
                var p = Realm.SiteCost(c, daySite);
                if (p.gold < 0) Note("nothing more to build there");
                else if (Realm.BuildSite(c, daySite)) { RealmNote(LordCampaign.SiteName[daySite] + " built"); DayRefresh(); }
                else Note($"not enough ({Realm.Str(p)})");
            }
            return true;
        }
        if (daySite >= 0 && SitePanel.Contains(gp)) return true;
        for (int k = 0; k < 6; k++)
        {
            if (!DayBtnOpen(k) || !DayBtnR(k).Contains(gp)) continue;
            switch (k)
            {
                case 0: if (LordCampaign.Missing(c) <= 0) Note("every squad is full"); else if (Realm.Recruit(c)) RealmNote("recruits join at the wave"); else Note("not enough food or gold"); break;
                case 1: { int h = Realm.HeroCost(c); if (h < 0) Note("the lord is at his best"); else if (Realm.Hero(c)) RealmNote($"the lord: level {c.heroLvl}"); else Note($"not enough gold ({h})"); break; }
                case 2: { int ac = LordCampaign.ArmourCost(c, ArmCls); if (c.smithy == 0) Note("build the smithy first"); else if (ac < 0) Note("best armour already"); else if (LordCampaign.Armour(c, ArmCls)) RealmNote($"{LordCampaign.TypeName[ArmCls]} armoured"); else Note($"not enough gold ({ac})"); break; }
                case 3: camp.prepLeft = 0; RealmStartWave(); break;
                case 4: dayForm = !dayForm; if (dayForm) daySite = -1; break;
                case 5:
                {
                    int g = SelGarrison();
                    if (g < 0 || !W.Shoots(c.squads[g].typ)) Note("pick one squad of bowmen");
                    else { c.squads[g].yard = !c.squads[g].yard; RealmNote(c.squads[g].yard ? "they will stand in the yard" : "back to the wall walk"); }
                    break;
                }
            }
            return true;
        }
        for (int k = 0; k < Realm.Plots; k++) if (ProdSiteR(k).Contains(gp)) { daySite = daySite == 10 + k ? -1 : 10 + k; dayForm = false; return true; }
        if (SitesOpen) for (int k = 0; k < LordCampaign.SiteCount; k++) if (siteR[k].Contains(gp)) { daySite = daySite == k ? -1 : k; dayForm = false; return true; }
        return false;
    }

    bool RealmFormPress(Vector2 gp)
    {
        int g = SelGarrison(); var c = camp;
        for (int k = 0; k < LordCampaign.Roster.Length; k++)
        {
            if (!FormR(k).Contains(gp)) continue;
            byte t = LordCampaign.Roster[k];
            if (!LordCampaign.Unlocked(c, t)) { Note(LordCampaign.Tier(t) == 1 ? "needs the stone wall" : "needs the outer wall"); return true; }
            if (g >= 0)
            {
                if (c.squads[g].typ == t) { Note("they are that already"); return true; }
                var p = Realm.RetrainCost(c, g, t);
                if (Realm.Retrain(c, g, t)) RealmNote($"retrained as {LordCampaign.TypeName[t]} (from the next wave)"); else Note($"not enough ({Realm.Str(p)})");
            }
            else
            {
                if (LordCampaign.Squads(c) >= LordCampaign.Slots(c)) { Note("no room: build the barracks, or send a squad home"); return true; }
                var p = Realm.FormCost(c, t);
                if (Realm.Form(c, t)) RealmNote($"{LordCampaign.TypeName[t]} formed (they march out with the next wave)"); else Note($"not enough ({Realm.Str(p)})");
            }
            return true;
        }
        if (DisbandR.Contains(gp)) { if (g < 0) Note("pick one squad to send home"); else if (LordCampaign.Disband(c, g)) RealmNote("squad sent home"); return true; }
        return FormPanel.Contains(gp);
    }

    void RealmGui()
    {
        float U = Ui, W0 = Screen.width, H0 = Screen.height; var c = camp;
        RefreshCards();
        Fill(new Rect(0, 0, W0, 58 * U), new Color(.05f, .04f, .02f, .72f));
        Fill(LangR, new Color(.2f, .2f, .25f, .9f)); GUI.Label(LangR, Loc.Ko ? "English" : "한국어", stTag);
        if (dayStage == 0)
        {
            var r = new Rect(W0 * .08f, H0 * .16f, W0 * .84f, H0 * .5f); Fill(r, new Color(0, 0, 0, .74f));
            int last = c.results.Count > 0 ? c.results[c.results.Count - 1] : 0;
            string res = last == 2 ? "<color=#ff6050>THE CASTLE FELL</color>" : "<color=#9fe08a>THE WAVE IS HELD</color>";
            Lb(new Rect(r.x, r.y + 10 * U, r.width, r.height), $"<b><size={(int)(22 * U)}>WAVE {c.battle - 1}: {res}</size></b>\n\n" +
                $"<size={(int)(13 * U)}>enemies killed {c.lastKills}\nour fallen {c.lastFallen}" + (c.infirmary > 0 ? $"  (back from the infirmary {c.lastBack})" : "") +
                $"\nchampions you cut down {c.champsByLord}\nraiding bands driven off {c.raidsBeaten}/{c.raidsTotal}   carried off by raiders {c.stolen}\n\n<color=#ffd34a>reward +{c.lastIncome} gold</color></size>", stBig2);
            Fill(DayCenterBtn, new Color(.25f, .45f, .25f, .95f)); Lb(DayCenterBtn, "<b>CONTINUE</b>", stBig2);
            return;
        }
        if (dayStage == 1)
        {
            Lb(new Rect(0, H0 * .18f, W0, 30 * U), "<b>The lord learns from the wave — choose one</b>", stBig2);
            for (int k = 0; k < c.offer.Length; k++)
            {
                var r = PerkR(k); Fill(r, new Color(.12f, .1f, .06f, .9f)); Fill(new Rect(r.x, r.y, r.width, 6 * U), new Color(1f, .8f, .25f));
                Lb(new Rect(r.x + 6, r.y + 16 * U, r.width - 12, r.height), $"<b><size={(int)(16 * U)}>{BattleSim.PerkName[c.offer[k]]}</size></b>\n\n<size={(int)(12 * U)}>{BattleSim.PerkInfo[c.offer[k]]}</size>", stBig2);
            }
            return;
        }
        if (dayStage == 3)
        {
            bool won = c.battle > Realm.Waves && (c.results.Count == 0 || c.results[c.results.Count - 1] != 2);
            var r = new Rect(0, H0 * .3f, W0, 96 * U); Fill(r, new Color(0, 0, 0, .7f));
            Lb(r, won ? $"<b><size={(int)(24 * U)}>CHAPTER 1 COMPLETE: TEN WAVES HELD</size></b>\n<size={(int)(13 * U)}>champions cut down by your hand: {c.champsByLord}</size>"
                      : $"<b><size={(int)(24 * U)}>THE CASTLE FELL IN WAVE {c.results.Count}</size></b>\n<size={(int)(13 * U)}>stronger walls, and the right men for what comes</size>", stBig2);
            Fill(DayCenterBtn, new Color(.6f, .45f, .15f, .95f)); Lb(DayCenterBtn, "<b>NEW CHAPTER</b>", stBig2);
            return;
        }
        // the timer, the stores
        Lb(new Rect(0, 0, W0, 30 * U), $"<b>WAVE {c.battle}/{Realm.Waves}{(c.battle == 5 || c.battle == 10 ? "  BOSS" : "")} — {(GuideOn ? "<color=#ffd34a>no time limit</color>" : $"NEXT WAVE IN <color=#ffd34a>{Mss(c.prepLeft)}</color>")}</b>", stBig2);
        Fill(GuideR, guideReplay ? new Color(.85f, .62f, .15f, .9f) : new Color(.2f, .2f, .25f, .9f)); GUI.Label(GuideR, Loc.T("HOW TO PLAY"), stTag);
        string R(int k) => $"{Realm.ResName[k]} {Realm.Res(c, k)} <size={(int)(9 * U)}>(+{Realm.KindRate(c, k) * 60f:0}/min)</size>";
        Lb(new Rect(0, 29 * U, W0, 26 * U), $"<size={(int)(12 * U)}><color=#e8d27a>{R(3)}</color>   <color=#b9e08a>{R(0)}</color>   <color=#d9a86b>{R(1)}</color>   <color=#c8c8d0>{R(2)}</color>   lord Lv{c.heroLvl}   coming: {Realm.Preview(c.battle)}</size>", stBig2);
        // the castle's sites
        for (int k = 0; k < LordCampaign.SiteCount; k++)
        {
            var p = Realm.SiteCost(c, k);
            var sp = Scr(LordCampaign.SitePos[k] + (k >= 1 && k <= 3 ? float2(0, 9f) : 0), 5f);
            if (sp.x < -999 || !SitesOpen) { siteR[k] = default; continue; }   // gate 4b: the castle opens from wave 2
            var r = new Rect(sp.x - 62 * U, sp.y - 22 * U, 124 * U, 38 * U); siteR[k] = r;
            bool can = p.gold >= 0 && Realm.Can(c, p);
            Fill(r, k == daySite ? new Color(1f, .8f, .25f, .95f) : p.gold < 0 ? new Color(.15f, .3f, .15f, .75f) : can ? new Color(.12f, .1f, .06f, .85f) : new Color(.25f, .1f, .08f, .8f));
            Lb(r, $"<b><size={(int)(10 * U)}>{LordCampaign.SiteName[k]}</size></b>\n<size={(int)(9 * U)}>{(p.gold < 0 ? "done" : Realm.Str(p))}</size>", stTag);
        }
        // the plots outside the walls: the works the player put there, and the empty ground (what it would give, how rich)
        for (int k = 0; k < Realm.Plots; k++)
        {
            var r = ProdSiteR(k); if (r.width <= 0) continue;
            bool raid = sim.plundered[k], built = c.prod[k] > 0;
            if (!built && daySite != 10 + k) { r = new Rect(r.x + r.width * .15f, r.y + r.height * .2f, r.width * .7f, r.height * .65f); }   // empty ground: a smaller tag
            Fill(r, daySite == 10 + k ? new Color(1f, .8f, .25f, .95f) : raid ? new Color(.6f, .1f, .08f, .9f) : !built ? new Color(.1f, .1f, .1f, .5f) : new Color(.1f, .14f, .08f, .85f));
            if (built) Fill(new Rect(r.x, r.yMax - 4 * U, r.width * c.prodHp[k], 4 * U), new Color(.4f, .9f, .3f));
            string rich = $"{Realm.RingName[Realm.Ring(k)]} x{Realm.PlotRich[k]:0.0}";
            string line2 = !built ? rich : raid ? "<color=#ffd0c0>PLUNDERED!</color>" : $"+{Realm.RateOf(c, k) * 60f:0} {Realm.ResName[Realm.PlotKind[k]]}/min";
            Lb(r, $"<b><size={(int)((built ? 10 : 8) * U)}>{Realm.PlotName(k)}{(built ? " Lv" + c.prod[k] : "")}{(built && c.watch[k] ? " +tower" : "")}</size></b>\n<size={(int)((built ? 9 : 8) * U)}>{line2}</size>", stTag);
        }
        if (daySite >= 0)
        {
            var pr = SitePanel; Fill(pr, new Color(0, 0, 0, .8f)); var br = SiteBuildR;
            if (daySite >= 10)
            {
                int k = daySite - 10; var mend = Realm.MendCost(c, k); var p = Realm.ProdCost(c, k); var w = Realm.WatchCost(c, k);
                string ring = Realm.Ring(k) == 2 ? "Far out: rich ground, and the raiders want it most. A long ride for the lord." : Realm.Ring(k) == 0 ? "Close to the wall: poor ground, but quick to defend." : "Halfway out.";
                Lb(new Rect(pr.x + 8, pr.y + 4, pr.width - 16, pr.height), $"<b>{Realm.PlotName(k)}</b>  <size={(int)(10 * U)}>{Realm.RingName[Realm.Ring(k)]} x{Realm.PlotRich[k]:0.0}</size>\n<size={(int)(11 * U)}>{ring} Level {c.prod[k]}/{Realm.MaxProd(c)}, works {Realm.Works(c)}/{Realm.MaxWorks(c)}" + (c.prod[k] > 0 ? $", condition {c.prodHp[k] * 100:0}%" : "") + "</size>", st);
                var wb = WorkBtnR; bool m = mend.gold >= 0;
                Fill(wb, m ? new Color(.25f, .45f, .25f, .95f) : p.gold < 0 ? new Color(.3f, .3f, .3f, .8f) : Realm.Can(c, p) ? new Color(.7f, .5f, .12f, .95f) : new Color(.4f, .15f, .1f, .9f));
                Lb(wb, m ? $"<b>MEND</b>  {Realm.Str(mend)}" : p.gold == -1 ? "needs a stronger castle" : p.gold == -2 ? "no room for more works" : $"<b>{(c.prod[k] == 0 ? "BUILD" : "UPGRADE")}</b>  {Realm.Str(p)}", stTag);
                var wr = WatchR;
                Fill(wr, c.prod[k] == 0 ? new Color(.2f, .2f, .2f, .7f) : w.gold < 0 ? new Color(.15f, .3f, .15f, .8f) : Realm.Can(c, w) ? new Color(.45f, .35f, .15f, .95f) : new Color(.4f, .15f, .1f, .9f));
                Lb(wr, c.prod[k] == 0 ? "<size=" + (int)(9 * U) + ">WATCHTOWER\nbuild the work first</size>" : w.gold < 0 ? "<b>WATCHTOWER</b>\nbuilt" : $"<b>WATCHTOWER</b>\n<size={(int)(9 * U)}>12 bowmen · {Realm.Str(w)}</size>", stTag);
            }
            else
            {
                var p = Realm.SiteCost(c, daySite);
                Lb(new Rect(pr.x + 8, pr.y + 4, pr.width - 16, pr.height), $"<b>{LordCampaign.SiteName[daySite]}</b>\n<size={(int)(11 * U)}>{LordCampaign.Next(c, daySite)}</size>", st);
                Fill(br, p.gold < 0 ? new Color(.3f, .3f, .3f, .8f) : Realm.Can(c, p) ? new Color(.7f, .5f, .12f, .95f) : new Color(.4f, .15f, .1f, .9f));
                Lb(br, p.gold < 0 ? "BUILT" : $"<b>BUILD</b>  {Realm.Str(p)}", stBig2);
            }
        }
        int miss = LordCampaign.Missing(c), ac = LordCampaign.ArmourCost(c, ArmCls), hc = Realm.HeroCost(c);
        int gsel = SelGarrison();
        string[] lab =
        {
            miss > 0 ? $"<b>RECRUIT</b> {miss} men\n<size={(int)(9 * U)}>3 food + {LordCampaign.RecruitPrice(c, ArmCls)} gold each</size>" : "squads full",
            hc < 0 ? "lord at his best" : $"<b>LORD Lv{c.heroLvl + 1}</b>\n<size={(int)(9 * U)}>{hc} gold · HP +15 % · sword +12 %</size>",
            c.smithy == 0 ? "ARMOUR\n<size=" + (int)(9 * U) + ">needs smithy</size>" : ac < 0 ? "best armour" : $"<b>ARMOUR</b> {LordCampaign.TypeName[ArmCls]}\n<size={(int)(9 * U)}>{ac} gold</size>",
            $"<b>WAVE NOW ▶</b>\n<size={(int)(9 * U)}>skip the wait</size>",
            $"<b>TROOPS</b> {LordCampaign.Squads(c)}/{LordCampaign.Slots(c)}\n<size={(int)(9 * U)}>form · retrain · send home</size>",
            gsel >= 0 && W.Shoots(c.squads[gsel].typ) ? (c.squads[gsel].yard ? "<b>TO THE WALL</b>\n<size=" + (int)(9 * U) + ">bowmen back up</size>" : "<b>INTO THE YARD</b>\n<size=" + (int)(9 * U) + ">against harpies</size>") : "YARD BOWMEN\n<size=" + (int)(9 * U) + ">pick a bow squad</size>",
        };
        if (dayForm) RealmFormGui(c, U);
        for (int k = 0; k < 6; k++) { if (!DayBtnOpen(k)) continue; var r = DayBtnR(k); Fill(r, k == 3 ? new Color(.55f, .15f, .12f, .95f) : k == 4 && dayForm ? new Color(.85f, .62f, .15f, .95f) : new Color(.12f, .1f, .06f, .88f)); Lb(r, lab[k], stTag); }
        for (int k = 0; k < cards.Count; k++)
        {
            int s = cards[k]; var q = sim.sq[s]; var r = CardR(k); bool kn = s == sim.guardSq;
            Fill(r, tsel.Contains(s) ? new Color(.85f, .62f, .15f, .95f) : new Color(0, 0, 0, .6f));
            Fill(new Rect(r.x, r.y, r.width, 5 * U), IconC(q, kn));
            int g = sim.GarrisonIndex(s); bool yard = g >= 0 && g < c.squads.Length && c.squads[g].yard;
            Lb(new Rect(r.x, r.y + 4 * U, r.width, r.height), $"<b><size={(int)(11 * U)}>{Icon(q, kn)}</size></b>\n{q.alive}\n<size={(int)(9 * U)}>{(yard ? "in the yard" : q.wall != 0 ? "on the wall" : "on the ground")}</size>", stTag);
        }
        Fill(AllR, new Color(.15f, .3f, .55f, .85f)); Lb(AllR, "<b>ALL</b>\npick", stTag);
        Fill(RideR, new Color(.55f, .3f, .1f, .95f)); Lb(RideR, "<b>RIDE OUT</b>\n<size=" + (int)(9 * U) + ">the lord against the raiders</size>", stTag);
        if (Time.time - dayNoteT < 2.5f) Lb(new Rect(0, H0 * .4f, W0, 30 * U), $"<b>{dayNote}</b>", stBig2);
        GuideDayGui();
        if (!GuideOn && c.battle <= 3 && Unlock == c.battle && c.battle >= 2) Lb(new Rect(0, 100 * U, W0, 26 * U), c.battle == 2 ? "<color=#ffe27a><b>NEW: the castle's buildings, recruits, the lord's level</b></color>" : "<color=#ffe27a><b>NEW: armour, troops, yard bowmen</b></color>", stBig2);
    }

    void RealmFormGui(CampaignState c, float U)
    {
        var p = FormPanel; Fill(p, new Color(0, 0, 0, .82f));
        int g = SelGarrison();
        string head = g >= 0 ? $"<b>RETRAIN</b> {LordCampaign.TypeName[c.squads[g].typ]} ({c.squads[g].men} men) as:" : $"<b>FORM A SQUAD</b> of {LordCampaign.Cap(c)} men  ({LordCampaign.Squads(c)}/{LordCampaign.Slots(c)} squads)";
        Lb(new Rect(p.x + 8 * U, p.y + 6 * U, p.width - 16 * U, 30 * U), $"<size={(int)(12 * U)}>{head}</size>", st);
        for (int k = 0; k < LordCampaign.Roster.Length; k++)
        {
            byte t = LordCampaign.Roster[k]; var r = FormR(k); bool open = LordCampaign.Unlocked(c, t);
            var cost = g >= 0 ? Realm.RetrainCost(c, g, t) : Realm.FormCost(c, t);
            bool same = g >= 0 && c.squads[g].typ == t;
            Fill(r, !open ? new Color(.18f, .18f, .18f, .85f) : same ? new Color(.15f, .3f, .15f, .9f) : Realm.Can(c, cost) ? new Color(.12f, .1f, .06f, .95f) : new Color(.3f, .1f, .08f, .9f));
            Fill(new Rect(r.x, r.y, 4 * U, r.height), TypeC(t) * (open ? 1f : .5f));
            string sub = !open ? (LordCampaign.Tier(t) == 1 ? "stone wall" : "outer wall") : same ? "now" : Realm.Str(cost);
            Lb(new Rect(r.x + 4 * U, r.y, r.width - 4 * U, r.height), $"<b><size={(int)(11 * U)}>{LordCampaign.TypeName[t]}</size></b>  <size={(int)(9 * U)}>{sub}</size>\n<size={(int)(8 * U)}>{LordCampaign.TypeInfo[t]}</size>", stTag);
        }
        var d = DisbandR; Fill(d, g >= 0 ? new Color(.45f, .2f, .1f, .95f) : new Color(.2f, .2f, .2f, .8f));
        Lb(d, g >= 0 ? "<b>SEND HOME</b> the picked squad" : "pick a squad to retrain it or send it home", stTag);
    }

    // over the lord's view in a preparation: the timer
    void RealmTimerGui()
    {
        float U = Ui, W0 = Screen.width;
        Fill(new Rect(W0 * .3f, 0, W0 * .4f, 30 * U), new Color(0, 0, 0, .6f));
        Lb(new Rect(0, 0, W0, 30 * U), $"<b>NEXT WAVE IN <color=#ffd34a>{Mss(camp.prepLeft)}</color></b>", stBig2);
        int raid = 0; for (int k = 0; k < Realm.Plots; k++) if (sim.plundered[k]) raid++;
        if (raid > 0) Lb(new Rect(0, 28 * U, W0, 24 * U), $"<color=#ff8070><b>{raid} works plundered</b></color>", stBig2);
    }
}
