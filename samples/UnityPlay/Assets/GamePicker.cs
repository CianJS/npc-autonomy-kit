using UnityEngine;

public partial class Demo
{
    Sheet picker;
    int highlighted;
    Vector3 lastPointer;

    static (string title, string controls, int color) gameInfo(string id) => id switch
    {
        "cafe" => ("카페 경영", "D 토스트     A 냉각 · 수리", 0xffb285),
        "life" => ("생활 시뮬레이션", "A 반납     D 계속 쓰기     Space 부탁", 0xbce690),
        "rhythm" => ("리듬", "Space 두 번으로 시작 · 박자 맞히기", 0xff94cf),
        "rpg" => ("RPG", "A 치료 수락     D 거절     Space 물약", 0xffd683),
        "sports" => ("농구", "D 빈 곳으로 달리기     Space 슛", 0x91c8ff),
        "strategy" => ("전쟁 RTS", "W 북쪽     S 남쪽     Space 포격", 0x72ebc2),
        "survival" => ("생존", "A 불씨 지키기     D 목재 모으기", 0xa9dcea),
        _ => throw new System.ArgumentException(id)
    };

    void buildPicker()
    {
        flatView(0x101626);
        backdrop("Hesper");
        var z = art(-60);
        z.grad(0, 0, 208, 130, 0x140f2a, 0x140f2a, .93f, 0);
        z.grad(0, 270, 208, 90, 0x161029, 0x161029, 0, .98f);
        z.rect(208, 0, 432, 360, 0x101626, .985f);
        z.rect(207, 0, 1, 360, 0xf4ca84, .7f);
        type(104, 36, "NPC Autonomy Kit", 18, 0xfff2d7);
        type(229, 28, "게임 선택", 20, 0xfff8e4, TextAnchor.MiddleLeft);
        type(618, 30, "숫자 키 또는 클릭으로 시작", 12, 0xc0cde1, TextAnchor.MiddleRight);
        z.pill(34, 307, 140, 31, 16, 0x191932, .95f);
        z.circle(52, 323, 4, withVoice ? 0x7ff1c7 : 0x94bfff);
        type(115, 322, withVoice ? "로컬 대화 켜짐" : "기본 행동 모드", 13, 0xfff8e5);
        for (int i = 0; i < games.Length; i++)
        {
            var (title, controls, color) = gameInfo(games[i]);
            int y = 69 + 37 * i;
            z.pill(225, y - 16, 397, 32, 6, 0x1e283d);
            z.pill(232, y - 11, 22, 22, 4, color);
            type(243, y, (i + 1).ToString(), 14, 0x141b2c);
            type(264, y, title, 14, 0xfffafa, TextAnchor.MiddleLeft);
            type(611, y, controls, 12, 0xd7e1f0, TextAnchor.MiddleRight);
        }
        type(424, 327, "Tab 목록    R 다시 시작    " + (withVoice ? "F1 설정    I AI 표시    T 시간    " : "") + "Esc 종료", 12, 0xbcc9e0);
        z.apply();
        picker = art(-50);
        lastPointer = Input.mousePosition;
        highlighted = System.Array.IndexOf(games, "rpg");
        if (highlighted < 0) highlighted = 0;
    }

    int drawPicker()
    {
        var pointer = Input.mousePosition;
        Vector3 pt = cam.ScreenToViewportPoint(pointer);
        float x = pt.x * 640, y = (1 - pt.y) * 360;
        int row = Mathf.RoundToInt((y - 69) / 37);
        if (x >= 225 && x <= 622 && row >= 0 && row < games.Length && Mathf.Abs(y - 69 - row * 37) <= 16)
        {
            if (Input.GetMouseButtonDown(0)) return row;
            if (pointer != lastPointer) highlighted = row;
        }
        lastPointer = pointer;
        if (Input.GetKeyDown(KeyCode.UpArrow)) highlighted = (highlighted + games.Length - 1) % games.Length;
        if (Input.GetKeyDown(KeyCode.DownArrow)) highlighted = (highlighted + 1) % games.Length;
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) return highlighted;
        var z = picker;
        z.begin();
        int accent = gameInfo(games[highlighted]).color, center = 69 + highlighted * 37;
        z.pill(224, center - 17, 399, 34, 7, accent);
        z.pill(226, center - 15, 395, 30, 5, 0x303853);
        z.pill(232, center - 11, 22, 22, 4, accent);
        medic(z, 104, 284, Time.unscaledTime, 1, 0, 0, 0, 0);
        z.apply();
        return -1;
    }
}
