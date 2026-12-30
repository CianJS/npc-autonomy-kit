using Newtonsoft.Json;
using Npc.Autonomy;
using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    Sheet words;
    TextMesh nameTag, bodyLine, continuation, method;
    int cardPhase;
    float lineWidth, lineHeight;
    bool doubleLine, priorTiming, priorIndicator;
    string line1, line2;
    int pen, stock;
    void buildSpeechHud()
    {
        cardPhase = -1;
        words = art(24);
        (stock, pen) = game switch
        {
            "cafe" => (0xfff9df, 0x442334),
            "life" => (0xfff2c9, 0x512b2c),
            "rhythm" => (0xffffff, 0x210f44),
            "rpg" => (0x19162e, 0xfff1cf),
            "sports" => (0xfffefa, 0x111526),
            "strategy" => (0x0d1d2a, 0xedffff),
            "survival" => (0x102333, 0xf0f9ff),
            _ => throw new ArgumentException()
        };
        nameTag = type(0, 0, "", 16, 0xffffff, TextAnchor.MiddleCenter, 26);
        bodyLine = type(0, 0, "", 22, pen, TextAnchor.MiddleCenter, 26);
        continuation = type(0, 0, "", 22, pen, TextAnchor.MiddleCenter, 26);
        method = type(0, 0, "", 15, 0xffe598, TextAnchor.MiddleCenter, 26);
    }
    static float widthOf(TextMesh m, string value, float px)
    {
        m.characterSize = 10f * px / 60; m.text = value;
        return m.GetComponent<MeshRenderer>().localBounds.size.x;
    }
    void utter(string s)
    {
        int max = game == "rhythm" ? 363 : game == "rpg" ? 411 : game == "sports" ? 293 : game == "strategy" ? 342 : 382;
        line1 = s; line2 = "";
        int firstSize = game == "sports" || game == "rhythm" ? 23 : 22;
        int px = firstSize; float w = widthOf(bodyLine, s, px);
        if (w > max)
        {
            int split = -1;
            for (int i = 1; i < s.Length - 1; i++)
                if (s[i] == ' ' && (split < 0 || Abs(i - s.Length * .5f) < Abs(split - s.Length * .5f))) split = i;
            if (split < 1 || Abs(split - s.Length * .5f) > s.Length * .24f) split = s.Length / 2;
            line1 = s.Substring(0, split); line2 = s.Substring(split).TrimStart();
        }
        for (; px >= 9; px--)
        {
            float a = widthOf(bodyLine, line1, px), b = widthOf(continuation, line2, px);
            w = Max(a, b); if (w <= max) break;
        }
        if (w > max) throw new Exception("Line too wide");
        doubleLine = line2.Length > 0;
        lineWidth = Max(w + 32, 94);
        lineHeight = (px + 4) * (doubleLine ? 2 : 1) + 13;
        if (autoplay) Debug.Log($"DIALOGUE_LAYOUT {game} lines={(doubleLine ? 2 : 1)} px={px} width={w:F1}");
    }
    void drawBalloon(float x, float y, float w, float h, float pointer)
    {
        float l = x - w * .5f, r = l + w, t = y - h;
        float tip = Clamp(pointer, l + 16, r - 16);
        switch (game)
        {
            case "life":
                words.rect(l - 3, t + 3, w + 6, h - 2, 0x4b2530); words.rect(l + 2, t - 2, w - 4, h + 8, 0x4b2530);
                words.rect(l, t + 2, w, h, 0xf2ae65); words.rect(l + 3, t, w - 6, h - 1, 0xfbe1a1);
                words.rect(l + 5, t + 3, w - 10, h - 7, stock);
                for (int i = 0; i < 4; i++)
                {
                    words.rect(tip - 11 + i * 3, y + i * 3, 22 - i * 6, 4, 0x4b2530);
                    if (i < 3) words.rect(tip - 8 + i * 3, y - 3 + i * 3, 16 - i * 6, 4, 0xffdb8c);
                }
                break;
            case "strategy":
                plate(words,l-1,t-1,w+2,h+2,stock,mint);
                words.rect(l+4,t+6,3,h-12,mint);
                words.fill(mint,tip-6,y,tip,y+7,tip+6,y);
                break;
            case "rpg":
                int seam = 0xfcd88c;
                words.pill(l - 3, t - 3, w + 6, h + 6, 6, 0x161427, .94f);
                words.pill(l - 1, t - 1, w + 2, h + 2, 4, seam);
                words.pill(l, t, w, h, 4, stock);
                foreach (float xx in new[] { l, r })
                {
                    words.jewel(xx, y - h / 2, 6, 0x241831); words.jewel(xx, y - h / 2, 4, seam);
                }
                words.fill(seam, tip - 7, y + 1, tip, y + 10, tip + 7, y + 1);
                break;
            case "rhythm":
            case "sports":
                bool beat = game == "rhythm";
                int edge = beat ? 0x291241 : 0x111526;
                words.fill(edge, l + 4, t - 3, r + 12, t - 3, r - 1, y + 5, l - 11, y + 5);
                words.fill(beat ? 0xf93199 : 0xff894f, l + 8, t, r + 10, t, r - 1, y + 2, l - 7, y + 2);
                words.fill(edge, tip - 16, y - 2, tip + 4, y + 16, tip + 8, y - 2);
                words.fill(stock, l + 6, t, r + 7, t, r - 5, y - 1, l - 7, y - 1);
                words.fill(stock, tip - 13, y - 3, tip + 1, y + 10, tip + 5, y - 3);
                break;
            case "survival":
                words.pill(l - 1, t - 1, w + 2, h + 2, 3, 0xb0deea, .8f);
                words.pill(l, t, w, h, 3, stock);
                words.fill(stock, tip - 7, y - 1, tip, y + 8, tip + 7, y - 1);
                break;
            default:
                words.pill(l - 2, t - 2, w + 4, h + 6, 17, pen);
                words.fill(pen, tip - 15, y - 1, tip, y + 14, tip + 11, y - 2);
                words.pill(l, t, w, h, 16, stock);
                words.fill(stock, tip - 13, y - 4, tip, y + 10, tip + 10, y - 4);
                break;
        }
    }
    void updateSpeechHud(DialogueDisplayState display)
    {
        bool waiting = display.Indicator == ModelIndicator.Generating;
        int phase = reply != null ? 2 : waiting ? 1 : 3;
        bool say = phase == 2, indicator = display.Indicator != ModelIndicator.Hidden;
        bool responseTime = display.ResponseMilliseconds.HasValue;
        bool redraw = phase != cardPhase || priorTiming != responseTime || priorIndicator != indicator;
        if (redraw)
        {
            cardPhase = phase; priorTiming = responseTime; priorIndicator = indicator;
            if (say) utter(reply);
            else { line1 = line2 = ""; doubleLine = false; }
            show(bodyLine.transform, say); show(continuation.transform, say && doubleLine);
            show(nameTag.transform, phase != 3); show(method.transform, indicator || responseTime);
            show(words.root, phase != 3);
            write(nameTag, story.name);
            string value = display.ResponseMilliseconds is long ms ? timing.FormatTime(ms) : "";
            write(method, indicator ? (responseTime ? "Local AI   " + value : "Local AI") : value);
            if (autoplay) Debug.Log("HUD " + JsonConvert.SerializeObject(new { game, frame = step, phase, header = nameTag.text, first = line1, second = line2, method = indicator || responseTime ? method.text : null, indicator = display.Indicator.ToString(), ms = display.ResponseMilliseconds, px = bodyLine.characterSize * 6 }));
        }
        if (phase == 3) return;
        V anchor = speaker;
        T target = actorFace;
        if (target)
        {
            V point = screen(target.position);
            anchor = v(320 + point.x, 180 - point.y - (game == "cafe" ? 42 : 37));
        }
        float centerX = anchor.x, edge = anchor.y - 4;
        float labelW = Max(45, nameTag.GetComponent<MeshRenderer>().localBounds.size.x + 18);
        float aiWidth = indicator ? (responseTime ? 149 : 94) : responseTime ? 74 : 0;
        float w = labelW + aiWidth;
        float tagX = Clamp(centerX, w / 2 + 10, 630 - w / 2), tagY = Max(23, edge - 13);
        float msgX = Clamp(centerX, lineWidth * .5f + 17, 623 - lineWidth * .5f);
        if (game == "sports" && say) msgX = 17 + lineWidth * .5f;
        if (game == "strategy")
        {
            tagX = 95 + w * .5f;
            msgX = 95 + lineWidth * .5f;
        }
        float msgY = tagY - 25;
        if (say && msgY - lineHeight < 7) { tagY += 7 + lineHeight - msgY; msgY = tagY - 25; }
        if (autoplay && game == "sports" && ballInFlight)
        {
            float clearance(float x, float y, float rx, float ry)
            {
                float dx = Max(0, Abs(shotCenter.x - x) - rx), dy = Max(0, Abs(shotCenter.y - y) - ry);
                return Sqrt(dx * dx + dy * dy) - 14;
            }
            float gap = clearance(tagX, tagY, w / 2 + 2, 14);
            if (say) gap = Min(gap, clearance(msgX, msgY - lineHeight / 2, lineWidth / 2 + 13, lineHeight / 2 + 6));
            if (waiting) gap = Min(gap, clearance(tagX, tagY - 37, 32, 17));
            Debug.Log($"PASS_LANE frame={step} px={gap:F2}");
        }
        if (autoplay && redraw) Debug.Log("ANCHOR " + JsonConvert.SerializeObject(new { game, frame = step, phase, centerX, edge, tagX, tagY, msgX, msgY, lineWidth, lineHeight }));
        if (!redraw && !waiting)
        {
            words.root.localPosition = xyDelta(tagX, tagY);
            placeNames(tagX, tagY, labelW, w);
            placeMessage(msgX, msgY);
            if (Abs(msgX - tagX - bubbleOffset) < .25f) return;
        }
        originX = tagX; originY = tagY; bubbleOffset = msgX - tagX;
        var z = words; z.root.localPosition = V.zero; z.begin();
        if (say)
        {
            drawBalloon(msgX, msgY, lineWidth, lineHeight, tagX);
            placeMessage(msgX, msgY);
        }
        float lx = tagX - w * .5f;
        int badge = game == "life" ? 0x462731 : game == "cafe" ? 0x4b2b30 : 0x131525;
        float rim = game == "life" ? 1 : game == "cafe" ? 11 : 4;
        z.pill(lx - 1, tagY - 13, w + 2, 26, rim + 1, indicator ? 0xffce5a : 0xfef5ce);
        z.pill(lx, tagY - 12, w, 24, rim, badge);
        if (indicator || responseTime) z.rect(lx + labelW, tagY - 8, 1, 16, 0xe5c692, .5f);
        if (indicator)
        {
            float sx = lx + labelW + 16;
            if (waiting)
            {
                for (int i = 0; i < 10; i++)
                {
                    float th = (i - 2.5f) * PI2 / 10 + now * 7.85f;
                    z.line(sx + 4 * Cos(th), tagY + 4 * Sin(th), sx + 10 * Cos(th), tagY + 10 * Sin(th), 2.9f, 0xffde52, .17f + i * .09f);
                }
                z.circle(sx, tagY, 2, 0xfffff4);
                float fy = tagY - 37 - 2 * Sin(now * 5);
                z.pill(tagX - 31, fy - 14, 62, 28, 13, badge);
                for (int j = -1; j <= 1; j++) z.circle(tagX + j * 14, fy - 5 * Max(0, Sin(12 * now - j * 1.66f)), 3.8f, 0xffefaa);
            }
            else
            {
                z.circle(sx, tagY, 8, 0xffd46a);
                z.line(sx - 4, tagY, sx - 1, tagY + 3, 2.4f, badge); z.line(sx - 2, tagY + 3.5f, sx + 4, tagY - 3, 2.5f, badge);
            }
        }
        placeNames(tagX, tagY, labelW, w);
        z.apply();
    }
    float originX, originY, bubbleOffset;
    V xyDelta(float x, float y) => v(x - originX, originY - y);
    void placeMessage(float x, float y)
    {
        float dy = doubleLine ? (lineHeight - 13) * .25f : 0;
        at(bodyLine, x, y - lineHeight / 2 - dy - 1);
        at(continuation, x, y - lineHeight / 2 + dy - 1);
    }
    void placeNames(float x, float y, float left, float width)
    {
        at(nameTag, x - (width - left) * .5f, y - 1);
        at(method, x + left * .5f + (priorIndicator ? 12 : 0), y - 1);
    }
}
