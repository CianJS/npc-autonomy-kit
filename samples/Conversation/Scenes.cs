using Npc.Autonomy;
using Npc.Memory;

// NPC가 말할 문장이나 선택지는 없다. 게임이 알고 있는 사실과 플레이어의 예시 입력이다.
internal sealed record Encounter(string Genre, SpeechProfile Profile, string Player, string Situation,
    string Memory, string Feeling, string Question, string? Intent = null)
{
    public SpeechScene Scene => new(Profile, "player", Player, Situation, Intent: Intent);

    public string? Describe(Experience e) => e.Kind == "shared" ? Memory : null;

    public NpcAgent CreateSpeaker()
    {
        var npc = new NpcAgent("actor");
        npc.Remember("shared", new(1, 0, "player", "shared", 35, TargetId: npc.Id), 15,
            new EmotionChange(Feeling, 95, 1));
        return npc;
    }

    public static readonly Encounter[] All =
    {
        new("Inn", new("누리", "다정한 여관 직원", "존댓말"), "사장님",
            "저녁 장사가 끝나고 앞치마에서 귤 향이 난다", "지난 장날 사장님이 내게 귤 향주머니를 선물했다",
            "기쁨", "지난 장날에 내가 뭘 줬는지 기억나?"),
        new("Cafe", new("연우", "붙임성 좋은 바리스타", "친근한 존댓말"), "주방장님",
            "점심 손님이 떠나고 잠시 한가해졌다", "바쁜 점심에 주방장님이 나 대신 계산을 맡아 주셨다",
            "고마움", "아까 내가 계산대에 가길 잘했죠?"),
        new("Life", new("아라", "수줍은 정원사", "친한 친구에게 반말"), "민호",
            "정원에서 봄꽃을 보고 있다", "지난봄 민호가 내게 들꽃을 줬다",
            "반가움", "내가 작년 봄에 준 꽃이 뭐였지?"),
        new("Survival", new("정우", "신중한 길잡이", "짧은 반말"), "서진",
            "산길과 절벽길이 갈리는 곳이다", "서진이 절벽길에 낙석이 잦다고 알려 줬다",
            "걱정", "산길이랑 절벽길 중에 어디로 갈까?", "낙석을 피해 안전한 산길로 이동"),
        new("Rpg", new("가람", "솔직한 여행 동료", "반말"), "대장",
            "둘이서 다리를 건너기 직전이다", "지난번 대장이 나를 두고 혼자 건넜다",
            "서운함", "이번에도 내가 먼저 건널까?", "혼자 남지 않게 같이 건너자고 제안"),
        new("Strategy", new("유진", "침착한 보급관", "정중한 존댓말"), "지휘관님",
            "보급 수레가 성문 앞에 도착했다", "지휘관님이 북문에 식량이 부족하다고 알려 주셨다",
            "긴장", "식량이 부족한 곳이 어디였지?"),
        new("Sports", new("태오", "활기찬 축구 선수", "반말"), "지우",
            "축구 경기 전반전이 끝났다", "지우가 내가 비운 왼쪽 수비 자리를 막아 줬다",
            "고마움", "아까 내가 막은 쪽이 왼쪽이었어, 오른쪽이었어?"),
        new("Rhythm", new("로아", "장난기 많은 드러머", "다정한 반말"), "한별",
            "공연 직전, 둘이 리허설을 마쳤다", "연습 중 한별이 내가 놓친 박자를 잡아 줬다",
            "설렘", "무대에 올라가려니까 떨려. 어떻게 하지?")
    };
}
