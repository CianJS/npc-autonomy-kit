using System;
using UnityEngine;
using static UnityEngine.Mathf;

// All state changes live in the game. Rendering only reads these values.
public partial class Demo
{
    sealed class Round
    {
        public int bread, rep, cups, coffee;
        public float heat = 30, brewed, wash, resume = -1;
        public bool broken;
        public int tool, trust, seeds, water;
        public float asked = -1;
        public int hit, miss, combo, best, judged;
        public float lastTap = -10, lead = -1, feedback = -10;
        public string grade = "";
        public int hp = 17, potions, used;
        public float heal = -1;
        public int owner = 7, points = 12;
        public float cut, shot = -1, shotError;
        public bool movingOut, blocked, shotFinished;
        public BattleReport battle;
        public float fire = 60, camp = -1, lastBuild, back = -1, chop = -1;
        public int wood;
    }

    Round state;
    const float beat = .48f;
    const float flight = 3.145f;
    const float basketTime = 1.04f;
    const float drinkTime = 4.30f;

    void decide(long tick)
    {
        require(npc.Step(tick), "decision tick");
        if (npc.Ticket == 0) return;
        changed = true; clock = now; done = false;
        if (withVoice) requestSpeech();
    }
    bool finish(bool success = true, int score = 0)
    {
        return npc.Finish(active, success, score);
    }
    void complete(string result)
    {
        if (done) return;
        require(finish(), "action complete");
        done = true;
        Debug.Log($"EFFECT {game} {act} {result} t={now:F3} frame={step} need={npc.NeedLevel}");
    }
    void play(KeyCode key)
    {
        var r = state;
        bool a = key == KeyCode.A, d = key == KeyCode.D, space = key == KeyCode.Space;
        switch (game)
        {
            case "cafe":
                if (r.broken)
                {
                    if (a && r.rep < 3)
                    {
                        r.rep++;
                        if (r.rep == 3)
                        {
                            r.broken = false; r.heat = 0;
                            require(npc.SetAvailable("brew", true), "repair");
                        }
                    }
                }
                else if (!changed && r.coffee < 2)
                {
                    if (a) r.heat = Max(0, r.heat - 45);
                    if (d && r.bread < 2) { r.bread++; r.heat += 32; }
                }
                break;
            case "life":
                if (r.seeds > 0) return;
                if ((a || d) && (r.tool == 0 || r.tool < 0 && a && done))
                {
                    int delta = a ? 30 : -30;
                    require(npc.ObserveInteraction(npc.LastEventId + 1, "player", story.cause, delta,
                        a ? "기쁨" : story.mood, 60, memoryKey: "incident"), "borrowed tool");
                    r.trust += delta; r.tool = a ? 1 : -1;
                    r.asked = -1;
                }
                else if (space && r.tool != 0 && r.asked < 0)
                {
                    r.asked = now;
                    if (npc.Ticket != 0) require(npc.Cancel(active), "reconsider seed request");
                    decide(npc.Tick + 1);
                }
                break;
            case "rhythm":
                if (!space || done) return;
                if (!changed)
                {
                    if (r.lead >= 0)
                    {
                        float error = Abs(now - r.lead - beat);
                        int quality = Max(0, 34 - RoundToInt(error * 140));
                        require(npc.Cancel(active) && npc.SetPriority("join_beat", 8 + quality), "count in");
                        require(npc.Step(npc.Tick + 1), "joining");
                        if (act == "join_beat")
                        {
                            changed = true; clock = now; r.grade = "SYNC"; r.feedback = now;
                            if (withVoice) requestSpeech();
                        }
                    }
                    r.lead = now;
                }
                else
                {
                    float error = Abs(elapsed - (r.judged + 1) * beat);
                    if (error <= .13f && r.judged < 8)
                    {
                        r.judged++; r.hit++; r.combo++; r.best = Max(r.best, r.combo); r.lastTap = now;
                        r.grade = error < .06f ? "PERFECT!" : "GOOD";
                    }
                    else
                    {
                        r.combo = 0; r.grade = "EARLY";
                    }
                    r.feedback = now;
                }
                break;
            case "rpg":
                if (!changed && (a || d))
                {
                    require(npc.Consent(active, a), "treatment consent");
                    if (a) { clock = now; changed = true; }
                    else decide(npc.Tick + 1);
                }
                else if (space && r.potions > 0 && r.hp < 40)
                {
                    r.potions--; r.used++; r.hp = Min(40, r.hp + 18); r.heal = now;
                    Debug.Log($"USE item=potion hp={r.hp} t={now:F3}");
                }
                break;
            case "sports":
                if (!changed && now < 19)
                {
                    if (d || a) r.movingOut = d;
                }
                else if (space && r.owner == 9 && r.shot < 0 && now < 19)
                {
                    r.shot = now; r.shotError = Abs(aim - .5f);
                    r.owner = 0;
                }
                break;
            case "strategy":
                battleOrder(key);
                break;
            case "survival":
                if (r.camp < 0) { r.camp = now; r.lastBuild = now; }
                if (r.wood >= 5) break;
                if (a) r.fire = Min(100, r.fire + 40);
                if (d && now - r.chop >= .68f) { r.chop = now; r.wood++; }
                break;
        }
    }

