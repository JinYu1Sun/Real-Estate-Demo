using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    // 年度竞标系统：预选 6 块地 → 各公司选地（AI 意向公开）→ 逐块竞标
    // 竞标规则：所有公司出底价；回合内价格越高越后出；玩家用手牌加价
    // （200万×1、100万×2、50万×4、10万×4、5万×4、等待×1）；8 个回合后
    // 或其他公司全部退出，最后出价的公司以当前价成交。
    public class AuctionSystem
    {
        private readonly GameState state; private readonly GameConfig config;
        // 一年竞标全部结束后由 GameCore 接管（选择开发地块 / 进入下一年 / 结算）
        public Func<string> OnYearEnd;

        public AuctionSystem(GameState state, GameConfig config) { this.state = state; this.config = config; }

        public PlotAuctionState Current { get { return state.Auction.Current; } }
        public GameConfig Config { get { return config; } }

        // ---------- 年度选地 ----------
        public void StartYear()
        {
            var a = state.Auction = new AuctionState { Active = true, Year = state.Auction.Year + 1 };
            var pool = state.Lots.FindAll(l => !l.IsOwned);
            // 洗牌后取前 6 块作为本年竞标地块
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = GameRandom.Range(state, 0, i + 1); var tmp = pool[i]; pool[i] = pool[j]; pool[j] = tmp;
            }
            for (int i = 0; i < Math.Min(config.YearLotCount, pool.Count); i++) a.OfferedLotIds.Add(pool[i].Id);
            foreach (var c in state.Companies)
            {
                c.YearPurse = config.YearAuctionBudget;
                c.Interested.Clear();
                if (!c.IsPlayer) { c.Cash += config.YearAuctionBudget / 2; c.NetWorth = c.Cash; }
            }
            AIPickLots();
            state.Phase = GamePhase.YearSelect;
            state.Log($"第 {a.Year} 回合竞标开始：预选 {a.OfferedLotIds.Count} 块地，各公司本回合竞拍资金 ¥{config.YearAuctionBudget:N0}");
        }

        // AI 按地块价值与公司风格选最多 3 块（对玩家公开）
        private void AIPickLots()
        {
            foreach (var ai in state.Companies)
            {
                if (ai.IsPlayer) continue;
                var scored = new List<Tuple<float, int>>();
                foreach (int lotId in state.Auction.OfferedLotIds)
                {
                    var lot = state.Lots[lotId];
                    if (lot.BasePrice > ai.Cash + ai.YearPurse) continue;
                    float factor = ai.Personality == AIPersonality.Aggressive ? 1.25f :
                        ai.Personality == AIPersonality.Trap ? 0.95f : 1.05f;
                    scored.Add(Tuple.Create(lot.Value * factor * (0.9f + GameRandom.Float(state) * 0.2f), lotId));
                }
                scored.Sort((x, y) => y.Item1.CompareTo(x.Item1));
                for (int i = 0; i < Math.Min(config.MaxPicksPerYear, scored.Count); i++) ai.Interested.Add(scored[i].Item2);
            }
        }

        // 玩家切换选地（只能选本年预选的、最多 3 块）
        public bool TogglePick(int lotId, out string message)
        {
            var a = state.Auction;
            if (state.Phase != GamePhase.YearSelect || !a.Active) { message = "当前不在选地阶段"; return false; }
            if (!a.OfferedLotIds.Contains(lotId)) { message = "该地块不在本年预选名单"; return false; }
            if (a.PlayerPicks.Contains(lotId))
            {
                a.PlayerPicks.Remove(lotId);
                var player = state.Player(); if (player != null) player.Interested.Remove(lotId);
                message = "已取消该地块"; return true;
            }
            if (a.PlayerPicks.Count >= config.MaxPicksPerYear) { message = $"每年最多选择 {config.MaxPicksPerYear} 块地"; return false; }
            a.PlayerPicks.Add(lotId);
            var p = state.Player(); if (p != null && !p.Interested.Contains(lotId)) p.Interested.Add(lotId);
            var lot = state.Lots[lotId];
            message = $"已选择 {lot.Name}，竞争对手：{RivalsOn(lotId)}";
            return true;
        }

        public string RivalsOn(int lotId)
        {
            var names = new List<string>();
            foreach (var c in state.Companies)
                if (!c.IsPlayer && c.Interested.Contains(lotId)) names.Add(c.Name);
            return names.Count == 0 ? "无 AI 竞争" : string.Join("、", names);
        }

        // ---------- 开标 ----------
        public bool StartAuctions(out string message)
        {
            var a = state.Auction;
            if (state.Phase != GamePhase.YearSelect || !a.Active) { message = "当前不能开标"; return false; }
            state.Phase = GamePhase.Auction;
            a.CurrentIndex = 0;
            state.Log($"开标：你参与了 {a.PlayerPicks.Count} 块地的竞标");
            message = OpenNext();
            return true;
        }

        // 打开下一块有竞争的标，AI 连续行动直到轮到玩家或全部结束
        private string OpenNext()
        {
            var a = state.Auction;
            while (a.CurrentIndex < a.OfferedLotIds.Count)
            {
                int lotId = a.OfferedLotIds[a.CurrentIndex++];
                var bidders = state.Companies.FindAll(c => c.Interested.Contains(lotId));
                var lot = state.Lots[lotId];
                if (bidders.Count == 0) continue;
                if (bidders.Count == 1)
                {
                    Award(lot, bidders[0], lot.BasePrice, "唯一意向");
                    continue;
                }
                var pa = new PlotAuctionState { LotId = lotId, BasePrice = lot.BasePrice, CurrentBid = lot.BasePrice,
                    MaxRounds = config.AuctionMaxRounds, Round = 1, TurnIndex = 0, LeaderId = -1 };
                foreach (var c in bidders)
                    pa.Bidders.Add(new BidderState { CompanyId = c.Id, LastBid = lot.BasePrice, OrderSeed = GameRandom.Range(state, 0, 10000) });
                pa.OrderIds = TurnOrder(pa).ConvertAll(b => b.CompanyId);
                a.Current = pa;
                state.Log($"{lot.Name} 开标：{bidders.Count} 家公司竞争，底价 ¥{lot.BasePrice:N0}");
                return RunAuctionLoop();
            }
            return FinishYear();
        }

        // 行动顺序：按最新出价升序，价格越高越后出；并列按随机种子稳定排序
        private List<BidderState> TurnOrder(PlotAuctionState pa)
        {
            var order = new List<BidderState>(pa.Bidders);
            order.Sort((x, y) =>
            {
                int cmp = x.LastBid.CompareTo(y.LastBid);
                return cmp != 0 ? cmp : x.OrderSeed.CompareTo(y.OrderSeed);
            });
            return order;
        }

        private BidderState ActorAt(PlotAuctionState pa)
        {
            if (pa.TurnIndex >= pa.OrderIds.Count) return null;
            return pa.Bidders.Find(b => b.CompanyId == pa.OrderIds[pa.TurnIndex]);
        }

        // 把 TurnIndex 推进到下一个可行动者（活跃且非领先者），跨回合时按最新价格重排
        private bool AdvanceToNextActor()
        {
            var pa = state.Auction.Current;
            while (true)
            {
                if (pa.TurnIndex >= pa.OrderIds.Count)
                {
                    pa.Round++;
                    if (pa.Round > pa.MaxRounds) return false; // 8 回合到限
                    pa.OrderIds = TurnOrder(pa).ConvertAll(b => b.CompanyId);
                    pa.TurnIndex = 0;
                }
                var bidder = ActorAt(pa);
                if (bidder == null || !bidder.Active || pa.LeaderId == bidder.CompanyId) { pa.TurnIndex++; continue; }
                return true;
            }
        }

        // 竞标主循环：AI 自动行动，轮到玩家时返回提示
        private string RunAuctionLoop()
        {
            var a = state.Auction; var pa = a.Current;
            while (true)
            {
                if (CheckSoleLeader() || pa.Round > pa.MaxRounds) return EndCurrent();
                var bidder = ActorAt(pa);
                if (bidder == null || !bidder.Active || pa.LeaderId == bidder.CompanyId)
                { if (!AdvanceToNextActor()) return EndCurrent(); continue; }
                if (bidder.CompanyId == 0)
                {
                    a.WaitingPlayer = true;
                    return $"{state.Lots[pa.LotId].Name} 当前价 ¥{pa.CurrentBid:N0}，第 {pa.Round}/{pa.MaxRounds} 回合，轮到你了";
                }
                AIAct(pa, bidder);
                if (!AdvanceToNextActor()) return EndCurrent();
            }
        }

        // ---------- 玩家行动 ----------
        public bool PlayCard(BidCard card, out string message)
        {
            var a = state.Auction; var pa = a.Current;
            if (state.Phase != GamePhase.Auction || pa == null || !a.WaitingPlayer)
            { message = "当前不能出价"; return false; }
            if (card == BidCard.Wait) return Wait(out message);
            if (pa.PlayerHand.Count(card) <= 0) { message = "这张加价牌已经用完"; return false; }
            if (pa.LeaderId == 0) { message = "你暂时领先，等待其他公司出价或回合结束"; return false; }
            int bid = pa.CurrentBid + (int)card;
            if (!CanAfford(state.Player(), bid))
            { message = $"出价超过本年剩余竞拍额度（¥{state.Player().YearPurse:N0}）{(state.Auction.UseLoan ? "" : "或现金")}"; return false; }
            pa.PlayerHand.Spend(card);
            pa.CurrentBid = bid; pa.LeaderId = 0;
            var me = pa.Bidders.Find(b => b.CompanyId == 0); if (me != null) me.LastBid = bid;
            a.WaitingPlayer = false;
            state.Log($"你加价 {(int)card / 10000} 万，报价 ¥{bid:N0}");
            message = RunAuctionLoop();
            return true;
        }

        public bool Wait(out string message)
        {
            var a = state.Auction; var pa = a.Current;
            if (state.Phase != GamePhase.Auction || pa == null || !a.WaitingPlayer)
            { message = "当前不能等待"; return false; }
            if (pa.LeaderId == 0) { message = "你暂时领先，无需等待"; return false; }
            if (pa.PlayerHand.Wait <= 0) { message = "等待牌已经用完"; return false; }
            pa.PlayerHand.Spend(BidCard.Wait);
            a.WaitingPlayer = false;
            state.Log("你打出等待牌，本轮观望");
            message = RunAuctionLoop();
            return true;
        }

        public bool Exit(out string message)
        {
            var a = state.Auction; var pa = a.Current;
            if (state.Phase != GamePhase.Auction || pa == null || !a.WaitingPlayer)
            { message = "当前不能退出"; return false; }
            if (pa.LeaderId == 0) { message = "你是当前领先者，不能退出"; return false; }
            var me = pa.Bidders.Find(b => b.CompanyId == 0);
            if (me != null) me.Active = false;
            a.WaitingPlayer = false;
            state.Log("你退出本地块竞标");
            if (CheckSoleLeader()) { message = EndCurrent(); return true; }
            if (!AdvanceToNextActor()) { message = EndCurrent(); return true; }
            message = RunAuctionLoop();
            return true;
        }

        // ---------- AI ----------
        private void AIAct(PlotAuctionState pa, BidderState bidder)
        {
            var ai = state.Companies.Find(c => c.Id == bidder.CompanyId);
            var lot = state.Lots[pa.LotId];
            int capacity = Math.Min(ai.YearPurse, ai.Cash);
            float factor = ai.Personality == AIPersonality.Aggressive ? 1.25f :
                ai.Personality == AIPersonality.Trap ? 0.95f : 1.05f;
            // 陷阱资本见到玩家领先时更愿意纠缠抬价
            if (ai.Personality == AIPersonality.Trap && pa.LeaderId == 0) factor = 1.30f;
            float valuation = lot.Value * factor * (0.95f + GameRandom.Float(state) * 0.1f);
            int raise = ChooseAIRaise(pa, ai, valuation, capacity);
            if (raise <= 0)
            {
                // 超出估值或资金：大概率退出，稳健型偶尔观望一轮
                if (GameRandom.Float(state) < 0.25f && ai.Personality == AIPersonality.Steady)
                { state.Log($"{ai.Name} 等待观望"); return; }
                bidder.Active = false;
                state.Log($"{ai.Name} 退出竞标（当前价已接近其承受上限）");
                return;
            }
            int bid = pa.CurrentBid + raise;
            pa.CurrentBid = bid; pa.LeaderId = ai.Id; bidder.LastBid = bid;
            state.Log($"{ai.Name} 加价 {raise / 10000} 万，报价 ¥{bid:N0}");
        }

        private int ChooseAIRaise(PlotAuctionState pa, CompanyState ai, float valuation, int capacity)
        {
            var amounts = new[] { 2000000, 1000000, 500000, 100000, 50000 };
            float aggression = ai.Personality == AIPersonality.Aggressive ? 1f :
                ai.Personality == AIPersonality.Trap ? 0.7f : 0.45f;
            foreach (int amount in amounts)
            {
                int bid = pa.CurrentBid + amount;
                if (bid > capacity) continue;
                float room = (valuation - bid) / Math.Max(1f, valuation);
                if (room + GameRandom.Float(state) * 0.35f < aggression * 0.35f - 0.18f) continue;
                if (GameRandom.Float(state) < 0.25f) continue; // 偶尔缓一手
                return amount;
            }
            return 0;
        }

        private bool CanAfford(CompanyState c, int bid)
        {
            if (bid > c.YearPurse) return false;
            if (!c.IsPlayer) return bid <= c.Cash;
            // 玩家贷款模式下出价不受现金约束（贷款无上限），只受年竞拍资金约束
            return state.Auction.UseLoan || bid <= state.Cash;
        }

        // 切换玩家竞拍付款方式：现金（出价不超过现金）或贷款（授信内出价，地价全额借入）
        public bool TogglePayMode(out string message)
        {
            if (state.Phase != GamePhase.YearSelect && state.Phase != GamePhase.Auction)
            { message = "当前不能切换付款方式"; return false; }
            var a = state.Auction;
            a.UseLoan = !a.UseLoan;
            message = a.UseLoan ? "已切换为贷款支付：出价不受现金限制，拍下后地价全额计入负债"
                : "已切换为现金支付：出价不可超过现金";
            return true;
        }

        // 其余公司全部退出（只剩领先者一人活跃）
        private bool CheckSoleLeader()
        {
            var pa = state.Auction.Current;
            if (pa == null) return true;
            int active = 0;
            foreach (var b in pa.Bidders) if (b.Active) active++;
            return active <= 1;
        }

        // ---------- 结束与成交 ----------
        private string EndCurrent()
        {
            var pa = state.Auction.Current;
            var winner = state.Companies.Find(c => c.Id == pa.LeaderId);
            if (winner == null)
            {
                var fallback = pa.Bidders.Find(b => b.Active) ?? pa.Bidders[0];
                winner = state.Companies.Find(c => c.Id == fallback.CompanyId);
            }
            string reason = pa.Round > pa.MaxRounds ? "8 回合到限" : "其他公司全部退出";
            Award(state.Lots[pa.LotId], winner, pa.CurrentBid, reason);
            state.Auction.Current = null;
            state.Auction.WaitingPlayer = false;
            return OpenNext();
        }

        private void Award(LotState lot, CompanyState winner, int price, string reason)
        {
            lot.IsOwned = true; lot.OwnerCompanyId = winner.Id; lot.SoldPrice = price;
            winner.YearPurse -= price;
            // 玩家贷款模式下地价全额由开发贷支付：现金不动、债务增加
            if (winner.IsPlayer && state.Auction.UseLoan)
            {
                state.Debt += price;
                state.Log($"土地款 ¥{price:N0} 由开发贷全额支付，计入负债");
            }
            else state.SpendCash(winner, price);
            winner.WonLots.Add(lot.Id);
            winner.NetWorth = winner.Cash + (winner.IsPlayer ? 0 : OwnedValue(winner));
            state.Log($"{winner.Name} 以 ¥{price:N0} 拍得 {lot.Name}（{reason}）");
        }

        private int OwnedValue(CompanyState c)
        {
            int total = 0;
            foreach (int lotId in c.WonLots) total += (int)(state.Lots[lotId].Value * 1.15f);
            return total;
        }

        private string FinishYear()
        {
            var a = state.Auction;
            a.Active = false; a.Current = null; a.WaitingPlayer = false;
            state.Log($"第 {a.Year} 回合竞标结束");
            return OnYearEnd != null ? OnYearEnd() : "";
        }
    }
}
