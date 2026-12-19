using System;

namespace RealEstateDemo.Core
{
    public class ConstructionSystem
    {
        private readonly GameState state; private readonly CostEngine costs; private readonly EventSystem events;
        public ConstructionSystem(GameState state, CostEngine costs, EventSystem events)
        { this.state = state; this.costs = costs; this.events = events; }

        public bool Start(MapData map, ProjectState p, out string message, bool useLoan = false)
        {
            if (!p.Surveyed) { message = "请先完成地质勘测"; return false; }
            if (p.TeamId < 0) { message = "请选择施工队"; return false; }
            if (!p.MaterialsPurchased) { message = "请先采购现货材料"; return false; }
            if (p.Started) { message = "该项目已开工"; return false; }
            if (p.TeamQuote > 0)
            {
                if (useLoan)
                {
                    state.Debt += p.TeamQuote;
                }
                else
                {
                    if (state.Cash < p.TeamQuote) { message = "现金不足以支付施工队首款，可改用贷款开工"; return false; }
                    state.Cash -= p.TeamQuote;
                }
                p.ConstructionSpent += p.TeamQuote;
            }
            p.Started = true;
            p.Stage = ConstructionStage.SiteGrading;
            var team = map.Entity(p.TeamId); p.Quality = team.Quality;
            p.StartTurn = state.Auction.Year; // 建好的前一年 = 开工后的下一个回合起可预售
            int years = costs.BuildYears(state, map, team, p);
            state.Log($"{team.Name} 在 {state.Lots[p.LotId].Name} 进场，预计 {years} 个回合（{years} 年）建成，建好的前一年（第 {years - 1} 年）可预售，质量基准 {p.Quality:0}，供养年费 ¥{costs.TeamUpkeep(state, team, p):N0}");
            if (state.TutorialEnabled) state.TutorialStep = Math.Max(state.TutorialStep, 2);
            message = "施工开始"; return true;
        }

        // 一个建设阶段 = 一年：形象进度按工期年数均摊推进；停工天数按 30 天/回合折算削减本阶段进度
        public void AdvanceTurn(MapData map, ProjectState p)
        {
            if (p.Progress >= 100) return;
            int years = Math.Max(1, costs.BuildYears(state, map, map.Entity(p.TeamId), p));
            float gain = 100f / years;
            if (p.DelayDays > 0)
            {
                int consumed = Math.Min(p.DelayDays, 30);
                p.DelayDays -= consumed;
                gain *= (30 - consumed) / 30f;
            }
            p.Progress = Math.Min(100, p.Progress + gain);
            ConstructionStage old = p.Stage;
            p.Stage = p.Progress >= 100 ? ConstructionStage.Delivered : p.Progress >= 85 ? ConstructionStage.ToppedOut :
                p.Progress >= 25 ? ConstructionStage.Structure : p.Progress >= 10 ? ConstructionStage.PileFoundation : ConstructionStage.SiteGrading;
            if (old != p.Stage) state.Log($"【{state.Lots[p.LotId].Name}】形象进度进入【{StageName(p.Stage)}】：{p.Progress:0.0}%");
            events.OnProgress(p);
            if (p.Progress >= 100) state.Log($"【{state.Lots[p.LotId].Name}】项目交付！完成剩余销售后收回资金");
        }

        public static string StageName(ConstructionStage stage)
        {
            switch (stage)
            {
                case ConstructionStage.SiteGrading: return "场地平整";
                case ConstructionStage.PileFoundation: return "桩基";
                case ConstructionStage.Structure: return "主体";
                case ConstructionStage.ToppedOut: return "封顶";
                default: return "交付";
            }
        }
    }
}