    float aim => PingPong((elapsed - flight) / 1.4f, 1);
    void simulate(float delta)
    {
        var r = state;
        switch (game)
        {
            case "cafe":
                if (!changed && r.coffee < 2)
                {
                    r.heat += 10 * delta;
                    r.brewed += delta;
                    if (r.heat >= 100)
                    {
                        r.broken = true; r.heat = 100;
                        require(npc.SetAvailable("brew", false), "boiler overheated");
                        decide(npc.Tick + 1);
                    }
                    else if (r.brewed >= 2.5f)
                    {
                        require(finish(), "serve coffee"); r.coffee++; r.brewed = 0;
                        if (r.coffee < 2) require(npc.Step(npc.Tick + 1), "next order");
                    }
                }
                if (changed && act == "wash_cups" && !done && elapsed >= 2.05f)
                {
                    r.wash += delta;
                    if (r.wash >= .54f)
                    {
                        r.cups++; r.wash -= .54f;
                        if (r.cups == 3) complete("cups=" + r.cups);
                    }
                }
                if (done && !r.broken && r.resume < 0)
                {
                    require(npc.SetAvailable("wash_cups", false) && npc.Step(npc.Tick + 1), "resume order");
                    if (act == "brew") r.resume = now;
                }
                if (r.resume >= 0 && r.coffee < 2 && now - r.resume > 1.6f)
                {
                    r.brewed += delta;
                    if (r.brewed >= 2.5f && finish())
                    {
                        r.brewed = 0; r.coffee++;
                        if (r.coffee < 2) require(npc.Step(npc.Tick + 1), "continue service");
                    }
                }
                break;
            case "life":
                if (changed && !done)
                {
                    if (act == "water_flowers")
                    {
                        r.water = FloorToInt(lin(2.17f, 3.955f, elapsed) * 100);
                        if (r.water >= 100) complete("water=" + r.water);
                    }
                    else if (act == "share_seeds" && elapsed >= seedDuration)
                    {
                        complete("seed handoff"); r.seeds++;
                    }
                }
                break;
            case "rhythm":
                if (!changed || done) break;
                while (r.judged < 8 && elapsed > (r.judged + 1) * beat + .13f)
                {
                    r.miss++; r.judged++; r.combo = 0; r.grade = "MISS"; r.feedback = now;
                }
                if (r.judged == 8 && elapsed >= 8 * beat + .15f) complete($"hits={r.hit} misses={r.miss} combo={r.combo}");
                break;
            case "rpg":
                if (changed && !done)
                {
                    if (act == "treat" && elapsed >= 1.25f)
                    {
                        complete("treatment"); r.hp = 40; r.heal = now;
                    }
                    else if (act == "fetch_supplies" && elapsed >= 4.28f)
                    {
                        complete("potion delivered hp=" + r.hp); r.potions++;
                    }
                }
                break;
            case "sports":
                if (!changed && now < 19)
                {
                    r.cut = MoveTowards(r.cut, r.movingOut ? 1 : 0, delta * 1.35f);
                    float gap = defenderX - wingX;
                    if (gap < 2.26f && now < 19 && (!r.blocked || r.cut > .86f))
                    {
                        r.blocked = true;
                        require(finish(false, -80), "defended drive");
                        require(npc.SetAvailable("pass", r.cut > .86f), "open receiver");
                        require(npc.Step(npc.Tick + 1), "recover possession");
                        if (act == "pass")
                        {
                            changed = true; clock = now;
                            if (withVoice) requestSpeech();
                        }
                    }
                }
                else if (!done && act == "pass")
                {
                    if (elapsed >= 1.78f) r.owner = 0;
                    if (elapsed >= flight) { complete("pass received"); r.owner = 9; }
                }
                if (r.shot >= 0 && !r.shotFinished && now - r.shot >= basketTime)
                {
                    r.shotFinished = true;
                    if (r.shotError <= .16f) r.points += 2;
                    Debug.Log($"SHOT error={r.shotError:F3} score={r.points} t={now:F3}");
                }
                break;
            case "strategy":
                advanceBattle(now);
                break;
            case "survival":
                if (r.camp < 0) break;
                if (r.wood < 5) r.fire = Max(0, r.fire - 14 * delta);
                if (act == "filter_water" && !done && elapsed >= drinkTime)
                {
                    complete("drink"); r.back = now;
                }
                if (r.back >= 0 && now - r.back > 1.8f && act == "filter_water")
                {
                    require(npc.Step(npc.Tick + 1), "return to work"); r.lastBuild = now;
                }
                if (r.wood >= 5 && act == "build_shelter" && npc.Ticket != 0)
                {
                    require(finish(), "last plank");
                }
                else if (r.wood < 5 && act == "build_shelter" && now - r.lastBuild >= 1.17f)
                {
                    r.lastBuild = now;
                    require(finish(), "hammer"); r.wood++;
                    if (r.wood < 5)
                    {
                        require(npc.SetAvailable("filter_water", r.fire > 0), "water access");
                        require(npc.Step(npc.Tick + 1), "work tick");
                        if (act == "filter_water")
                        {
                            clock = now; changed = true; done = false;
                            if (withVoice) requestSpeech();
                        }
                    }
                }
                break;
        }
    }
    float seedDuration => state.water == 100 ? 2.01f : 1.05f;
    float drive => sm(0, 1.56f, now);
    float defenderX => .475f - .708f * drive;
    float wingX => -3.956f + 1.635f * drive;
}
