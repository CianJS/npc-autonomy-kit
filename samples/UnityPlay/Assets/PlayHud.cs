using UnityEngine;
using static UnityEngine.Mathf;

public partial class Demo
{
    TextMesh help, callout;
    Sheet hints;
    void buildPlayHud()
    {
        hints = art(16);
        help = type(0, 0, "", 16, 0xffffff, TextAnchor.MiddleCenter, 18);
        callout = type(0, 0, "", 17, 0xffffff, TextAnchor.MiddleCenter, 18);
    }
    void drawPlayHud()
    {
        if (game == "strategy")
        {
            drawBattleOrders();
            return;
        }
        var r = state;
        var z = hints;
        z.begin();
        string message = "";
        float x = 320, y = 325, level = -1;
        int bg = 0x182638, glow = 0x85e7fd;
        bool gauge = false;
        switch (game)
        {
            case "cafe":
                bg = 0x482434; glow = r.heat > 81 ? 0xff7564 : 0xffd56c;
                x = 327;
                level = r.broken ? r.rep / 3f : Min(1, r.heat / 100);
                message = r.broken ? $"A  수리   {r.rep} / 3" : r.resume >= 0 ? $"커피  {r.coffee} / 2   ·   토스트  {r.bread}" :
                    changed ? "수리 완료" : r.coffee == 2 ? "주문 완료" : $"A 냉각    D 토스트  {r.bread}/2";
                break;
            case "life":
                bg = 0x552f37; glow = 0xffef9b;
                x = 314; y = 326;
                message = r.seeds > 0 ? "씨앗  +1" : r.tool == 0 ? "빌린 삽   A 반납   D 계속 쓰기" :
                    r.asked < 0 ? (r.tool > 0 ? "반납 완료   SPACE 부탁" : "미반납   SPACE 부탁") : !done ? $"신뢰   {r.trust:+0;-0;0}" : r.tool < 0 ? "A  삽 돌려주기" : "다시 심기";
                break;
            case "rhythm":
                x = 429; y = 265; bg = 0x290d42; glow = 0x50fbff;
                message = done ? $"{r.hit} / 8   최고 {r.best}" : changed ? "SPACE  연주" :
                    r.lead < 0 ? "SPACE  두 박자" : "SPACE  한 번 더";
                if (!changed && r.lead >= 0) level = Clamp01((now - r.lead) / beat);
                break;
            case "rpg":
                bg = 0x241531; glow = 0xffcc70; x = 328;
                message = !changed ? "A 치료 수락   D 거절" : r.potions > 0 ? "SPACE  물약 사용" : r.used > 0 ? "회복   +18" : act == "treat" ? (done ? "완치" : "치유 중") : "소지 물약  0";
                break;
            case "sports":
                x = 502; y = 281; bg = 0x06122d; glow = 0x64fbfe;
                message = now >= 19 && r.shot < 0 ? "공격 시간 종료" : !changed ? r.cut < .9f ? "D  빈 곳으로" : "9  OPEN" :
                    r.owner == 9 ? "SPACE  슛" : r.shotFinished ? (r.points == 14 ? "+ 2  PTS" : "MISS") : r.shot >= 0 ? "SHOOT" : "9  CUT";
                gauge = r.owner == 9 && now < 19;
                break;
            case "survival":
                x = 320; y = 325; bg = 0x0a2538; glow = r.fire > 25 ? 0xffba6b : 0xff675d;
                level = r.fire / 100;
                message = r.wood >= 5 ? "쉼터 완성" : $"A 불씨   D 목재  {r.wood}/5";
                break;
        }
        write(help, message); at(help, x, y);
        bool tapped = now - lastButton < .22f;
        help.color = col(tapped ? bg : 0xffffff);
        float width = Max(123, help.GetComponent<MeshRenderer>().localBounds.size.x + 30);
        float left = x - width * .5f;
        z.pill(left - 1, y - 15, width + 2, 31, game == "cafe" ? 14 : 5, glow, .93f);
        z.pill(left, y - 14, width, 29, game == "cafe" ? 14 : 5, tapped ? glow : bg, .98f);
        if (level >= 0)
        {
            z.pill(left + 10, y + 11, width - 20, 4, 2, bg);
            if (level > .005f) z.pill(left + 10, y + 11, Max(3, (width - 20) * level), 4, 1, glow);
        }
        if (gauge)
        {
            z.pill(x - 62, y - 27, 124, 9, 3, 0x030c1b);
            z.rect(x - 19, y - 26, 38, 7, 0x62e9af);
            z.rect(x - 62 + 120 * aim, y - 29, 4, 13, 0xffffff);
        }
        bool signal = withVoice && ticketForSpeech != 0 && !done && turnTimer.Elapsed.TotalSeconds < 1.62;
        show(callout.transform, signal);
        if (signal)
        {
            float sy = settingsOpen ? 213 : game == "rhythm" ? 223 : game == "sports" ? 231 : 274;
            string words = story.other + "   " + story.input;
            write(callout, words);
            callout.characterSize = 18 / 6f;
            float w = callout.GetComponent<MeshRenderer>().localBounds.size.x;
            if (w > 580) { callout.characterSize *= 580 / w; w = 580; }
            const float center = 320;
            at(callout, center, sy);
            z.pill(center - 14 - w / 2, sy - 15, w + 28, 30, 5, bg, .965f);
            z.rect(center - 12 - w / 2, sy - 10, 3, 20, glow);
        }
        z.apply();
    }
}
