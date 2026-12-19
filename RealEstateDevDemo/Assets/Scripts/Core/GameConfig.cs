using System;

namespace RealEstateDemo.Core
{
    [Serializable] public class MaterialConfig
    {
        public string Name; public int Quantity; public int BasePrice; public int UnitFreight; public int Loading;
    }

    [Serializable] public class GameConfig
    {
        public int InitialCash = 10000000; public int MaxMonths = 60;
        public int ConservativeRevenue = 8000000; public int BaseBuildCost = 500000;
        public int LandPreparation = 80000; public int Infrastructure = 60000;
        public int Taxes = 120000; public int Finance = 60000; public int Marketing = 60000;
        public int RiskReserve = 100000; public int TargetProfit = 400000;
        public int BaseUnitPrice = 180000; public float MonthlyLoanRate = 0.004f;
        public int MonthlyOverheadCost = 5000;   // 每月管理支出（一个回合按 12 个月计）
        public int SurveyFee = 20000;            // 钻孔勘测费
        // 回合制销售规则（1 回合 = 1 年）：建好的前一年开放预售，交付后按评分决定还要卖几个回合
        public int SaleFastScore = 75;           // 评分 ≥75：交付当年售罄（不额外多卖）
        public int SaleMidScore = 65;            // 评分 65~74：多卖 1 回合；55~64：多卖 2 回合
        public int SaleSlowScore = 55;           // 评分 <55：最多只能卖出 SalePoorRatio 比例的房源
        public float SalePoorRatio = 0.7f;
        public MaterialConfig[] Materials = Array.Empty<MaterialConfig>();
        // 年度竞标规则
        public int YearAuctionBudget = 10000000;   // 每家公司每年的固定竞拍资金
        public int BoardSize = 5;                  // 5×5 棋盘
        public int IndustrialZones = 1;            // 工业区数量
        public int CommercialZones = 2;            // 商业区数量
        public int YearLotCount = 6;               // 每年预选出多少块地竞标
        public int MaxPicksPerYear = 3;            // 每家公司每年最多选几块地
        public int AuctionMaxRounds = 8;           // 每块地最多 8 个回合
        public int MaxYears = 8;                   // 剧本回合数（1 回合 = 1 年，含选地块→竞标→开发→建设→售卖五个阶段）

        public static GameConfig Default()
        {
            return new GameConfig
            {
                Materials = new[]
                {
                    new MaterialConfig { Name = "碎石", Quantity = 80, BasePrice = 160, UnitFreight = 4, Loading = 800 },
                    new MaterialConfig { Name = "钢筋", Quantity = 40, BasePrice = 4200, UnitFreight = 12, Loading = 1600 },
                    new MaterialConfig { Name = "混凝土", Quantity = 300, BasePrice = 520, UnitFreight = 5, Loading = 2000 },
                    new MaterialConfig { Name = "木材", Quantity = 25, BasePrice = 1800, UnitFreight = 10, Loading = 1000 }
                }
            };
        }
    }
}
