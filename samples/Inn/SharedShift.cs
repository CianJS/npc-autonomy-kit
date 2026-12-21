// 여관 홀 공동 근무 예제. NpcAgent 공개 API만 쓰는 C# 9 / .NET Standard 2.1 단일 소스다.
//
// 게임 루프에서의 사용 예:
//   var duties = SharedShift.Duties(npc, partner, "table:2", world.Waiting, world.BowlsDirty);
//   var step = npc.Pursue(duties, job => world.StillNeeded(job));
//   if (step.Step == PursuitStep.Started) token = npc.CurrentToken;
//   ... 게임이 이동·서빙을 처리한 뒤 ...
//   if (SharedShift.Finish(npc, token, job => world.StillNeeded(job), partner,
//           shared: world.PartnerServed(partner), eventId: world.NextEventId(npc.Id)))
//       world.ApplyCompletedAction(token);   // 완료한 행동에 맞는 효과를 한 번만 적용한다.
//   world.Log(SharedShift.Why(step.Plan, partner));
#nullable enable
using System;
using Npc.Autonomy;
using Npc.Decision;
using Npc.Execution;

namespace Inn
{
    /// <summary>
    /// 손님이 기다리는 홀에서 직원 한 명이 고르는 일: 먼저 서빙하기, 함께 근무하는 동료에게 도움 요청,
    /// 홀을 동료에게 맡기고 테이블 정리하기. 그 동료와 근무하며 서빙을 혼자 떠맡은 경험은 도움 요청 쪽으로,
    /// 서빙을 실제로 나눈 경험은 다시 먼저 일하는 쪽으로 기운다. 경험은 상대별로 쌓이고 시간이 지나면 약해진다.
    /// 도움을 요청하거나 정리한 뒤에도 서빙은 남아 있으므로, 분담 결과는 서빙을 완료할 때만 남긴다.
    /// </summary>
    public static class SharedShift
    {
        public const string Serve = "serve";
        public const string Tidy = "tidy";

        /// <summary>Preferences 키. 양수면 먼저 맡는 성향이다.</summary>
        public const string Initiative = "initiative";

        /// <summary>Preferences 키. 양수면 홀을 맡기고 정리를 제안하는 신중한 성향이다.</summary>
        public const string Caution = "caution";

        /// <summary>근무 한 번의 분담 결과가 다음 판단에 주는 보정. 시간이 지나면 줄어든다.</summary>
        public const int Weight = 8;

        public static string AskFor(string partner) => "ask:" + partner;

        /// <summary>상대별 분담 경험 키. 다른 동료와의 경험과 섞이지 않는다.</summary>
        public static string LoadWith(string partner) => "load:" + partner;

        /// <summary>
        /// 보조 행동(도움 요청·정리)의 재선택 간격. 보조 행동 길이(1틱)에 1틱을 더해, 다른 보조 행동을 한 번 하는 동안
        /// 같은 보조 행동이 다시 열리지 않게 한다. 둘 다 서빙보다 점수가 높아도 두 번째 뒤에는 서빙 차례가 온다.
        /// </summary>
        public const long SupportGap = 2;

        /// <summary>
        /// 현재 홀 상황의 후보. 게임은 대기 손님 수와 그릇이 남았는지만 주고 정답 행동은 고르지 않는다.
        /// 기본 점수에서는 먼저 서빙하기가 앞서고, 정리는 성향이, 도움 요청은 그 동료와의 경험이 끌어올린다.
        /// bowlsDirty가 false면 정리할 것이 없으므로 정리 후보를 막는다.
        /// </summary>
        public static Opportunity[] Duties(NpcAgent npc, string partner, string table, int waiting,
            bool bowlsDirty = true)
        {
            if (npc == null) throw new ArgumentNullException(nameof(npc));
            int rush = waiting * 5;
            var support = new ActionPolicy(Duration: 1, Cooldown: SupportGap);
            return new[]
            {
                new Opportunity(Serve, table, new Goal("hall", 10),
                    _ => waiting > 0 ? Evaluation.Allow(40 + rush, "guests waiting") : Evaluation.Block("hall empty"),
                    new ActionPolicy(Duration: 1), PreferenceKey: Initiative),
                new Opportunity(AskFor(partner), partner, new Goal("hall", 10),
                    _ => waiting == 0 ? Evaluation.Block("hall empty")
                        : npc.Trust.Get(partner) < 40 ? Evaluation.Block("no trust")
                        : Evaluation.Allow(30 + rush, "short-handed"),
                    support, ExperienceKey: LoadWith(partner)),
                new Opportunity(Tidy, "bowls", new Goal("tidy", 0),
                    _ => bowlsDirty ? Evaluation.Allow(45, "clear tables") : Evaluation.Block("already clear"),
                    support, PreferenceKey: Caution)
            };
        }

        /// <summary>
        /// 일을 완료하고, 실제 서빙이 완료된 경우에만 이 동료와의 분담 결과를 배운다. 도움 요청이나 정리만 끝난 경우는
        /// 과중·협력 어느 쪽으로도 배우지 않는다. shared는 이번 서빙을 동료가 실제로 나눠 맡았는지다.
        /// eventId는 게임이 이 NPC에게 주는 증가 순번이다. 서빙을 학습할 수 없는 eventId·lifetime·partner는
        /// 토큰을 소비하기 전에 예외로 거부한다. 중복·낡은 콜백은 false다. false면 게임은 완료 효과를 반영하지 않는다.
        /// </summary>
        public static bool Finish(NpcAgent npc, Guid token, Func<Activity, bool> valid, string partner,
            bool shared, long eventId, long lifetime = 40)
        {
            if (npc == null) throw new ArgumentNullException(nameof(npc));
            var job = npc.Execution.Current;
            if (job == null || token == Guid.Empty || token != npc.CurrentToken) return false;
            bool serving = job.ActionId == Serve;
            if (serving)
            {
                if (string.IsNullOrWhiteSpace(partner)) throw new ArgumentException("Missing partner.", nameof(partner));
                if (eventId <= npc.Journal.LastId) throw new ArgumentOutOfRangeException(nameof(eventId));
                if (lifetime <= 0) throw new ArgumentOutOfRangeException(nameof(lifetime));
            }
            if (!npc.TryComplete(token, valid)) return false;
            if (serving) npc.Learn(eventId, LoadWith(partner), shared ? -Weight : Weight, lifetime);
            return true;
        }

        /// <summary>대화나 디버그 표시용 판단 근거: 고른 일, 이유, 이 동료와의 경험 보정과 근거 사건 번호.</summary>
        public static string Why(Plan? plan, string partner)
        {
            if (plan == null) return "no decision";
            int learned = 0;
            string ids = "";
            if (plan.Scores.TryGetValue(AskFor(partner), out var ask) && ask != null)
            {
                learned = ask.Learned;
                if (ask.ExperienceIds != null) ids = string.Join(",", ask.ExperienceIds);
            }
            return (plan.Selected?.Id ?? "none") + " (" + plan.Decision.Reason + "); load with " + partner + ": "
                + learned + " [" + ids + "]";
        }
    }
}
