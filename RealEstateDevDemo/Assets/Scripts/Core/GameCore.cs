using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    // 对外门面：UI 只调用这里，不直接修改各子系统内部字段。
    public class GameCore
    {
        public GameConfig Config { get; private set; }
        public GameState State { get; private set; }
        public MapData Map { get; private set; }
        public MapGenerator MapGenerator { get; private set; }
        public CostEngine Costs { get; private set; }
        public AuctionSystem Auction { get; private set; }
        public ConstructionSystem Construction { get; private set; }
        public SalesSystem Sales { get; private set; }
        public EventSystem Events { get; private set; }

        // 游戏地图尺寸（格，1 格 = 10m；必须是 64 的倍数）：默认使用新随机地图管线；改动后新开的游戏按该尺寸生成
        public static int WorldSize = ProceduralWorldBuilder.DefaultSize;
        public GameWorld World { get; private set; }

        public GameCore(GameConfig config = null, bool startNewGame = true) { Config = config ?? GameConfig.Default(); if (startNewGame) NewGame(202611); }

        // 一局游戏 = 阶段一~五的新随机地图 + 原有经营循环（拿地 / 开发 / 销售与资金 / 结束条件 / 经营主体与资产）
        private void Wire(GameWorld prebuilt = null)
        {
            World = prebuilt ?? ProceduralWorldBuilder.Build(State.Seed, WorldSize);
            MapGenerator = new MapGenerator(); Map = World.Map;
            Costs = new CostEngine(Config, MapGenerator); Events = new EventSystem(State);
            Auction = new AuctionSystem(State, Config) { OnYearEnd = YearAuctionEnded };
            Construction = new ConstructionSystem(State, Costs, Events);
            Sales = new SalesSystem(State, Map, Costs);
        }

        public void NewGame(int seed, GameWorld prebuilt = null)
        {
            State = new GameState { Seed = seed, RngState = (uint)seed, Cash = Config.InitialCash, Phase = GamePhase.MapPreview, MonthlyOverhead = Config.MonthlyOverheadCost };
            CreateCompanies();
            Wire(prebuilt);
            foreach (var lot in Map.Lots) State.Lots.Add(CloneLot(lot));
            string gen = World != null && World.Terrain != null ? "地形/城市规划/路网/街区地块/程序化建筑/人行道" : "地形/路网/地块";
            State.Log($"新地图 #{seed}：{Map.Width}×{Map.Height} 格（1 格 = 10m）、{gen}与经营主体已生成（竞拍地块 {State.Lots.Count} 块）");
        }

        public void Restore(GameState saved, GameConfig config = null, GameWorld prebuilt = null)
        {
            if (saved == null || saved.Version != 5) throw new ArgumentException("存档为空或版本不兼容");
            Config = config ?? Config ?? GameConfig.Default(); State = saved;
            if (State.Auction == null) State.Auction = new AuctionState();
            if (State.Companies == null) State.Companies = new List<CompanyState>();
            if (State.Logs == null) State.Logs = new List<string>();
            if (State.FiredEvents == null) State.FiredEvents = new List<string>();
            if (State.Lots == null) State.Lots = new List<LotState>();
            if (State.Projects == null) State.Projects = new List<ProjectState>();
            Wire(prebuilt);
        }

        private void CreateCompanies()
        {
            State.Companies.Clear();
            State.Companies.Add(new CompanyState { Id = 0, Name = "你的公司", IsPlayer = true, Cash = State.Cash, NetWorth = State.Cash });
            State.Companies.Add(new CompanyState { Id = 1, Name = "稳健地产", Personality = AIPersonality.Steady, Cash = Config.InitialCash });
            State.Companies.Add(new CompanyState { Id = 2, Name = "激进置业", Personality = AIPersonality.Aggressive, Cash = Config.InitialCash });
            State.Companies.Add(new CompanyState { Id = 3, Name = "陷阱资本", Personality = AIPersonality.Trap, Cash = Config.InitialCash });
        }

        private static LotState CloneLot(LotState lot)
        {
            return new LotState { Id = lot.Id, Name = lot.Name, X = lot.X, Y = lot.Y, Width = lot.Width, Depth = lot.Depth, Geology = lot.Geology,
                BasePrice = lot.BasePrice, Area = lot.Area, Tags = lot.Tags, IsOwned = lot.IsOwned,
                Zone = lot.Zone, Value = lot.Value, OwnerCompanyId = lot.OwnerCompanyId, SoldPrice = lot.SoldPrice, Style = lot.Style, Shape = lot.Shape };
        }

        public bool Reroll()
        {
            if (State.Phase != GamePhase.MapPreview || State.RerollsLeft <= 0) return false;
            int left = State.RerollsLeft - 1; int seed = State.Seed + 7919;
            NewGame(seed); State.RerollsLeft = left; State.Log($"剩余重摇 {left} 次"); return true;
        }

        // ---------- 操作回合：选地块 → 竞标 → 开发 → 建设 → 售卖，全部完成进入下一回合 ----------
        public void BeginFirstYear() { if (State.Phase == GamePhase.MapPreview) Auction.StartYear(); }

        public bool TogglePick(int lotId, out string message) { return Auction.TogglePick(lotId, out message); }

        public bool StartAuctions(out string message) { return Auction.StartAuctions(out message); }

        // 竞标结束：有未开发地块 → 开发阶段（可同时开发多块地）；否则 → 建设阶段
        private string YearAuctionEnded()
        {
            int developable = PlayerUndevelopedLots().Count;
            int drafting = State.Projects.FindAll(p => !p.Started).Count;
            if (developable > 0 || drafting > 0)
                return drafting > 0
                    ? $"竞标结束：开发阶段继续设置未开工地块（{drafting} 块），或进入建设阶段"
                    : $"竞标结束：请选择地块开发（{developable} 块待开发），或跳过进入建设阶段";
            EnterConstruction();
            return "竞标结束：进入建设阶段";
        }

        private void EnterConstruction() { State.Phase = GamePhase.Construction; }

        // 竞标阶段跳过开发（本回合不开发任何地块）
        public string SkipDevelopment()
        {
            if (State.Phase != GamePhase.Auction || State.Auction.Active) return "当前不能跳过";
            EnterConstruction();
            return "本回合不开发，进入建设阶段";
        }

        // 开发阶段结束：所有已选定地块都必须开工才能离开；一块地未选可直接跳过
        public string FinishDevelopmentPhase()
        {
            if (State.Phase != GamePhase.SurveyDesign) return "当前不在开发阶段";
            var drafting = State.Projects.FindAll(p => !p.Started);
            if (drafting.Count > 0)
                return $"【{State.Lots[drafting[0].LotId].Name}】尚未开工：请完成勘测、设计、选材并开工（或先切换设置其他地块）";
            EnterConstruction();
            return "开发阶段完成，进入建设阶段";
        }

        public List<LotState> PlayerUndevelopedLots()
        {
            return State.Lots.FindAll(l => l.IsOwned && l.OwnerCompanyId == 0 && !l.Developed && State.ProjectOf(l.Id) == null);
        }

        // 当前正在调整设置的项目（开发阶段）
        public ProjectState ActiveProject()
        {
            var p = State.ProjectOf(State.ActiveProjectLotId);
            if (p == null && State.Projects.Count > 0) p = State.Projects[State.Projects.Count - 1];
            return p;
        }

        // 切换开发阶段正在设置的地块（让界面明确显示设置属于哪块地）
        public bool SelectProject(int lotId, out string message)
        {
            var p = State.ProjectOf(lotId);
            if (p == null) { message = "该地块没有进行中的项目"; return false; }
            if (p.Started) { message = $"【{State.Lots[lotId].Name}】已开工，无需再设置"; return false; }
            State.ActiveProjectLotId = lotId;
            message = $"当前设置地块：{State.Lots[lotId].Name}";
            return true;
        }

        // 只要有未开发地块就可以开发新地块，不必等在建项目完工
        public bool BeginDevelopment(int lotId, out string message)
        {
            var lot = State.Lots.Find(l => l.Id == lotId);
            if (lot == null || !lot.IsOwned || lot.OwnerCompanyId != 0) { message = "只能开发自己拥有的地块"; return false; }
            if (State.ProjectOf(lotId) != null) { message = "该地块已在开发中"; return false; }
            var project = new ProjectState { LotId = lotId, LandCost = lot.SoldPrice > 0 ? lot.SoldPrice : lot.BasePrice };
            State.Projects.Add(project);
            State.ActiveProjectLotId = lotId;
            lot.Developed = true;
            State.Phase = GamePhase.SurveyDesign;
            State.Log($"决定开发 {lot.Name}，土地成本 ¥{project.LandCost:N0}（可同时开发多块地）");
            message = $"开始开发 {lot.Name}，当前设置地块已切换为该地块";
            return true;
        }

        // ---------- 开发循环 ----------

        public static string DesignOptionName(DesignOption option)
        {
            switch (option)
            {
                case DesignOption.Layout: return "户型";
                case DesignOption.Floors: return "层数";
                case DesignOption.Landscaping: return "园林等级";
                case DesignOption.Property: return "物业等级";
                default: return "车库/储物";
            }
        }

        // 设计选项循环切换：作用于当前设置地块（ActiveProject），层数与配置等级会改变施工队报价
        public void CycleDesign(DesignOption option)
        {
            if (State.Phase != GamePhase.SurveyDesign) return;
            var project = ActiveProject(); if (project == null || project.Started) return;
            var d = project.Design;
            switch (option)
            {
                case DesignOption.Layout: d.Layout = (d.Layout + 1) % 3; break;
                case DesignOption.Floors: d.Floors = d.Floors == 10 ? 22 : d.Floors == 22 ? 40 : 10; break;
                case DesignOption.Landscaping: d.Landscaping = (d.Landscaping + 1) % 3; break;
                case DesignOption.Property: d.Property = (d.Property + 1) % 3; break;
                case DesignOption.Parking: d.Parking = (d.Parking + 1) % 3; break;
            }
            RefreshTeamQuote(project);
        }

        // 按当前设计重新计算已选施工队报价；已讲价的队伍保留 5% 折扣
        private void RefreshTeamQuote(ProjectState project)
        {
            if (project.TeamId < 0) return;
            var team = Map.Entity(project.TeamId);
            if (team == null) return;
            int quote = Costs.TeamQuote(State, Map, team, project);
            project.TeamQuote = project.TeamNegotiated ? (int)(quote * 0.95f) : quote;
        }

        // 选择建材供应商（两家建材厂运距不同，到场价不同）。
        // 已采购也可以换：原采购自动退货退款，改按新供应商重新采购。
        public void SelectSupplier(int id)
        {
            var supplier = Map.Entity(id);
            if (supplier == null || supplier.Kind != EntityKind.BuildingMaterial) return;
            if (State.Phase != GamePhase.SurveyDesign) return;
            var project = ActiveProject(); if (project == null || project.Started) return;
            if (project.SupplierId == id) return;
            if (project.MaterialsPurchased)
            {
                // 贷款采购的退款优先冲回贷款本金，超出剩余债务的部分退为现金
                if (project.MaterialsOnLoan)
                {
                    int back = Math.Min(State.Debt, project.MaterialCost);
                    State.Debt -= back; State.Cash += project.MaterialCost - back;
                }
                else State.Cash += project.MaterialCost;
                project.ConstructionSpent -= project.MaterialCost;
                State.Log($"【{State.Lots[project.LotId].Name}】已退原材料款 ¥{project.MaterialCost:N0}，可改选建材商后重新采购");
                project.MaterialCost = 0; project.MaterialsPurchased = false; project.MaterialsOnLoan = false;
            }
            project.SupplierId = id;
            State.Log($"【{State.Lots[project.LotId].Name}】建材供应商切换为 {supplier.Name}");
        }

        public bool Survey(out string message, bool useLoan = false)
        {
            if (State.Phase != GamePhase.SurveyDesign) { message = "当前不能勘测"; return false; }
            var project = ActiveProject();
            if (project == null || project.Started) { message = "请先选择要开发的地块"; return false; }
            if (project.Surveyed) { message = "勘测已完成"; return false; }
            if (useLoan)
            {
                State.Debt += Config.SurveyFee;
            }
            else
            {
                if (State.Cash < Config.SurveyFee) { message = $"勘测费不足 ¥{Config.SurveyFee:N0}，可改用贷款支付"; return false; }
                State.Cash -= Config.SurveyFee;
            }
            project.Surveyed = true; Events.OnSurvey(project);
            State.Log($"【{State.Lots[project.LotId].Name}】" + (useLoan ? $"贷款支付勘测费 ¥{Config.SurveyFee:N0}，完成钻孔勘测" : "完成钻孔勘测，地质风险与施工难度已确认"));
            message = "勘测完成"; return true;
        }

        public void SelectTeam(int id)
        {
            var team = Map.Entity(id); if (team == null || team.Kind != EntityKind.ConstructionTeam) return;
            var project = ActiveProject(); if (project == null || project.Started) return;
            project.TeamId = id; project.TeamQuote = Costs.TeamQuote(State, Map, team, project);
            project.TeamUpkeep = team.YearlyCost;
            project.TeamNegotiated = false;
            State.Log($"【{State.Lots[project.LotId].Name}】选择 {team.Name}，进场费 ¥{project.TeamQuote:N0}，供养年费 ¥{team.YearlyCost:N0}，预计 {Costs.BuildYears(State, Map, team, project)} 回合建成");
        }

        public bool Negotiate(out string message)
        {
            var project = ActiveProject();
            if (project == null || project.Started || project.TeamId < 0 || project.TeamNegotiated) { message = "请选择尚未讲价的施工队"; return false; }
            project.TeamNegotiated = true; int old = project.TeamQuote; project.TeamQuote = (int)(project.TeamQuote * 0.95f);
            int oldUpkeep = project.TeamUpkeep; project.TeamUpkeep = (int)(project.TeamUpkeep * 0.95f);
            State.Log($"【{State.Lots[project.LotId].Name}】讲价成功：进场费 ¥{old:N0} → ¥{project.TeamQuote:N0}，供养年费 ¥{oldUpkeep:N0} → ¥{project.TeamUpkeep:N0}");
            message = "讲价成功，仅可降低 5%"; return true;
        }

        public bool PurchaseMaterials(out string message, bool useLoan = false)
        {
            var project = ActiveProject();
            if (project == null || project.Started || project.MaterialsPurchased) { message = "当前无需重复采购"; return false; }
            if (project.SupplierId < 0) project.SupplierId = 0; if (project.TimberSupplierId < 0) project.TimberSupplierId = 2;
            var quote = Costs.MaterialQuote(State, Map, project.SupplierId, project.TimberSupplierId, project);
            if (useLoan)
            {
                State.Debt += quote.Total; project.MaterialsOnLoan = true;
            }
            else
            {
                if (State.Cash < quote.Total) { message = $"材料款不足，需要 ¥{quote.Total:N0}，可改用贷款采购"; return false; }
                State.Cash -= quote.Total; project.MaterialsOnLoan = false;
            }
            project.MaterialCost = quote.Total; project.ConstructionSpent += quote.Total;
            project.MaterialsPurchased = true;
            State.Log($"【{State.Lots[project.LotId].Name}】四类材料现货采购完成，到场总价 ¥{quote.Total:N0}" + (useLoan ? "（开发贷全额支付）" : ""));
            message = "采购完成"; return true;
        }

        public bool StartConstruction(out string message, bool useLoan = false)
        {
            if (State.Phase != GamePhase.SurveyDesign) { message = "当前不在开发阶段"; return false; }
            var project = ActiveProject();
            if (project == null) { message = "请先选择要开发的地块"; return false; }
            if (!Construction.Start(Map, project, out message, useLoan)) return false;
            return true;
        }

        // 一个回合 = 一年：施工推进一年、销售去化一年，年底统一结算管理支出/利息/施工队年费
        // 建设阶段结束：所有在建项目各推进一年，进入售卖阶段
        public string AdvanceConstructionPhase()
        {
            if (State.Phase != GamePhase.Construction) return "当前不在建设阶段";
            State.DeliveredThisTurn = false;
            int advanced = 0;
            foreach (var project in State.Projects)
            {
                project.DeliveredThisTurn = false;
                if (!project.Started || project.Progress >= 100) continue;
                Construction.AdvanceTurn(Map, project);
                if (project.Progress >= 100) { State.DeliveredThisTurn = true; project.DeliveredThisTurn = true; }
                advanced++;
            }
            State.Phase = GamePhase.Sales;
            return advanced > 0 ? $"建设阶段完成：{advanced} 个在建项目各推进一年，进入售卖阶段" : "本回合无项目在建，进入售卖阶段";
        }

        // 售卖阶段结束：所有已开盘项目各去化一年 + 年度结算；五个阶段全部完成 → 进入下一回合
        public string FinishSalesPhase()
        {
            if (State.Phase != GamePhase.Sales) return "当前不在售卖阶段";
            foreach (var project in State.Projects)
                if (project.SalesOpen) Sales.AdvanceTurn(project);

            // 12 个月度结算压缩到一个回合：管理支出逐月扣，利息逐月复利计入债务，施工队供养年费每年按项目各付一次（交付当年照付）
            int overhead = 0, interest = 0;
            bool gracePeriod = State.Projects.Count > 0 && !State.Projects.Exists(p => p.SalesOpen);
            for (int m = 0; m < 12; m++)
            {
                overhead += State.MonthlyOverhead;
                State.Cash -= State.MonthlyOverhead;
                if (!gracePeriod)
                {
                    int i = (int)(State.Debt * Config.MonthlyLoanRate);
                    State.Debt += i; interest += i;
                }
                State.Month++;
                if (State.Month > 12) { State.Month = 1; State.Year++; }
                Events.OnMonth();
            }
            State.Day = 1;
            int upkeep = 0;
            foreach (var project in State.Projects)
            {
                if (!project.Started || (project.Progress >= 100 && !project.DeliveredThisTurn) || project.TeamId < 0) continue;
                var team = Map.Entity(project.TeamId);
                if (team == null) continue;
                int fee = Costs.TeamUpkeep(State, team, project);
                State.Cash -= fee; project.ConstructionSpent += fee; upkeep += fee;
            }
            string turnLine = gracePeriod && State.Debt > 0
                ? $"回合结算：管理支出 ¥{overhead:N0}，项目贷款宽限期内暂不计息（开售后计息还款）"
                : $"回合结算：管理支出 ¥{overhead:N0}，利息 ¥{interest:N0} 计入债务";
            if (upkeep > 0) turnLine += $"，施工队年费合计 ¥{upkeep:N0}";
            State.Log(turnLine);
            // 现金透支由银行自动垫付转为贷款；贷款无上限，唯一破产线是回合结算时净资产为负
            if (State.Cash < 0)
            {
                State.Debt += -State.Cash;
                State.Log($"现金透支 ¥{-State.Cash:N0}，银行自动垫付转为贷款");
                State.Cash = 0;
            }
            if (State.NetAssets() < 0)
            {
                State.IsBankrupt = true; State.Phase = GamePhase.Settlement;
                State.EndReason = "回合结算时净资产不足以偿还贷款，公司破产"; State.Log(State.EndReason);
                return State.EndReason;
            }
            // 交付且售罄的项目完结收回资金，地块留在手上（已开发）
            var finished = State.Projects.FindAll(p => p.Progress >= 100 && p.UnitsSold >= Sales.SellableCap(p));
            foreach (var project in finished)
            {
                State.LifetimeSpent += project.LandCost + project.ConstructionSpent;
                State.LifetimeRevenue += project.SalesRevenue;
                State.Log($"【{State.Lots[project.LotId].Name}】项目交付并完成全部销售，累计回款 ¥{project.SalesRevenue:N0}");
                State.Projects.Remove(project);
                if (State.ActiveProjectLotId == project.LotId) State.ActiveProjectLotId = -1;
            }
            if (State.Auction.Year >= Config.MaxYears)
            {
                State.Phase = GamePhase.Settlement; State.EndReason = $"{Config.MaxYears} 回合剧本结束";
                State.Log(State.EndReason);
                return State.EndReason;
            }
            Auction.StartYear();
            return $"第 {State.Auction.Year - 1} 回合完成，进入第 {State.Auction.Year} 回合（选地块阶段）";
        }

        public bool TakeLoan(int amount, out string message)
        {
            if (amount <= 0) { message = "贷款金额须大于 0"; return false; }
            State.Debt += amount; State.Cash += amount; State.Log($"开发贷到账 ¥{amount:N0}，月利率 {Config.MonthlyLoanRate:P1}");
            message = "贷款到账"; return true;
        }

        public bool RepayLoan(int amount, out string message)
        {
            if (amount <= 0 || amount > State.Debt || amount > State.Cash) { message = "还款金额超过贷款或现金余额"; return false; }
            State.Debt -= amount; State.Cash -= amount; State.Log($"归还贷款 ¥{amount:N0}"); message = "还款完成"; return true;
        }

        public List<int> CashForecast()
        {
            var result = new List<int>(); int cash = State.Cash;
            // 施工期间把所有在建项目的施工队年费计入预测（一个回合 = 一年）
            int upkeep = 0;
            if (State.Phase == GamePhase.Construction || State.Phase == GamePhase.Sales)
            {
                foreach (var project in State.Projects)
                {
                    if (!project.Started || project.Progress >= 100 || project.TeamId < 0) continue;
                    var team = Map.Entity(project.TeamId);
                    if (team != null) upkeep += Costs.TeamUpkeep(State, team, project);
                }
            }
            for (int i = 0; i < 6; i++)
            { cash -= State.MonthlyOverhead * 12 + upkeep; result.Add(cash); } // 利息计入债务，不扣现金
            return result;
        }

        // 玩家排名：与 AI 公司净资产对比
        public int Rank()
        {
            int rank = 1;
            foreach (var c in State.Companies)
                if (!c.IsPlayer && c.NetWorth > State.NetAssets()) rank++;
            return rank;
        }

        public string Grade()
        {
            if (State.IsBankrupt) return "D";
            int assets = State.NetAssets();
            switch (Rank())
            {
                case 1: return assets >= 25000000 ? "S" : "A";
                case 2: return "B";
                case 3: return "C";
                default: return "D";
            }
        }
    }
}
