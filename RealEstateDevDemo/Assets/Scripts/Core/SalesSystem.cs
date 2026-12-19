using System;

namespace RealEstateDemo.Core
{
    // 按项目销售：每个项目有自己的开盘时机、售价、销售窗口和去化进度
    public class SalesSystem
    {
        private readonly GameState state; private readonly MapData map; private readonly CostEngine costs;
        public SalesSystem(GameState state, MapData map, CostEngine costs)
        { this.state = state; this.map = map; this.costs = costs; }

        public string LotName(ProjectState p) { return state.Lots[p.LotId].Name; }

        // 预售开放：建好的前一年 = 开工后的下一个回合（如第 1 回合开工，第 2 个回合起可预售）
        public bool CanPresale(ProjectState p)
        {
            return p.LotId >= 0 && p.StartTurn >= 0 && state.Auction.Year >= p.StartTurn + 1;
        }

        public bool Open(ProjectState p, SalesMode mode, int unitPrice, out string message)
        {
            if (state.Phase != GamePhase.Construction && state.Phase != GamePhase.Sales) { message = "当前不在建设/售卖阶段"; return false; }
            if (p.SalesOpen) { message = $"【{LotName(p)}】已经开盘"; return false; }
            if (unitPrice <= 0) { message = "售价必须大于零"; return false; }
            if (!CanPresale(p))
            {
                message = p.StartTurn >= 0
                    ? $"【{LotName(p)}】建好的前一年（第 {p.StartTurn + 1} 个回合）才能申请预售，当前第 {state.Auction.Year} 回合"
                    : $"【{LotName(p)}】项目尚未开工";
                return false;
            }
            p.SalesOpen = true; p.SalesMode = mode; p.UnitPrice = unitPrice;
            state.Phase = GamePhase.Sales;
            int window = SaleWindowTurns(p);
            state.Log($"【{LotName(p)}】{(mode == SalesMode.Batch ? "分批" : "一次性")}开盘，单价 ¥{unitPrice:N0}，共 {p.UnitsTotal} 套，按当前评分预计 {window} 个回合售罄");
            if (state.TutorialEnabled) state.TutorialStep = Math.Max(state.TutorialStep, 3);
            message = $"【{LotName(p)}】预售许可通过，已开盘"; return true;
        }

        // 实际可售套数：评分低于阈值最多只能卖出 SalePoorRatio（默认 70%）
        public int SellableCap(ProjectState p)
        {
            if (p.Design.Score() >= costs.Config.SaleSlowScore) return p.UnitsTotal;
            return (int)(p.UnitsTotal * costs.Config.SalePoorRatio);
        }

        // 销售窗口（回合数，含开盘当回合与交付当回合）：评分越高窗口越短，
        // 最快交付当回合售罄（2 个回合：预售 + 交付），最慢多卖 3 个回合；低价快销/一次性开盘再各快 1 回合，高价则慢 1 回合
        public int SaleWindowTurns(ProjectState p)
        {
            var c = costs.Config;
            int score = p.Design.Score();
            int extra = score >= c.SaleFastScore ? 0 : score >= c.SaleMidScore ? 1 : score >= c.SaleSlowScore ? 2 : 3;
            int recommended = costs.RecommendedUnitPrice(state, p);
            if (recommended > 0)
            {
                if (p.UnitPrice <= recommended * 0.9f) extra = Math.Max(0, extra - 1);
                else if (p.UnitPrice > recommended * 1.05f) extra = Math.Min(3, extra + 1);
            }
            if (p.SalesMode == SalesMode.OneShot) extra = Math.Max(0, extra - 1);
            return 2 + extra;
        }

        // 每个销售回合按剩余窗口均摊去化；窗口结束后低于阈值的盘停在 70% 不再成交
        public void AdvanceTurn(ProjectState p)
        {
            if (!p.SalesOpen || p.TeamId < 0) return;
            int cap = SellableCap(p);
            if (p.UnitsSold >= cap) return;
            p.SaleTurn++;
            int window = SaleWindowTurns(p);
            if (p.SaleTurn > window) return;
            int remainingTurns = window - p.SaleTurn + 1;
            int count = Math.Min(cap - p.UnitsSold, (int)Math.Ceiling((cap - p.UnitsSold) / (double)remainingTurns));
            int price = p.SalesMode == SalesMode.OneShot ? (int)(p.UnitPrice * 0.97f) : p.UnitPrice;
            Sell(p, count, price);
            if (p.UnitsSold >= cap)
                state.Log(p.UnitsSold >= p.UnitsTotal
                    ? $"【{LotName(p)}】全部房源售罄！"
                    : $"【{LotName(p)}】评分低于 {costs.Config.SaleSlowScore}，仅能去化 {cap}/{p.UnitsTotal}（{(int)(costs.Config.SalePoorRatio * 100)}% 上限）");
        }

        private void Sell(ProjectState p, int count, int price)
        {
            int income = count * price;
            p.UnitsSold += count; p.SalesRevenue += income;
            // 回款到账优先冲抵贷款本金，剩余部分才计入现金
            int repay = Math.Min(state.Debt, income);
            state.Debt -= repay; state.Cash += income - repay;
            state.Log(repay > 0
                ? $"【{LotName(p)}】销售回款 {count} 套，到账 ¥{income:N0}，其中 ¥{repay:N0} 自动归还贷款，累计去化 {p.UnitsSold}/{p.UnitsTotal}"
                : $"【{LotName(p)}】销售回款 {count} 套，到账 ¥{income:N0}，累计去化 {p.UnitsSold}/{p.UnitsTotal}");
        }
    }
}
