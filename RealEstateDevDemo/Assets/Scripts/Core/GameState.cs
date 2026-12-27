using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    [Serializable] public class LotState
    {
        public int Id; public string Name; public int X; public int Y;
        public int Width, Depth; // 整数格占地（1 格 = 10m）
        public byte Style; // 小区建筑风格 0..3
        public byte Shape; // 小区轮廓：0 矩形 1 L 形 2 凸字形
        public GeologyType Geology; public int BasePrice; public int Area;
        public string Tags; public bool IsOwned;
        public ZoneType Zone; public int Value; public int OwnerCompanyId = -1; public int SoldPrice;
        public bool Developed; // 已开工开发过的地块：房屋售罄后不再计入净资产
    }

    [Serializable] public class DesignState
    {
        public int Layout; public int Floors = 22;
        public int Landscaping = 1; public int Property = 1; public int Parking = 1;
        // 小区配置要求等级随层数提高：10/22 层要求 Lv1，40 层要求 Lv2
        public int RequiredLevel() { return Floors >= 24 ? 2 : 1; }
        // 评分：园林/物业/车库与层数要求等级比较，达到不扣分、每超 1 级加分、每低 1 级扣分
        public int Score()
        {
            int required = RequiredLevel();
            return Math.Max(0, Math.Min(100, 55 + Layout * 4 + (Floors >= 12 ? 4 : 0) +
                (Landscaping - required) * 5 + (Property - required) * 4 + (Parking - required) * 3));
        }
        public int ExtraCost()
        {
            return Layout * 18000 + (Floors / 6 - 1) * 35000 + Landscaping * 16000 +
                Property * 12000 + Parking * 20000;
        }
    }

    [Serializable] public class ProjectState
    {
        public int LotId = -1; public bool Surveyed; public bool RiskRevealed;
        public DesignState Design = new DesignState(); public int TeamId = -1;
        public int SupplierId = -1; public int TimberSupplierId = -1;
        public bool TeamNegotiated; public int TeamQuote; public int TeamUpkeep;
        public bool Started; // 已开工：开发阶段结束前所有已选地块都必须开工
        public bool MaterialsPurchased; // TeamUpkeep=施工队供养年费（讲价后），0 表示旧存档未记录、取队伍原价
        public bool MaterialsOnLoan; // 材料款由开发贷支付：退货退款时优先冲回贷款本金
        public int MaterialCost; public float Progress; public int DelayDays;
        public int StartTurn = -1; // 开工所在回合（建好的前一年 = 下一个回合起可预售）
        public int SaleTurn; // 已销售的回合数（开盘当回合为第 1 回合，即建好的前一年预售）
        public bool DeliveredThisTurn; // 本回合建设阶段刚交付（结算时仍需计施工队年费）
        public float Quality = 80; public int UnitsTotal = 48; public int UnitsSold;
        public int UnitPrice; public bool SalesOpen; public SalesMode SalesMode;
        public int LandCost; public int ConstructionSpent; public int SalesRevenue;
        public int CostReviewed; public ConstructionStage Stage;
    }

    // 竞标场上的公司（0 号为玩家，其余为 AI）
    [Serializable] public class CompanyState
    {
        public int Id; public string Name; public bool IsPlayer;
        public AIPersonality Personality; public int Cash; public int YearPurse;
        public List<int> Interested = new List<int>(); public List<int> WonLots = new List<int>();
        public int NetWorth;
    }

    [Serializable] public class BidderState
    {
        public int CompanyId; public bool Active = true; public int LastBid; public int OrderSeed;
    }

    // 玩家在一地块竞标中的手牌数量
    [Serializable] public class CardHandState
    {
        public int Up200 = 1; public int Up100 = 2; public int Up50 = 4;
        public int Up10 = 4; public int Up5 = 4; public int Wait = 1;
        public int Count(BidCard card)
        {
            switch (card)
            {
                case BidCard.Up200: return Up200; case BidCard.Up100: return Up100;
                case BidCard.Up50: return Up50; case BidCard.Up10: return Up10;
                case BidCard.Up5: return Up5; default: return Wait;
            }
        }
        public void Spend(BidCard card)
        {
            switch (card)
            {
                case BidCard.Up200: Up200--; break; case BidCard.Up100: Up100--; break;
                case BidCard.Up50: Up50--; break; case BidCard.Up10: Up10--; break;
                case BidCard.Up5: Up5--; break; default: Wait--; break;
            }
        }
    }

    // 单块地的竞标现场
    [Serializable] public class PlotAuctionState
    {
        public int LotId; public int BasePrice; public int CurrentBid;
        public int LeaderId; public int Round; public int MaxRounds; public int TurnIndex;
        public List<BidderState> Bidders = new List<BidderState>();
        public CardHandState PlayerHand = new CardHandState();
        public List<int> OrderIds = new List<int>(); // 本回合行动顺序（回合开始时按最新价格排定）
        public List<string> History = new List<string>();
    }

    // 一整年的竞标：预选 6 块地，各公司选地，逐块开标
    [Serializable] public class AuctionState
    {
        public int Year; public bool Active;
        public List<int> OfferedLotIds = new List<int>();
        public List<int> PlayerPicks = new List<int>();
        public int CurrentIndex;
        public PlotAuctionState Current;
        public bool WaitingPlayer; // 当前轮到玩家行动
        public bool UseLoan; // 玩家付款方式：true=地价全额贷款支付（可用授信出价），false=现金支付
    }

    [Serializable] public class GameState
    {
        public int Version = 5; public int Seed; public uint RngState;
        public int Cash; public int Debt; public int Reputation = 50;
        public int Year = 2008; public int Month = 1; public int Day = 1;
        public GamePhase Phase; public int RerollsLeft = 3;
        public float MaterialPriceMultiplier = 1f; public float MarketHeat = 1f;
        public int MonthlyOverhead = 8000; public bool TutorialEnabled = true;
        public int TutorialStep; public bool IsBankrupt; public string EndReason = "";
        public bool DeliveredThisTurn; // 本回合建设阶段有项目交付（结算时仍需计施工队年费）
        public int LifetimeSpent; public int LifetimeRevenue; // 已完结项目累计（结算面板用）
        public List<LotState> Lots = new List<LotState>();
        public List<CompanyState> Companies = new List<CompanyState>();
        // 并发项目：只要还有未开发地块就可以开发新地块，多项目可同时建设/售卖
        public List<ProjectState> Projects = new List<ProjectState>();
        public int ActiveProjectLotId = -1; // 开发阶段当前正在调整设置的地块
        public AuctionState Auction = new AuctionState();
        public List<string> FiredEvents = new List<string>(); public List<string> Logs = new List<string>();

        public void Log(string message)
        {
            Logs.Add($"[{Year}-{Month:00}-{Day:00}] {message}");
            if (Logs.Count > 80) Logs.RemoveAt(0);
        }
        public CompanyState Player() { return Companies.Find(c => c.IsPlayer); }
        public int CashOf(CompanyState c) { return c.IsPlayer ? Cash : c.Cash; }
        public void SpendCash(CompanyState c, int amount) { if (c.IsPlayer) Cash -= amount; else c.Cash -= amount; }
        public ProjectState ProjectOf(int lotId) { return Projects.Find(p => p.LotId == lotId); }
        public int NetAssets()
        {
            int total = Cash - Debt;
            // 已拍下且无项目在其上的未开发地块按评估价计入净资产（地是资产，可用作授信依据）
            foreach (var lot in Lots)
                if (lot.IsOwned && lot.OwnerCompanyId == 0 && !lot.Developed && ProjectOf(lot.Id) == null)
                    total += lot.Value;
            foreach (var p in Projects)
            {
                float remaining = p.UnitsTotal <= 0 ? 1f : (p.UnitsTotal - p.UnitsSold) / (float)p.UnitsTotal;
                total += (int)((p.LandCost + p.ConstructionSpent) * (p.SalesOpen ? remaining : 1f));
            }
            return total;
        }
        // 玩家本年剩余竞拍额度：现金支付受现金约束；贷款支付无上限，只受年竞拍资金约束
        public int AvailableBid()
        {
            var player = Player();
            if (player == null) return 0;
            return Auction.UseLoan ? player.YearPurse : Math.Min(player.YearPurse, Cash);
        }
    }
}
