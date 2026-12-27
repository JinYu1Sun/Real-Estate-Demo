using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    public class CostBreakdown
    {
        public int Total; public List<string> Lines = new List<string>();
        public void Add(string name, int value) { Total += value; Lines.Add($"{name}：¥{value:N0}"); }
    }

    public class CostEngine
    {
        private readonly GameConfig config; private readonly MapGenerator mapGenerator;
        public GameConfig Config => config;
        public CostEngine(GameConfig config, MapGenerator mapGenerator) { this.config = config; this.mapGenerator = mapGenerator; }

        public int MaxAffordableLand(GameState state, ProjectState project)
        {
            int build = config.BaseBuildCost + project.Design.ExtraCost();
            return Math.Max(0, config.ConservativeRevenue - build - config.LandPreparation -
                config.Infrastructure - config.Taxes - config.Finance - config.Marketing -
                config.RiskReserve - config.TargetProfit);
        }

        // 1 格 = 10m，运距按 100m（10 格）折算成计费单位，保持与旧数值规模一致
        private static int RouteUnits(int cells) { return Math.Max(1, (cells + 9) / 10); }

        public int TeamQuote(GameState state, MapData map, EntityState team, ProjectState project)
        {
            var lot = state.Lots[project.LotId];
            int distance = RouteUnits(mapGenerator.RoadDistance(map, lot.X, lot.Y, team.X, team.Y));
            int geology = lot.Geology == GeologyType.Plain ? 0 : 18000;
            var d = project.Design;
            // 层数越高、小区配置等级越高，施工难度越大，队伍报价（进场费）随之上浮
            float floors = 0.85f + d.Floors / 40f;
            float config = 1f + (d.Landscaping + d.Property + d.Parking) * 0.05f;
            return (int)Math.Ceiling((team.BaseQuote + distance * 850 + geology) * floors * config);
        }

        // 施工队供养年费：讲价折扣记录在 ProjectState.TeamUpkeep（旧存档为 0，回退到队伍原价）
        public int TeamUpkeep(GameState state, EntityState team, ProjectState project)
        {
            return project.TeamId == team.Id && project.TeamUpkeep > 0 ? project.TeamUpkeep : team.YearlyCost;
        }

        // 整个工期的预计供养总价 = 年费 × 工期年数
        public long TeamUpkeepTotal(GameState state, MapData map, EntityState team, ProjectState project)
        {
            return (long)TeamUpkeep(state, team, project) * TeamDays(state, map, team, project) / 365;
        }

        public int TeamDays(GameState state, MapData map, EntityState team, ProjectState project)
        {
            var lot = state.Lots[project.LotId];
            float geology = lot.Geology == GeologyType.Plain ? 1f : 1.15f;
            float floors = 0.85f + project.Design.Floors / 40f;
            return (int)Math.Ceiling(team.Days * geology * floors);
        }

        // 回合制：1 回合 = 1 年，工期按整年向上取整（3 年工期的房子要 3 个回合建好）
        public int BuildYears(GameState state, MapData map, EntityState team, ProjectState project)
        {
            return Math.Max(1, (int)Math.Ceiling(TeamDays(state, map, team, project) / 365f));
        }

        public CostBreakdown MaterialQuote(GameState state, MapData map, int supplierId, int timberSupplierId, ProjectState project)
        {
            var result = new CostBreakdown(); var lot = state.Lots[project.LotId];
            var normal = map.Entity(supplierId); var timber = map.Entity(timberSupplierId);
            foreach (var material in config.Materials)
            {
                var supplier = material.Name == "木材" ? timber : normal;
                int distance = RouteUnits(mapGenerator.RoadDistance(map, lot.X, lot.Y, supplier.X, supplier.Y));
                float terrain = lot.Geology == GeologyType.CoastalSoftSoil ? 1.08f : lot.Geology == GeologyType.RockyHill ? 1.05f : 1f;
                int unit = (int)Math.Ceiling((material.BasePrice * state.MaterialPriceMultiplier +
                    distance * material.UnitFreight + material.Loading) * terrain);
                result.Add($"{material.Name} {material.Quantity} 单位（{supplier.Name}，道路 {distance} 格）", unit * material.Quantity);
            }
            return result;
        }

        public int RecommendedUnitPrice(GameState state, ProjectState project)
        {
            var lot = state.Lots[project.LotId];
            // 区域价值影响售价：邻近商业区更值钱，邻近工业区打折
            float view = Math.Max(0.6f, Math.Min(1.6f, lot.Value / 2000000f));
            view *= lot.Geology == GeologyType.CoastalSoftSoil ? 1.08f : lot.Geology == GeologyType.RockyHill ? 1.03f : 1f;
            float quality = 0.85f + project.Quality / 500f;
            return (int)Math.Round(config.BaseUnitPrice * (0.7f + project.Design.Score() / 100f * 0.6f) * view * quality * state.MarketHeat / 100f) * 100;
        }

        public CostBreakdown FullCost(GameState state, ProjectState project)
        {
            var c = new CostBreakdown();
            c.Add("土地价款", project.LandCost);
            c.Add("基础建安", config.BaseBuildCost + project.Design.ExtraCost());
            c.Add("施工队进退场费", project.TeamQuote);
            if (project.TeamId >= 0 && project.TeamUpkeep > 0) c.Add("施工队供养（按工期计提）", project.TeamUpkeep * 2);
            c.Add("材料到场", project.MaterialCost);
            c.Add("土地整治", config.LandPreparation);
            c.Add("配套费", config.Infrastructure);
            c.Add("税费", config.Taxes); c.Add("财务费用", config.Finance);
            c.Add("营销费", config.Marketing); c.Add("风险准备金", config.RiskReserve);
            return c;
        }
    }
}
