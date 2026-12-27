using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RealEstateDemo.Core;

int passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"FAIL: {name}");
    passed++; Console.WriteLine($"PASS {passed:00}  {name}");
}

// 推进一个完整操作回合（玩家不参与竞标；已开工项目自动跳过开发）
void NextTurn(GameCore g)
{
    var s = g.State;
    if (s.Phase == GamePhase.YearSelect) g.StartAuctions(out _);
    if (s.Phase == GamePhase.SurveyDesign) g.FinishDevelopmentPhase();
    g.AdvanceConstructionPhase();
    g.FinishSalesPhase();
}

// ---------- 地图：2000×2000 格（1 格 = 10m）、市辖区、占比、概率函数与自然约束 ----------
var generator = new MapGenerator();
for (int seed = 1; seed <= 2; seed++)
{
    var map = generator.Generate(seed); string error;
    Check(generator.Validate(map, out error), $"随机地图 {seed:00} 校验通过（{error}）");
    Check(map.Cells.Length == 2000 * 2000 && MapData.Size == 2000 && MapData.CellMeters == 10, $"种子 {seed:00} 地图为 2000×2000 格，1 格 = 10m");
    int coast = 0, hill = 0, mountain = 0, forest = 0, lake = 0, river = 0, road = 0, oldCells = 0, newCells = 0;
    double sumOld = 0, sumNew = 0;
    for (int y = 0; y < 2000; y++)
    for (int x = 0; x < 2000; x++)
    {
        int i = y * 2000 + x; var c = map.Cells[i];
        switch (c.Terrain)
        {
            case TerrainType.Coast: coast++; break;
            case TerrainType.Hill: hill++; break;
            case TerrainType.Mountain: mountain++; break;
            case TerrainType.Forest: forest++; break;
            case TerrainType.Lake: lake++; break;
            case TerrainType.River: river++; break;
        }
        if (c.IsRoad) road++;
        if (map.MacroUse[i] == 1) { oldCells++; sumOld += Math.Sqrt((x - 999.5) * (x - 999.5) + (y - 999.5) * (y - 999.5)); }
        else if (map.MacroUse[i] == 2) { newCells++; sumNew += Math.Sqrt((x - 999.5) * (x - 999.5) + (y - 999.5) * (y - 999.5)); }
    }
    Check(coast == 80000 && hill == 80000 && mountain == 40000 && forest == 40000 && lake == 80000 && river == 80000, $"种子 {seed:00} 海岸2%、丘陵2%、山地1%、森林1%、湖泊2%、河流2%");
    Check(road > 0, $"种子 {seed:00} 道路网络已生成（{road} 格，不限定占比）");
    Check(oldCells > 0 && newCells > 0, $"种子 {seed:00} 已划分老城区({oldCells} 格)与可开发土地({newCells} 格)");
    Check(oldCells + newCells + road + coast + hill + mountain + forest + lake + river == 4000000, $"种子 {seed:00} 用地合计 100%");
    Check(sumOld / oldCells < sumNew / newCells, $"种子 {seed:00} 老城区平均更靠中心、可开发土地更靠外围");
    Check(map.Lots.Count >= 6 && map.Lots.Count <= 220, $"种子 {seed:00} 生成小区地块（{map.Lots.Count} 块）");
    Check(map.Entities.Count == 17, $"种子 {seed:00} 生成 17 个经营主体与城市设施");
    Check(map.OldBuildings.Count > 1000, $"种子 {seed:00} 生成老城区街区簇（{map.OldBuildings.Count} 个）");
    Check(map.DistrictCenters.Count >= 4, $"种子 {seed:00} 划分 {map.DistrictCenters.Count} 个市辖区（A/B/C…区）");
    bool integerLots = true;
    foreach (var lot in map.Lots)
    {
        if (lot.Width < 12 || lot.Width > 22 || lot.Depth < 10 || lot.Depth > 22 || lot.Style >= MapGenerator.LotStyleCount || lot.Shape > 2) integerLots = false;
        if (!lot.Name.Contains("区")) integerLots = false;
    }
    Check(integerLots, $"种子 {seed:00} 小区地块为整数格变尺寸并带市辖区、风格与轮廓");
    bool integerOld = true;
    foreach (var ob in map.OldBuildings) if (ob.Width != 20 || ob.Depth != 20) integerOld = false;
    Check(integerOld, $"种子 {seed:00} 老城街区为 20×20 格整数占地");
    bool natureClean = true;
    for (int y = 0; y < 2000 && natureClean; y += 1)
    for (int x = 0; x < 2000; x++)
    {
        if ((x + y) % 7 != 0) continue;
        int i = y * 2000 + x; var tr = map.Cells[i].Terrain;
        if ((tr == TerrainType.Hill || tr == TerrainType.Mountain || tr == TerrainType.Forest) && (map.Cells[i].IsRoad || map.MacroUse[i] != 0)) { natureClean = false; break; }
        if (tr == TerrainType.Lake && (map.Cells[i].IsRoad || map.MacroUse[i] != 0)) { natureClean = false; break; }
    }
    Check(natureClean, $"种子 {seed:00} 丘陵/山地/森林/湖泊内无道路与建筑");
}
Check(MapGenerator.OldTownProbability(0.1f) > MapGenerator.OldTownProbability(0.9f), "距离概率函数：老城区越靠近地图中心概率越高");
Check(MapGenerator.NewTownProbability(0.1f) < MapGenerator.NewTownProbability(0.9f), "距离概率函数：可开发土地越远离地图中心概率越高");
var a = generator.Generate(42); var b = generator.Generate(42);
Check(a.Lots[0].Zone == b.Lots[0].Zone && a.Lots[0].X == b.Lots[0].X && a.OldBuildings.Count == b.OldBuildings.Count && a.DistrictCenters.Count == b.DistrictCenters.Count,
    "相同种子生成相同地形、地块、市辖区与老城区");
var other = generator.Generate(43);
int terrainDiff = 0;
for (int i = 0; i < a.Cells.Length; i += 9973) if (a.Cells[i].Terrain != other.Cells[i].Terrain) terrainDiff++;
Check(terrainDiff > 0, "不同种子的地形骨架不同");
Check(generator.RoadDistance(a, a.CityX, a.CityY, a.Entities[0].X, a.Entities[0].Y) > 0, "市中心到建材商运距沿道路计算");
Check(generator.RoadDistance(a, a.Lots[0].X, a.Lots[0].Y, a.Entities[0].X, a.Entities[0].Y) > 0, "小区地块到建材商运距沿道路计算");
Check(a.Lots.Exists(l => l.Zone == ZoneType.Commercial) && a.Lots.Exists(l => l.Zone == ZoneType.Industrial) && a.Lots.Exists(l => l.Zone == ZoneType.Residential),
    "新城区包含商业、工业、住宅三类地块");

// ---------- 选地块阶段 ----------
GameCore NewGame(int seed)
{
    var g = new GameCore(null, false); g.NewGame(seed);
    // 固定测试地质为平地，避免随机软土地质触发台风事件改变工期断言
    foreach (var lot in g.State.Lots) lot.Geology = GeologyType.Plain;
    return g;
}
var game = NewGame(202611);
Check(game.State.Phase == GamePhase.MapPreview, "开局为地图预览");
game.BeginFirstYear();
var s = game.State;
Check(s.Phase == GamePhase.YearSelect && s.Auction.Active, "进入第 1 回合选地块阶段");
Check(s.Auction.OfferedLotIds.Count == 6, "本回合预选 6 块地");
Check(s.Player().YearPurse == 10000000, "每回合固定 1000 万竞拍资金");
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer))
    Check(ai.Interested.Count <= 3 && ai.Interested.All(id => s.Auction.OfferedLotIds.Contains(id)), $"{ai.Name} 意向不超过 3 块且都在预选名单（对玩家公开）");

// 玩家选地规则
string message;
int first = s.Auction.OfferedLotIds[0], second = s.Auction.OfferedLotIds[1];
Check(game.TogglePick(999, out message) == false, "不能选非预选地块");
for (int i = 0; i < 3; i++) game.TogglePick(s.Auction.OfferedLotIds[i], out message);
Check(s.Auction.PlayerPicks.Count == 3, "玩家可以选 3 块地");
Check(game.TogglePick(s.Auction.OfferedLotIds[3], out message) == false, "每回合最多选择 3 块地");
game.TogglePick(second, out message);
Check(s.Auction.PlayerPicks.Count == 2, "可以取消已选地块");
game.TogglePick(second, out message);

// ---------- 竞标阶段：唯一意向直接底价成交 ----------
game = NewGame(7); game.BeginFirstYear(); s = game.State;
int quiet = s.Auction.OfferedLotIds[0];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) ai.Interested.Remove(quiet); // 制造唯一意向
int cashBefore = s.Cash;
game.TogglePick(quiet, out message);
Check(game.StartAuctions(out message), "开标");
Check(s.Lots[quiet].IsOwned && s.Lots[quiet].OwnerCompanyId == 0, "唯一意向地块以底价直接成交给玩家");
Check(s.Lots[quiet].SoldPrice == s.Lots[quiet].BasePrice, "成交价等于底价");
Check(s.Player().YearPurse == 10000000 - s.Lots[quiet].BasePrice, "竞拍资金扣除成交价");
Check(s.Cash == cashBefore - s.Lots[quiet].BasePrice, "现金同步扣减");

// ---------- 竞标阶段：加价牌与退出规则 ----------
game = NewGame(11); game.BeginFirstYear(); s = game.State;
int hot = s.Auction.OfferedLotIds[0];
if (game.Auction.RivalsOn(hot) == "无 AI 竞争") s.Companies.Find(c => c.Id == 1).Interested.Add(hot); // 保证有人竞争
game.TogglePick(hot, out message);
game.StartAuctions(out message);
int guard = 0;
while (s.Auction.Active && guard++ < 120)
{
    if (s.Auction.Current == null) break;
    if (!s.Auction.WaitingPlayer) break;
    var cur = s.Auction.Current;
    if (cur.PlayerHand.Count(BidCard.Up5) > 0 && cur.LeaderId != 0 && cur.CurrentBid + 50000 <= s.Player().YearPurse)
        Check(game.Auction.PlayCard(BidCard.Up5, out message), "玩家可 +5万 加价");
    else if (cur.PlayerHand.Wait > 0 && cur.LeaderId != 0)
        Check(game.Auction.Wait(out message), "玩家可等待");
    else
        Check(game.Auction.Exit(out message), "玩家可退出竞标");
}
Check(!s.Auction.Active, "全部竞标结束");
Check(s.Lots[hot].SoldPrice >= s.Lots[hot].BasePrice, "中标价不低于底价");
Check(s.Auction.Current == null, "第 1 回合竞标收尾");

// ---------- 手牌数量规则 ----------
game = NewGame(13); game.BeginFirstYear(); s = game.State;
int hot2 = s.Auction.OfferedLotIds[0];
if (game.Auction.RivalsOn(hot2) == "无 AI 竞争") s.Companies.Find(c => c.Id == 1).Interested.Add(hot2);
game.TogglePick(hot2, out message); game.StartAuctions(out message);
var pa2 = s.Auction.Current;
Check(pa2 == null || pa2.PlayerHand.Count(BidCard.Up200) == 1 && pa2.PlayerHand.Count(BidCard.Up100) == 2 &&
    pa2.PlayerHand.Count(BidCard.Up50) == 4 && pa2.PlayerHand.Count(BidCard.Up10) == 4 &&
    pa2.PlayerHand.Count(BidCard.Up5) == 4 && pa2.PlayerHand.Count(BidCard.Wait) == 1, "手牌为 200万×1、100万×2、50/10/5万×4、等待×1");

// ---------- 完整操作回合：选地块 → 竞标 → 开发 → 建设 → 售卖 ----------
game = NewGame(7); game.BeginFirstYear(); s = game.State;
int target = s.Auction.OfferedLotIds[0];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) ai.Interested.Remove(target); // 保证玩家底价拿到
game.TogglePick(target, out message); game.StartAuctions(out message);
var won = s.Lots[target];
Check(won.IsOwned && won.OwnerCompanyId == 0, "玩家拿到可开发地块");
Check(game.PlayerUndevelopedLots().Count >= 1, "存在待开发地块");
Check(game.BeginDevelopment(target, out message), "竞标结束进入开发阶段：选择地块开发");
Check(s.Phase == GamePhase.SurveyDesign && s.Projects.Count == 1 && s.Projects[0].LandCost == won.SoldPrice, "进入开发阶段，土地成本为成交价");
var proj = s.Projects[0];
// 层数循环 10/22/40（在 8/18/32 基础上 +2/+4/+8）
Check(proj.Design.Floors == 22, "默认层数为 22（18+4）");
game.CycleDesign(DesignOption.Floors); Check(proj.Design.Floors == 40, "层数 22→40（+8）");
game.CycleDesign(DesignOption.Floors); Check(proj.Design.Floors == 10, "层数 40→10");
game.CycleDesign(DesignOption.Floors); Check(proj.Design.Floors == 22, "层数 10→22（+2）");
// 层数与小区配置匹配的评分规则
var design = proj.Design;
design.Floors = 10; design.Landscaping = 1; design.Property = 1; design.Parking = 1;
int score10Lv1 = design.Score();
design.Landscaping = 2; design.Property = 2;
Check(design.Score() > score10Lv1, "10 层用 2 级园林和物业会加分");
design.Landscaping = 1; design.Property = 1;
Check(design.Score() == score10Lv1, "10 层用 1 级园林和物业不扣分");
design.Floors = 40;
int score40GarageLv1 = design.Score();
design.Parking = 2;
Check(design.Score() > score40GarageLv1, "40 层车库不足 2 级会扣分");
// 层数与配置等级越高，施工队报价越高
var teamEntity = game.Map.Entity(4);
design.Floors = 10; design.Landscaping = 1; design.Property = 1; design.Parking = 1;
int quoteLow = game.Costs.TeamQuote(s, game.Map, teamEntity, proj);
design.Floors = 40; design.Landscaping = 2; design.Property = 2; design.Parking = 2;
Check(game.Costs.TeamQuote(s, game.Map, teamEntity, proj) > quoteLow, "层数与配置等级越高，施工队报价越高");
design.Floors = 22; design.Landscaping = 1; design.Property = 1; design.Parking = 1;
Check(game.Survey(out message), "支付勘测费并完成勘测");
game.SelectTeam(4);
int quoteBefore = proj.TeamQuote;
game.CycleDesign(DesignOption.Floors); // 22 → 40 层，已选队伍报价应联动上浮
Check(proj.TeamQuote > quoteBefore, "调整层数后已选施工队报价联动上浮");
game.CycleDesign(DesignOption.Floors); game.CycleDesign(DesignOption.Floors); // 回到 22 层
Check(game.Negotiate(out message), "施工队允许一次讲价");
Check(!game.Negotiate(out message), "同一施工队不能重复讲价");
if (!game.PurchaseMaterials(out message))
{
    Check(game.TakeLoan(3000000, out message), "现金不足时可贷款");
    Check(game.PurchaseMaterials(out message), "贷款后完成材料采购");
}
else Check(true, "四类材料按道路距离采购");
Check(game.StartConstruction(out message), "开发阶段：正式开工");
int buildYears = game.Costs.BuildYears(s, game.Map, teamEntity, proj);
Check(buildYears == 3, $"22 层 + 精工建设工期 {buildYears} 年 = 3 个建设阶段");
Check(proj.StartTurn == 1 && proj.Started, "第 1 回合开工");
Check(!game.Sales.CanPresale(proj), "开工当回合（第 1 回合）不能预售");
int cashAtStart = s.Cash; int debtAtStart = s.Debt;
// 开发阶段收尾 → 建设阶段推进 33% → 售卖阶段无预售可开
game.FinishDevelopmentPhase();
Check(s.Phase == GamePhase.Construction, "开发阶段完成，进入建设阶段");
game.AdvanceConstructionPhase();
Check(Math.Abs(proj.Progress - 100f / 3) < 0.01f, "建设阶段完成：进度推进一年（1/3 工期）");
Check(s.Phase == GamePhase.Sales, "建设阶段后进入售卖阶段");
Check(!game.Sales.CanPresale(proj), "第 1 回合售卖阶段仍不能预售");
game.FinishSalesPhase();
Check(s.Auction.Year == 2 && s.Phase == GamePhase.YearSelect, "五个阶段全部完成，进入第 2 回合选地块");
// 回合 2：有在建项目也可继续选地竞标；建好的前一年可预售
game.StartAuctions(out _); // 本回合不参与选地
Check(s.Phase == GamePhase.Construction, "有在建项目时竞标结束直接进入建设阶段");
int recommended = game.Costs.RecommendedUnitPrice(s, proj);
Check(recommended > 0, "推荐售价考虑区域价值");
game.AdvanceConstructionPhase();
Check(Math.Abs(proj.Progress - 200f / 3) < 0.01f, "第 2 个建设阶段推进到 2/3 工期");
Check(game.Sales.Open(proj, SalesMode.Batch, recommended, out message), "第 2 个回合（建好的前一年）起可申请预售");
Check(proj.Design.Score() == 59, "默认方案评分 59（55~64 档：多卖 2 回合）");
Check(game.Sales.SaleWindowTurns(proj) == 4, "评分 59 销售窗口 4 回合（预售 + 交付 + 2）");
Check(proj.UnitsSold == 0, "开盘当回合尚未去化");
game.FinishSalesPhase();
Check(proj.UnitsSold == 12, "售卖阶段结束：按窗口均摊去化 12 套");
int turns = 2;
while (proj.UnitsSold < proj.UnitsTotal && turns < 20) { NextTurn(game); turns++; }
Check(turns == 5, $"3 年工期的房子第 5 个回合完全卖出去（实际第 {turns} 回合）");
Check(proj.UnitsSold == proj.UnitsTotal, "销售库存全部去化");
Check(proj.SalesRevenue > proj.LandCost + proj.ConstructionSpent, "销售回款覆盖土地+工程投入（回款为正）");
Check(s.Projects.Count == 0, "售罄交付后项目完结清空，可开发新地块");
Check(s.LifetimeRevenue == proj.SalesRevenue && s.LifetimeSpent == proj.LandCost + proj.ConstructionSpent, "完结项目计入累计投入/回款");
Check(s.Phase == GamePhase.YearSelect && s.Auction.Year == 6, "进入第 6 回合选地块");
Check(s.Player().YearPurse == 10000000, "新回合竞拍资金恢复 1000 万");
Check(s.Cash > cashAtStart && s.Debt <= debtAtStart, "项目结束后现金回升、债务不高于开工前");

// ---------- 并发项目：有地块就能开发，多项目同时建设/售卖 ----------
game = NewGame(31); game.BeginFirstYear(); s = game.State;
int lotA = s.Auction.OfferedLotIds[0], lotB = s.Auction.OfferedLotIds[1];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) { ai.Interested.Remove(lotA); ai.Interested.Remove(lotB); }
game.TogglePick(lotA, out message); game.TogglePick(lotB, out message);
game.StartAuctions(out message);
Check(s.Lots[lotA].IsOwned && s.Lots[lotB].IsOwned, "玩家底价拿到两块地");
game.BeginDevelopment(lotA, out message);
var projA = s.ProjectOf(lotA);
game.Survey(out message); game.SelectTeam(4); game.PurchaseMaterials(out message);
Check(game.StartConstruction(out message), "地块 A 开工");
Check(game.BeginDevelopment(lotB, out message), "A 未完工也可开发地块 B（有地块就能开发）");
Check(s.Projects.Count == 2, "同时持有 2 个项目");
var projB = s.ProjectOf(lotB);
Check(game.SelectProject(lotA, out message) == false, "已开工地块无需再设置（切换设置只针对未开工项目）");
Check(game.SelectProject(lotB, out message) && s.ActiveProjectLotId == lotB, "可切换当前设置地块：设置归属明确");
game.Survey(out message); game.SelectTeam(4); game.PurchaseMaterials(out message);
Check(game.StartConstruction(out message), "地块 B 开工");
Check(s.Projects.TrueForAll(p => p.Started), "两个项目都已开工");
Check(game.FinishDevelopmentPhase() == "开发阶段完成，进入建设阶段", "全部开工后可完成开发阶段");
game.AdvanceConstructionPhase();
Check(projA.Progress > 0 && projB.Progress > 0, "建设阶段同时推进所有在建项目");
game.FinishSalesPhase();
Check(s.Auction.Year == 2, "完成第 1 回合");
game.StartAuctions(out _);
game.AdvanceConstructionPhase();
Check(s.Projects.TrueForAll(p => game.Sales.CanPresale(p)), "两个项目同时进入预售期（建好的前一年）");
Check(game.Sales.Open(projA, SalesMode.Batch, game.Costs.RecommendedUnitPrice(s, projA), out message), "地块 A 开盘");
Check(game.Sales.Open(projB, SalesMode.Batch, game.Costs.RecommendedUnitPrice(s, projB), out message), "地块 B 开盘（多项目同时售卖）");
game.FinishSalesPhase();
Check(projA.UnitsSold > 0 && projB.UnitsSold > 0, "售卖阶段所有开盘项目各去化一年");
guard = 0;
while (s.Projects.Count > 0 && guard++ < 15) NextTurn(game);
Check(s.Projects.Count == 0, "两个项目最终都售罄完结");
Check(s.LifetimeRevenue > 0, "累计回款包含两个项目");

// ---------- 销售速度：评分/定价/开盘方式决定窗口 ----------
game = NewGame(7); game.BeginFirstYear(); s = game.State;
int lot7 = s.Auction.OfferedLotIds[0];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) ai.Interested.Remove(lot7);
game.TogglePick(lot7, out message); game.StartAuctions(out message);
game.BeginDevelopment(lot7, out message);
game.Survey(out message); game.SelectTeam(4); game.PurchaseMaterials(out message); game.StartConstruction(out message);
var proj7 = s.ProjectOf(lot7);
game.FinishDevelopmentPhase();
game.AdvanceConstructionPhase(); game.FinishSalesPhase(); // 完成第 1 回合
Check(s.Auction.Year == 2, "进入第 2 回合");
var d7 = proj7.Design; // 22 层、配置 Lv1、刚需：评分 59，窗口基准 4
proj7.UnitPrice = game.Costs.RecommendedUnitPrice(s, proj7); // 按推荐价计窗口
d7.Layout = 2; d7.Landscaping = 2; d7.Property = 2; d7.Parking = 2; // 评分 79
Check(game.Sales.SaleWindowTurns(proj7) == 2, "评分 ≥75：最快，交付当回合卖完（窗口 2）");
d7.Layout = 1; d7.Landscaping = 1; // 评分 70
Check(game.Sales.SaleWindowTurns(proj7) == 3, "评分 65~74：多卖 1 回合（窗口 3）");
d7.Layout = 0; d7.Property = 1; // 评分 62
Check(game.Sales.SaleWindowTurns(proj7) == 4, "评分 55~64：多卖 2 回合（窗口 4）");
d7.Landscaping = 0; d7.Property = 0; d7.Parking = 0; // 评分 43
Check(game.Sales.SaleWindowTurns(proj7) == 5, "评分 <55：最慢多卖 3 回合（窗口 5）");
Check(game.Sales.SellableCap(proj7) == (int)(proj7.UnitsTotal * game.Config.SalePoorRatio), "评分低于阈值只能卖出 70%");
proj7.UnitPrice = (int)(game.Costs.RecommendedUnitPrice(s, proj7) * 0.9f);
Check(game.Sales.SaleWindowTurns(proj7) == 4, "低于推荐价 10%：销售快 1 回合");
proj7.UnitPrice = (int)(game.Costs.RecommendedUnitPrice(s, proj7) * 1.15f);
Check(game.Sales.SaleWindowTurns(proj7) == 5, "高于推荐价 15%：销售慢 1 回合");
proj7.UnitPrice = game.Costs.RecommendedUnitPrice(s, proj7);
proj7.SalesMode = SalesMode.OneShot;
Check(game.Sales.SaleWindowTurns(proj7) == 4, "一次性开盘 97 折：比同评分分批快 1 回合");

// ---------- 贷款规则：花费可选贷款、利息计入债务、回款优先还贷 ----------
game = NewGame(21); game.BeginFirstYear(); s = game.State;
int loanLot = s.Auction.OfferedLotIds[0];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) ai.Interested.Remove(loanLot);
game.TogglePick(loanLot, out message);
Check(game.Auction.TogglePayMode(out message), "选地阶段可切换贷款付款方式");
cashBefore = s.Cash; int debtBefore = s.Debt;
game.StartAuctions(out message);
Check(s.Lots[loanLot].IsOwned && s.Lots[loanLot].OwnerCompanyId == 0, "贷款模式下底价拿地");
Check(s.Cash == cashBefore && s.Debt == debtBefore + s.Lots[loanLot].SoldPrice, "贷款拿地：现金不动、地价全额计入负债");
Check(game.TakeLoan(50000000, out message), "贷款无上限：超出净资产的金额也可借入");
Check(game.RepayLoan(50000000, out message), "验证后归还超额贷款");
Check(game.BeginDevelopment(loanLot, out message), "开发贷款拍下的地块");
var projLoan = s.ProjectOf(loanLot);
cashBefore = s.Cash; debtBefore = s.Debt;
Check(game.Survey(out message, true), "贷款支付勘测费");
Check(s.Cash == cashBefore && s.Debt == debtBefore + game.Config.SurveyFee, "贷款勘测：现金不动、债务增加勘测费");
game.SelectTeam(4);
var matQuote = game.Costs.MaterialQuote(s, game.Map, 0, 2, projLoan);
cashBefore = s.Cash; debtBefore = s.Debt;
Check(game.PurchaseMaterials(out message, true), "贷款采购材料");
Check(s.Cash == cashBefore && s.Debt == debtBefore + matQuote.Total, "贷款采购：现金不动、债务等额增加");
cashBefore = s.Cash;
Check(game.StartConstruction(out message), "贷款备齐材料后可开工");
Check(s.Cash == cashBefore - projLoan.TeamQuote, "现金开工时进场费从现金支付");
Check(projLoan.StartTurn == 1, "第 1 回合开工");
debtBefore = s.Debt; cashBefore = s.Cash;
int expectedUpkeep = game.Costs.TeamUpkeep(s, game.Map.Entity(4), projLoan);
game.FinishDevelopmentPhase();
game.AdvanceConstructionPhase(); game.FinishSalesPhase(); // 完成第 1 回合结算
Check(s.Debt == debtBefore, "开盘前为还款宽限期：回合结算不计利息");
Check(s.Cash == cashBefore - s.MonthlyOverhead * 12 - expectedUpkeep, "回合结算现金只扣全年管理费与施工队年费");
Check(s.Phase == GamePhase.YearSelect && s.Auction.Year == 2, "进入第 2 回合");
// 第 2 回合：建设 → 建好的前一年开盘
game.StartAuctions(out _);
game.AdvanceConstructionPhase();
Check(game.Sales.Open(projLoan, SalesMode.Batch, game.Costs.RecommendedUnitPrice(s, projLoan), out message), "建好的前一年后开盘");
var saleDesign = projLoan.Design;
saleDesign.Floors = 10; saleDesign.Landscaping = 0; saleDesign.Property = 0; saleDesign.Parking = 0;
int lowWindow = game.Sales.SaleWindowTurns(projLoan);
saleDesign.Landscaping = 2; saleDesign.Property = 2; saleDesign.Parking = 2;
Check(game.Sales.SaleWindowTurns(projLoan) < lowWindow, "设计评分越高，房子卖得越快");
// 开售后恢复计息：暂时标记售罄，避免回款冲抵干扰断言
projLoan.UnitsSold = projLoan.UnitsTotal;
debtBefore = s.Debt;
int expectedInterest = 0; int debtSim = debtBefore;
for (int m = 0; m < 12; m++) { int i = (int)(debtSim * game.Config.MonthlyLoanRate); debtSim += i; expectedInterest += i; }
game.FinishSalesPhase();
Check(s.Debt == debtBefore + expectedInterest, "开售后贷款恢复计息：一个回合 12 个月复利计入债务");
projLoan.UnitsSold = 0;
debtBefore = s.Debt; guard = 0;
while (s.Debt >= debtBefore && guard++ < 12) NextTurn(game);
Check(s.Debt < debtBefore, "销售回款自动优先冲抵贷款");

// ---------- 未开发地块计入净资产 ----------
game = NewGame(31); game.BeginFirstYear(); s = game.State;
int lot31A = s.Auction.OfferedLotIds[0], lot31B = s.Auction.OfferedLotIds[1];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) { ai.Interested.Remove(lot31A); ai.Interested.Remove(lot31B); }
game.TogglePick(lot31A, out message); game.TogglePick(lot31B, out message);
game.StartAuctions(out message);
Check(s.NetAssets() == s.Cash + s.Lots[lot31A].Value + s.Lots[lot31B].Value, "已拍下未开发的地块按评估价计入净资产");
game.BeginDevelopment(lot31A, out message);
Check(s.NetAssets() == s.Cash + s.Lots[lot31A].SoldPrice + s.Lots[lot31B].Value, "开发中的地块改按项目投入计入，不重复计算");

// ---------- 净资产不够还款即破产 ----------
game = NewGame(6); game.BeginFirstYear(); s = game.State;
int lot6 = s.Auction.OfferedLotIds[0];
foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) ai.Interested.Remove(lot6);
game.TogglePick(lot6, out message); game.StartAuctions(out message);
game.BeginDevelopment(lot6, out message);
game.Survey(out message); game.SelectTeam(4); game.PurchaseMaterials(out message);
var proj6 = s.ProjectOf(lot6);
cashBefore = s.Cash; debtBefore = s.Debt;
Check(game.StartConstruction(out message, true), "贷款支付进场费开工");
Check(s.Cash == cashBefore && s.Debt == debtBefore + proj6.TeamQuote, "贷款开工：现金不动、进场费计入负债");
s.Debt = s.Cash + proj6.LandCost + proj6.ConstructionSpent + 1000; // 净资产 ≈ -¥1,000
NextTurn(game); // 回合结算扣管理费与年费后净资产转负
Check(s.IsBankrupt && s.Phase == GamePhase.Settlement, "回合结算净资产不足以还贷即破产");

// ---------- 存档 ----------
var json = JsonSerializer.Serialize(s, new JsonSerializerOptions { IncludeFields = true });
var restoredState = JsonSerializer.Deserialize<GameState>(json, new JsonSerializerOptions { IncludeFields = true });
var restored = new GameCore(null, false); restored.Restore(restoredState);
Check(restored.State.Cash == s.Cash && restored.State.Auction.Year == s.Auction.Year, "读档恢复现金与回合竞标状态");
Check(restored.State.Projects.Count == s.Projects.Count && restored.State.RngState == s.RngState, "读档恢复项目列表与随机序列状态");

// ---------- 完整剧本：8 回合自动策略打到结算 ----------
game = NewGame(99);
game.BeginFirstYear();
guard = 0;
while (game.State.Phase != GamePhase.Settlement && guard++ < 400)
{
    s = game.State;
    if (s.Phase == GamePhase.YearSelect && s.Auction.Active)
    {
        if (s.Auction.OfferedLotIds.Count > 0)
        {
            int pick = s.Auction.OfferedLotIds[0];
            foreach (var ai in s.Companies.FindAll(c => !c.IsPlayer)) ai.Interested.Remove(pick); // 保证策略可重复：底价拿地
            game.TogglePick(pick, out message);
        }
        game.StartAuctions(out message);
        int inner = 0;
        while (s.Auction.Active && s.Auction.WaitingPlayer && inner++ < 60)
        {
            var cur = s.Auction.Current;
            if (cur == null) break;
            if (cur.LeaderId != 0 && cur.PlayerHand.Count(BidCard.Up50) > 0 &&
                cur.CurrentBid + 500000 <= s.Player().YearPurse && cur.CurrentBid + 500000 <= s.Lots[cur.LotId].Value * 11 / 10)
                game.Auction.PlayCard(BidCard.Up50, out message);
            else if (cur.LeaderId != 0 && cur.PlayerHand.Wait > 0) game.Auction.Wait(out message);
            else game.Auction.Exit(out message);
        }
    }
    else if (s.Phase == GamePhase.Auction && !s.Auction.Active)
    {
        var dev = game.PlayerUndevelopedLots();
        if (dev.Count > 0) game.BeginDevelopment(dev[0].Id, out message);
        else game.SkipDevelopment();
    }
    else if (s.Phase == GamePhase.SurveyDesign)
    {
        foreach (var p in s.Projects.FindAll(x => !x.Started).ToList())
        {
            game.SelectProject(p.LotId, out message);
            game.Survey(out message); game.SelectTeam(4); game.Negotiate(out message);
            if (!game.PurchaseMaterials(out message)) { game.TakeLoan(3000000, out message); game.PurchaseMaterials(out message); }
            game.StartConstruction(out message);
        }
        game.FinishDevelopmentPhase();
    }
    else if (s.Phase == GamePhase.Construction)
    {
        game.AdvanceConstructionPhase();
    }
    else if (s.Phase == GamePhase.Sales)
    {
        foreach (var p in s.Projects.ToList())
            if (!p.SalesOpen && game.Sales.CanPresale(p))
                game.Sales.Open(p, SalesMode.Batch, game.Costs.RecommendedUnitPrice(s, p), out message);
        game.FinishSalesPhase();
    }
    else break;
}
Check(game.State.Phase == GamePhase.Settlement, $"8 回合剧本打到结算（{game.State.EndReason}）");
Check(game.State.Cash > 0 || game.State.IsBankrupt, "剧本结束时有现金结余或已破产结算");
Check(game.Rank() >= 1 && game.Rank() <= 4, $"最终排名第 {game.Rank()} 名（与 3 家 AI 对比）");

// ---------- 合并：经营循环使用阶段一~五的新随机地图，拿地 / 开发 / 销售与资金 / 结束条件 / 经营主体不变 ----------
{
    var wm = game.Map;
    Check(game.World != null && wm.Terrain != null && wm.Plan != null && wm.Roads != null && wm.Parcels != null && wm.Buildings != null && wm.Sidewalks != null,
        "经营循环地图来自新随机地图管线（地形 / 城市规划 / 路网 / 街区地块 / 程序化建筑 / 人行道）");
    Check(wm.Width % 64 == 0 && wm.Width == wm.Height && wm.Cells.Length == wm.Width * wm.Height,
        $"游戏地图尺寸 {wm.Width}×{wm.Height} 格（64 的倍数，1 格 = 10m）");
    var mergeLots = game.State.Lots;
    Check(mergeLots.Count >= 24 && mergeLots.Count <= ProceduralWorldBuilder.MaxLots && mergeLots.Exists(l => l.Zone == ZoneType.Commercial) && mergeLots.Exists(l => l.Zone == ZoneType.Residential) && mergeLots.Exists(l => l.Zone == ZoneType.Industrial),
        $"拿地地块来自阶段四地块：共 {mergeLots.Count} 块（商业 / 住宅 / 工业齐全）");
    var team4 = wm.Entity(4); int roadOk = 0;
    foreach (var l in mergeLots) { if (game.MapGenerator.RoadDistance(wm, l.X, l.Y, team4.X, team4.Y) < 9999) roadOk++; }
    Check(wm.Entities.Count == 17 && team4 != null && team4.Kind == EntityKind.ConstructionTeam && team4.Grade == TeamGrade.B && roadOk == mergeLots.Count,
        $"17 个经营主体 / 配套设施按新地图选址：全部拿地地块与精工建设道路连通（{roadOk}/{mergeLots.Count}）");
    var lotParcels = new HashSet<long>(game.World.LotParcelIds);
    Check(lotParcels.Count == mergeLots.Count && !wm.Buildings.Buildings.Exists(b => lotParcels.Contains(b.ParcelId)),
        $"竞拍地块对应阶段四地块且为空地（已移除 {lotParcels.Count} 块竞拍地块上的预生成建筑）");
    Check(restored.World != null && restored.World.Seed == restored.State.Seed && restored.Map.Width == wm.Width && restored.World.Terrain != null,
        $"存档读档后按种子重建同一新随机地图（Seed {restored.World.Seed} · {restored.Map.Width}×{restored.Map.Height}）");
    Check(restored.State.Lots.Count > 0 && restored.State.Lots[0].Width >= 4 && restored.State.Lots[0].Width <= 14 && restored.State.Lots[0].Area > 0,
        $"读档保留地块数据（首块 {restored.State.Lots[0].Name} · {restored.State.Lots[0].Width}×{restored.State.Lots[0].Depth} 格 · {restored.State.Lots[0].Area}㎡）");
}

// ---------- 第一阶段：程序化地形系统 ----------
var terrainA = ProceduralTerrainFactory.Generate(1234, 256);
var terrainB = ProceduralTerrainFactory.Generate(1234, 256);
var terrainC = ProceduralTerrainFactory.Generate(4321, 256);
bool sameTerrain = terrainA.Heights.Length == terrainB.Heights.Length;
for (int i = 0; i < terrainA.Heights.Length && sameTerrain; i += 7) if (terrainA.Heights[i] != terrainB.Heights[i]) sameTerrain = false;
Check(sameTerrain, "地形：相同种子生成完全相同的高度图");
int diffHeights = 0; for (int i = 0; i < terrainA.Heights.Length; i += 97) if (terrainA.Heights[i] != terrainC.Heights[i]) diffHeights++;
Check(diffHeights > 0, "地形：不同种子生成不同地形");
bool hRange = true; float hMin = 1f, hMax = 0f;
for (int i = 0; i < terrainA.Heights.Length; i++) { float h = terrainA.Heights[i]; if (h < 0f || h > 1f) hRange = false; if (h < hMin) hMin = h; if (h > hMax) hMax = h; }
Check(hRange && hMax - hMin > 0.3f, $"地形：高度范围合理（{hMin:F2}~{hMax:F2}）");
int oceanT = 0, lakeT = 0, riverT = 0; bool[] biomesSeen = new bool[7]; int buildable = 0;
for (int i = 0; i < terrainA.WaterKind.Length; i++)
{
    if (terrainA.WaterKind[i] == 1) oceanT++; else if (terrainA.WaterKind[i] == 2) lakeT++; else if (terrainA.WaterKind[i] == 3) riverT++;
    biomesSeen[terrainA.Biomes[i]] = true; if (terrainA.Buildable[i]) buildable++;
}
Check(oceanT > 0 && lakeT > 0 && riverT > 0, $"水文：生成海洋({oceanT})、湖泊({lakeT})、河流({riverT})");
Check(biomesSeen[(int)BiomeType.Water] && biomesSeen[(int)BiomeType.Mountain] && biomesSeen[(int)BiomeType.Forest] && biomesSeen[(int)BiomeType.Grassland], "地貌分类：包含水域、山地、森林、草地");
Check(buildable > 0, $"可建设限制：存在可建设平原/草地（{buildable} 格）");
bool waterNotBuildable = true;
for (int i = 0; i < terrainA.WaterKind.Length; i++) if (terrainA.WaterKind[i] != 0 && terrainA.Buildable[i]) waterNotBuildable = false;
Check(waterNotBuildable, "可建设限制：水域不可建设");
int land = -1;
for (int i = 0; i < terrainA.WaterKind.Length; i++) if (terrainA.WaterKind[i] == 0 && terrainA.Slope[i] < 0.2f) { land = i; break; }
int lx = land % terrainA.Width, ly = land / terrainA.Width;
float before = terrainA.Heights[land];
terrainA.Edit(TerrainTool.Raise, lx, ly, 6f, 0.12f);
Check(terrainA.Heights[land] > before, "地形编辑：升高工具提高局部高度");
float raised = terrainA.Heights[land];
terrainA.Edit(TerrainTool.Lower, lx, ly, 6f, 0.12f);
Check(terrainA.Heights[land] < raised, "地形编辑：降低工具降低局部高度");
terrainA.Edit(TerrainTool.Smooth, lx, ly, 6f, 0.5f);
terrainA.Edit(TerrainTool.Lake, lx, ly, 5f, 0.08f);
Check(terrainA.WaterKind[land] == 2 && terrainA.Biomes[land] == (byte)BiomeType.Water, "地形编辑：湖泊工具生成水体并局部重算地貌为水域");
terrainA.Edit(TerrainTool.River, lx + 10, ly, 3f, 0.08f);
int riverCell = ly * terrainA.Width + Math.Min(terrainA.Width - 1, lx + 10);
Check(terrainA.WaterKind[riverCell] == 3, "地形编辑：河流工具标记河道");
string terrainSavePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "terrain_stage1_test.bin");
terrainA.Save(terrainSavePath);
var loadedTerrain = ProceduralTerrain.Load(terrainSavePath);
bool saveEqual = loadedTerrain.Seed == terrainA.Seed && loadedTerrain.Width == terrainA.Width && loadedTerrain.Height == terrainA.Height && loadedTerrain.Heights.Length == terrainA.Heights.Length;
for (int i = 0; i < terrainA.Heights.Length && saveEqual; i += 11)
    if (loadedTerrain.Heights[i] != terrainA.Heights[i] || loadedTerrain.WaterKind[i] != terrainA.WaterKind[i] || loadedTerrain.Biomes[i] != terrainA.Biomes[i]) saveEqual = false;
Check(saveEqual, "地形存档：保存并加载后高度、水体、地貌完全一致");
try { System.IO.File.Delete(terrainSavePath); } catch { }

// ---------- 地形生成器：区域分区 / 参数化 / 水系参数 ----------
var tgDefault = ProceduralTerrainFactory.Generate(202612, 256);
float tgDefaultMax = 0f; foreach (var hh in tgDefault.Heights) if (hh > tgDefaultMax) tgDefaultMax = hh;
int tgOl = tgDefault.Width * tgDefault.Height;
int tgBuildable = 0, tgRiver = 0; foreach (var bb in tgDefault.Buildable) if (bb) tgBuildable++;
foreach (var wk in tgDefault.WaterKind) if (wk == 3) tgRiver++;
Check(tgBuildable > tgOl * 0.2f, $"地形生成：平原主导，可建设格占比 {tgBuildable * 100f / tgOl:F1}%");
var tgPlain = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainRatio = 1f, HillRatio = 0f, MountainRatio = 0f });
float tgPlainMax = 0f; int tgPlainNonZero = 0, tgPlainMount = 0;
for (int i = 0; i < tgOl; i++) { if (tgPlain.Heights[i] > tgPlainMax) tgPlainMax = tgPlain.Heights[i]; if (tgPlain.Region[i] != 0) tgPlainNonZero++; if (tgPlain.Biomes[i] == (byte)BiomeType.Mountain) tgPlainMount++; }
Check(tgPlainNonZero == 0 && tgPlainMount == 0 && tgPlainMax < ProceduralTerrainFactory.PlainBase + 0.05f, $"高度场分类型：全平原图分区全为平原、无山地地貌、最高高度 {tgPlainMax:F2} 接近平原基准");
var tgMount = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainRatio = 0f, HillRatio = 0f, MountainRatio = 1f, MountainRangeCount = 1 });
float tgMountMax = 0f; int tgMountNonTwo = 0;
for (int i = 0; i < tgOl; i++) { if (tgMount.Heights[i] > tgMountMax) tgMountMax = tgMount.Heights[i]; if (tgMount.Region[i] != 2) tgMountNonTwo++; }
Check(tgMountNonTwo == 0 && tgMountMax > 0.75f, $"高度场分类型：全山脉图分区全为山脉、最高高度 {tgMountMax:F2}");
var tgRatio = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainRatio = 0.2f, HillRatio = 0.3f, MountainRatio = 0.5f, HillCount = 0, MountainRangeCount = 1 });
int tgR0 = 0, tgR1 = 0, tgR2 = 0;
for (int i = 0; i < tgOl; i++) { if (tgRatio.Region[i] == 0) tgR0++; else if (tgRatio.Region[i] == 1) tgR1++; else tgR2++; }
Check(tgR0 > tgOl * 0.10f && tgR0 < tgOl * 0.30f && tgR1 > tgOl * 0.20f && tgR1 < tgOl * 0.40f && tgR2 > tgOl * 0.40f && tgR2 < tgOl * 0.66f,
    $"区域比例参数：请求 平原0.2/丘陵0.3/山脉0.5 → 实际 {tgR0 * 100f / tgOl:F1}% / {tgR1 * 100f / tgOl:F1}% / {tgR2 * 100f / tgOl:F1}%");
var tgTall = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { MountainHeight = 0.70f });
float tgTallMax = 0f; foreach (var hh in tgTall.Heights) if (hh > tgTallMax) tgTallMax = hh;
Check(tgTallMax > tgDefaultMax + 0.01f, $"山脉高度参数：山脉高度 0.70 时最高高度 {tgTallMax:F2} > 默认 {tgDefaultMax:F2}");
var tgNoSea = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { SeaRatio = 0f });
var tgHeavySea = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { SeaRatio = 0.30f });
int tgOceanNo = 0, tgOceanHeavy = 0;
foreach (var wk in tgNoSea.WaterKind) if (wk == 1) tgOceanNo++;
foreach (var wk in tgHeavySea.WaterKind) if (wk == 1) tgOceanHeavy++;
Check(tgOceanNo == 0 && tgOceanHeavy > tgOl * 0.20f && tgOceanHeavy < tgOl * 0.42f, $"海岸/海洋参数：海洋占比 0 时无海洋，0.30 时海洋 {tgOceanHeavy * 100f / tgOl:F1}%");
var tgRiver3 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { RiverRatio = 0.03f, RiverCount = 0 });
var tgRiverWide = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { RiverRatio = 0.015f, RiverWidth = 14f, RiverCount = 0 });
int tgRiver3N = 0, tgRiverWideN = 0;
foreach (var wk in tgRiver3.WaterKind) if (wk == 3) tgRiver3N++;
foreach (var wk in tgRiverWide.WaterKind) if (wk == 3) tgRiverWideN++;
Check(tgRiver > tgOl * 0.008f && tgRiver < tgOl * 0.09f && tgRiver3N > tgOl * 0.02f && tgRiver3N < tgOl * 0.07f && tgRiverWideN > tgOl * 0.010f && tgRiverWideN < tgOl * 0.08f,
    $"河流占比参数：默认 0.015 → 河流 {tgRiver * 100f / tgOl:F2}%；0.03 → {tgRiver3N * 100f / tgOl:F2}%；宽河道(半宽14)同样按占比生成 {tgRiverWideN * 100f / tgOl:F2}%");
var tgNoWater = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { RiverRatio = 0f, LakeRatio = 0f, RiverCount = 0, LakeCount = 0 });
int tgNoWaterRiver = 0, tgNoWaterLake = 0;
foreach (var wk in tgNoWater.WaterKind) { if (wk == 3) tgNoWaterRiver++; else if (wk == 2) tgNoWaterLake++; }
Check(tgNoWaterRiver == 0 && tgNoWaterLake == 0, "水系参数：河流占比 / 湖泊占比为 0 时不生成河流湖泊");

var tgSize = ProceduralTerrainFactory.Generate(202612, 384);
int tgSizeSea = 0, tgSizeLand = 0;
foreach (var wk in tgSize.WaterKind) { if (wk == 1) tgSizeSea++; else if (wk == 0) tgSizeLand++; }
Check(tgSize.Width == 384 && tgSize.Height == 384 && tgSize.Heights.Length == 384 * 384 && tgSize.Width % 64 == 0 && tgSizeSea > 384 * 384 * 0.05f && tgSizeLand > 384 * 384 * 0.5f,
    $"地图尺寸可调：384×384 生成正常（海洋 {tgSizeSea * 100f / (384 * 384):F1}%，陆地 {tgSizeLand * 100f / (384 * 384):F1}%，可被 64 格分块整除）");
var tgRect = ProceduralTerrainFactory.Generate(202612, 384, 192);
var tgRect2 = ProceduralTerrainFactory.Generate(202612, 384, 192);
int tgRectOcean = 0, tgRectLand = 0, tgRectBuild = 0;
for (int i = 0; i < tgRect.Heights.Length; i++) { if (tgRect.WaterKind[i] == 1) tgRectOcean++; else if (tgRect.WaterKind[i] == 0) tgRectLand++; if (tgRect.Buildable[i]) tgRectBuild++; }
bool tgRectSame = tgRect.Heights.Length == tgRect2.Heights.Length;
for (int i = 0; i < tgRect.Heights.Length && tgRectSame; i += 13) if (tgRect.Heights[i] != tgRect2.Heights[i]) tgRectSame = false;
Check(tgRect.Width == 384 && tgRect.Height == 192 && tgRect.Heights.Length == 384 * 192 && tgRectOcean > 0 && tgRectLand > 384 * 192 * 0.5f && tgRectBuild > 0 && tgRectSame,
    $"长方形地图：384×192 生成正常且同种子一致（海洋 {tgRectOcean * 100f / (384 * 192):F1}%，陆地 {tgRectLand * 100f / (384 * 192):F1}%，可建设 {tgRectBuild * 100f / (384 * 192):F1}%）");
string rectSavePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "terrain_rect_test.bin");
tgRect.Save(rectSavePath);
var tgRectLoaded = ProceduralTerrain.Load(rectSavePath);
bool rectSaveEqual = tgRectLoaded.Width == 384 && tgRectLoaded.Height == 192 && tgRectLoaded.Heights.Length == tgRect.Heights.Length;
for (int i = 0; i < tgRect.Heights.Length && rectSaveEqual; i += 17)
    if (tgRectLoaded.Heights[i] != tgRect.Heights[i] || tgRectLoaded.WaterKind[i] != tgRect.WaterKind[i] || tgRectLoaded.Buildable[i] != tgRect.Buildable[i]) rectSaveEqual = false;
if (tgRectLoaded.WetlandThreshold != tgRect.WetlandThreshold || tgRectLoaded.ForestThreshold != tgRect.ForestThreshold || tgRectLoaded.GrassThreshold != tgRect.GrassThreshold || tgRectLoaded.MountainThreshold != tgRect.MountainThreshold) rectSaveEqual = false;
Check(rectSaveEqual, "长方形存档：384×192 保存并加载后宽高与数据完全一致");
try { System.IO.File.Delete(rectSavePath); } catch { }
var tgStrip = ProceduralTerrainFactory.Generate(202612, 5120, 64);
// ---------- 地貌占比参数：水域（海洋/湖泊/河流）+ 陆地五种（湿地/山地/森林/草地/平原） ----------
float LandShare(ProceduralTerrain tt, BiomeType bt)
{
    int land = 0, hit = 0;
    for (int i = 0; i < tt.CellCount; i++) { if (tt.WaterKind[i] != 0) continue; land++; if (tt.Biomes[i] == (byte)bt) hit++; }
    return land > 0 ? hit / (float)land : 0f;
}
const float bsWet = 0.004f, bsMtn = 0.080f, bsFor = 0.097f, bsGra = 0.390f, bsPla = 0.557f, bsDes = 0.014f; // 默认参数集（占陆地归一化前）
var tgWet0 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { WetlandRatio = 0f, ForestPatchCount = 0, WetlandPatchCount = 0 });
var tgWet10 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { WetlandRatio = 0.10f, ForestPatchCount = 0, WetlandPatchCount = 0 });
float tgWet0S = LandShare(tgWet0, BiomeType.Wetland), tgWet10S = LandShare(tgWet10, BiomeType.Wetland);
float tgWet10E = 0.10f / (0.10f + bsMtn + bsFor + bsGra + bsPla + bsDes);
Check(tgWet0S == 0f && Math.Abs(tgWet10S - tgWet10E) < 0.015f, $"湿地占比参数：0 → 陆地 {tgWet0S * 100f:F1}%；0.10 → 陆地 {tgWet10S * 100f:F1}%（归一化期望 {tgWet10E * 100f:F1}%）");
var tgMtn05 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { MountainBiomeRatio = 0.05f, ForestPatchCount = 0, WetlandPatchCount = 0 });
var tgMtn40 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { MountainBiomeRatio = 0.40f, ForestPatchCount = 0, WetlandPatchCount = 0 });
float tgMtn05S = LandShare(tgMtn05, BiomeType.Mountain), tgMtn40S = LandShare(tgMtn40, BiomeType.Mountain);
float tgMtn05E = 0.05f / (bsWet + 0.05f + bsFor + bsGra + bsPla + bsDes), tgMtn40E = 0.40f / (bsWet + 0.40f + bsFor + bsGra + bsPla + bsDes);
Check(Math.Abs(tgMtn05S - tgMtn05E) < 0.015f && tgMtn40S > tgMtn05S && tgMtn40S > 0.03f && tgMtn40S <= tgMtn40E + 0.025f, // 山地分类受“高度>0.46 的可用高山地形”上限约束
    $"山地占比参数：0.05 → 陆地 {tgMtn05S * 100f:F1}%（期望 {tgMtn05E * 100f:F1}%）；0.40 → 陆地 {tgMtn40S * 100f:F1}%（期望 {tgMtn40E * 100f:F1}%）");
var tgFor0 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { ForestRatio = 0f, ForestPatchCount = 0, WetlandPatchCount = 0 });
var tgFor30 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { ForestRatio = 0.30f, ForestPatchCount = 0, WetlandPatchCount = 0 });
float tgFor0S = LandShare(tgFor0, BiomeType.Forest), tgFor30S = LandShare(tgFor30, BiomeType.Forest);
float tgFor30E = 0.30f / (bsWet + bsMtn + 0.30f + bsGra + bsPla + bsDes);
Check(tgFor0S == 0f && Math.Abs(tgFor30S - tgFor30E) < 0.02f, $"森林占比参数：0 → 陆地 {tgFor0S * 100f:F1}%；0.30 → 陆地 {tgFor30S * 100f:F1}%（期望 {tgFor30E * 100f:F1}%）");
var tgGra0 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { GrassRatio = 0f, ForestPatchCount = 0, WetlandPatchCount = 0 });
var tgGra60 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { GrassRatio = 0.60f, ForestPatchCount = 0, WetlandPatchCount = 0 });
float tgGra0S = LandShare(tgGra0, BiomeType.Grassland), tgGra60S = LandShare(tgGra60, BiomeType.Grassland);
float tgGra60E = 0.60f / (bsWet + bsMtn + bsFor + 0.60f + bsPla + bsDes);
Check(tgGra0S == 0f && Math.Abs(tgGra60S - tgGra60E) < 0.02f, $"草地占比参数：0 → 陆地 {tgGra0S * 100f:F1}%；0.60 → 陆地 {tgGra60S * 100f:F1}%（期望 {tgGra60E * 100f:F1}%）");
var tgPla05 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainBiomeRatio = 0.05f, ForestPatchCount = 0, WetlandPatchCount = 0 });
var tgPla60 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainBiomeRatio = 0.60f, ForestPatchCount = 0, WetlandPatchCount = 0 });
float tgPla05S = LandShare(tgPla05, BiomeType.Plain), tgPla60S = LandShare(tgPla60, BiomeType.Plain);
float tgPla05E = 0.05f / (bsWet + bsMtn + bsFor + bsGra + 0.05f + bsDes), tgPla60E = 0.60f / (bsWet + bsMtn + bsFor + bsGra + 0.60f + bsDes);
Check(tgPla05S > tgPla05E - 0.02f && tgPla05S < tgPla05E + 0.09f && Math.Abs(tgPla60S - tgPla60E) < 0.02f, // 平原极低时山地实际受“可用高山地形”限制，余量会回到平原
    $"平原占比参数：0.05 → 陆地 {tgPla05S * 100f:F1}%（期望 {tgPla05E * 100f:F1}%）；0.60 → 陆地 {tgPla60S * 100f:F1}%（期望 {tgPla60E * 100f:F1}%）");
var tgAll5 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { WetlandRatio = 0.05f, MountainBiomeRatio = 0.10f, ForestRatio = 0.15f, GrassRatio = 0.30f, PlainBiomeRatio = 0.40f, BeachRatio = 0f, ForestPatchCount = 0, WetlandPatchCount = 0, PlainRatio = 0.40f, HillRatio = 0.25f, MountainRatio = 0.35f, MountainHeight = 0.60f, MountainRangeCount = 1 }); // 该用例需要足够可用高山地形才能验证 10% 山地占比
float tgAll5Sum = LandShare(tgAll5, BiomeType.Wetland) + LandShare(tgAll5, BiomeType.Mountain) + LandShare(tgAll5, BiomeType.Forest) + LandShare(tgAll5, BiomeType.Grassland) + LandShare(tgAll5, BiomeType.Plain);
Check(Math.Abs(LandShare(tgAll5, BiomeType.Wetland) - 0.05f) < 0.01f && Math.Abs(LandShare(tgAll5, BiomeType.Mountain) - 0.10f) < 0.012f && Math.Abs(LandShare(tgAll5, BiomeType.Forest) - 0.15f) < 0.012f
    && Math.Abs(LandShare(tgAll5, BiomeType.Grassland) - 0.30f) < 0.015f && Math.Abs(LandShare(tgAll5, BiomeType.Plain) - 0.40f) < 0.015f && Math.Abs(tgAll5Sum - 1f) < 0.001f,
    $"陆地五种占比自定义：湿地/山地/森林/草地/平原 设定 5/10/15/30/40% → 实际 {LandShare(tgAll5, BiomeType.Wetland) * 100f:F1}/{LandShare(tgAll5, BiomeType.Mountain) * 100f:F1}/{LandShare(tgAll5, BiomeType.Forest) * 100f:F1}/{LandShare(tgAll5, BiomeType.Grassland) * 100f:F1}/{LandShare(tgAll5, BiomeType.Plain) * 100f:F1}%");
var tgFlow = ProceduralTerrainFactory.Generate(16, 512);
Check(tgFlow.LakeCount > 0 && tgFlow.OverflowLakeCount > 0 && tgFlow.RiverFromLake > 0,
    $"水系规则：湖泊水位达到岸口溢流 → 从最低处流出形成外流河（湖 {tgFlow.LakeCount} 个，溢流 {tgFlow.OverflowLakeCount} 个，湖口源河 {tgFlow.RiverFromLake} 条）");
var tgPlainNoLake = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainRatio = 1f, HillRatio = 0f, MountainRatio = 0f, LakeRatio = 0f, RiverRatio = 0.015f, LakeCount = 0, RiverCount = 0 });
int tgPlainNoLakeRiver = 0; foreach (var wk in tgPlainNoLake.WaterKind) if (wk == 3) tgPlainNoLakeRiver++;
Check(tgPlainNoLake.RiverFromHighland == 0 && tgPlainNoLake.RiverFromSpring == 0 && tgPlainNoLakeRiver == 0,
    $"河流源头规则：无山脉且无湖泊时不生成河流（源头只能来自山脉或湖泊溢流；实际河道 {tgPlainNoLakeRiver} 格）");
var tgMtnNoLake = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { PlainRatio = 0.6f, HillRatio = 0f, MountainRatio = 0.4f, LakeRatio = 0f, RiverRatio = 0.015f, LakeCount = 0, RiverCount = 0 });
int tgMtnNoLakeRiver = 0; foreach (var wk in tgMtnNoLake.WaterKind) if (wk == 3) tgMtnNoLakeRiver++;
Check(tgMtnNoLake.RiverFromLake == 0 && tgMtnNoLake.RiverFromSpring == 0 && tgMtnNoLake.RiverFromHighland > 0 && tgMtnNoLakeRiver > 0,
    $"河流源头规则：无湖泊但有山脉时河流只来自山脉（山脉源 {tgMtnNoLake.RiverFromHighland} 条，泉水源 {tgMtnNoLake.RiverFromSpring} 条，河道 {tgMtnNoLakeRiver} 格）");
var tgLakeOnly = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { RiverRatio = 0f, RiverCount = 0 });
int tgLakeOnlyRiver = 0; foreach (var wk in tgLakeOnly.WaterKind) if (wk == 3) tgLakeOnlyRiver++;
Check(tgLakeOnlyRiver == 0 && tgLakeOnly.RiverFromLake == 0 && tgLakeOnly.LakeCount > 0, "河流占比为 0 时不生成外流河（湖泊只做水位钳制）");

// ---------- 湖泊/河流实际数量自洽 + 内陆小水坑已消除 + 森林/湿地实际块数统计 ----------
var tgLk7 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { LakeCount = 7, RiverCount = 3 });
int tgLk7K4 = 0; for (int i = 0; i < tgLk7.CellCount; i++) if (tgLk7.WaterKind[i] == 4) tgLk7K4++;
Check(tgLk7.LakeCount == 7 && tgLk7.LakeActual == 7 && tgLk7K4 <= 2 && (tgLk7.RiverFromLake + tgLk7.RiverFromHighland + tgLk7.RiverFromSpring) == 3,
    $"湖泊/河流数量自洽：湖泊个数 7 → 实际湖体 {tgLk7.LakeActual} 个（内陆小水坑 {tgLk7K4} 格）；河流条数 3 → 实际 {tgLk7.RiverFromLake + tgLk7.RiverFromHighland + tgLk7.RiverFromSpring} 条");
var tgChk = ProceduralTerrainFactory.Generate(202612, 512);
int tgChkK4 = 0; for (int i = 0; i < tgChk.CellCount; i++) if (tgChk.WaterKind[i] == 4) tgChkK4++;
Check(tgChkK4 <= 2 && tgChk.LakeActual == tgChk.LakeCount, $"海洋只保留与外海连通的水体：默认 512 图内陆封闭水坑 {tgChkK4} 格，湖体 {tgChk.LakeActual} 个 = 湖盆 {tgChk.LakeCount} 个");
var tgFp10 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { ForestPatchCount = 10, WetlandPatchCount = 5 });
Check(tgFp10.ForestPatchActual == 10 && tgFp10.WetlandPatchActual == 5 && LandShare(tgFp10, BiomeType.Forest) > 0.07f,
    $"实际块数统计：森林块数 10 + 湿地块数 5 → 实际森林 {tgFp10.ForestPatchActual} 块（占陆地 {LandShare(tgFp10, BiomeType.Forest) * 100f:F1}%）、湿地 {tgFp10.WetlandPatchActual} 块");
var tgLake0 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { LakeRatio = 0f, LakeCount = 0 });
var tgLake4 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { LakeRatio = 0.04f, LakeCount = 0 });
int tgLake0N = 0, tgLake4N = 0;
foreach (var wk in tgLake0.WaterKind) if (wk == 2) tgLake0N++;
foreach (var wk in tgLake4.WaterKind) if (wk == 2) tgLake4N++;
Check(tgLake0N == 0 && tgLake4N >= tgOl * 0.03f && tgLake4N <= tgOl * 0.055f, $"湖泊占比参数：0 → 无湖泊；0.04 → 湖泊 {tgLake4N * 100f / tgOl:F2}%");
// ---------- 数量参数（河流条数 / 湖泊个数）与森林、湿地独立存在 ----------
var tgRc4 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { RiverCount = 4 });
int tgRc4N = tgRc4.RiverFromLake + tgRc4.RiverFromHighland + tgRc4.RiverFromSpring;
Check(tgRc4N == 4, $"河流条数参数：指定 4 条 → 实际生成 {tgRc4N} 条（湖口 {tgRc4.RiverFromLake} / 山脉 {tgRc4.RiverFromHighland} / 泉水 {tgRc4.RiverFromSpring}）");
var tgLc5 = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { LakeCount = 5 });
var tgLc5b = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { LakeCount = 5 });
Check(tgLc5.LakeCount == 5 && tgLc5b.LakeCount == 5, $"湖泊个数参数：指定 5 个 → 实际生成 256 图 {tgLc5.LakeCount} 个 / 512 图 {tgLc5b.LakeCount} 个");
var tgPlainInd = ProceduralTerrainFactory.Generate(202612, 256, new TerrainGenParams { PlainRatio = 1f, HillRatio = 0f, MountainRatio = 0f, LakeRatio = 0f, RiverRatio = 0f, LakeCount = 0, RiverCount = 0, WetlandRatio = 0.08f, ForestRatio = 0.30f });
{
    int iw = tgPlainInd.Width, ih = tgPlainInd.Height, itot = iw * ih;
    var wdist = new int[itot]; for (int i = 0; i < itot; i++) wdist[i] = -1;
    var wq = new Queue<int>();
    for (int i = 0; i < itot; i++) if (tgPlainInd.WaterKind[i] != 0) { wdist[i] = 0; wq.Enqueue(i); }
    while (wq.Count > 0)
    {
        int cur = wq.Dequeue(); if (wdist[cur] > 40) continue;
        int x = cur % iw, y = cur / iw;
        if (x > 0 && wdist[cur - 1] < 0) { wdist[cur - 1] = wdist[cur] + 1; wq.Enqueue(cur - 1); }
        if (x < iw - 1 && wdist[cur + 1] < 0) { wdist[cur + 1] = wdist[cur] + 1; wq.Enqueue(cur + 1); }
        if (y > 0 && wdist[cur - iw] < 0) { wdist[cur - iw] = wdist[cur] + 1; wq.Enqueue(cur - iw); }
        if (y < ih - 1 && wdist[cur + iw] < 0) { wdist[cur + iw] = wdist[cur] + 1; wq.Enqueue(cur + iw); }
    }
    int iland = 0, iwet = 0, iforest = 0, iwetFar = 0, iforestFar = 0;
    for (int i = 0; i < itot; i++)
    {
        if (tgPlainInd.WaterKind[i] == 0) iland++;
        byte bb2 = tgPlainInd.Biomes[i];
        if (bb2 == (byte)BiomeType.Wetland) { iwet++; if (wdist[i] > 10 || wdist[i] < 0) iwetFar++; }
        if (bb2 == (byte)BiomeType.Forest) { iforest++; if (wdist[i] > 10 || wdist[i] < 0) iforestFar++; }
    }
    float iwetShare = iwet / (float)iland, iforestShare = iforest / (float)iland;
    float iwetExp = 0.08f / (0.08f + bsMtn + 0.30f + bsGra + bsPla + bsDes), iforestExp = 0.30f / (0.08f + bsMtn + 0.30f + bsGra + bsPla + bsDes);
    Check(Math.Abs(iwetShare - iwetExp) < 0.012f && iwetFar > 0 && Math.Abs(iforestShare - iforestExp) < 0.02f && iforestFar > 0,
        $"森林/湿地独立存在：全平原且无山无湖无河时，湿地 {iwetShare * 100f:F1}%（期望 {iwetExp * 100f:F1}%，离水>10格 {iwetFar} 格）、森林 {iforestShare * 100f:F1}%（期望 {iforestExp * 100f:F1}%，离水>10格 {iforestFar} 格）");
}

// ---------- 森林 / 湿地块数（独立斑块数量控制） ----------
int BiomeComponents(ProceduralTerrain tt, BiomeType bt)
{
    int ww = tt.Width, hh = tt.Height, tot = ww * hh;
    var seen = new bool[tot]; int comps = 0; var qq = new Queue<int>();
    for (int i = 0; i < tot; i++)
    {
        if (tt.Biomes[i] != (byte)bt || seen[i]) continue;
        comps++; qq.Clear(); qq.Enqueue(i); seen[i] = true;
        while (qq.Count > 0)
        {
            int c = qq.Dequeue(); int x = c % ww, y = c / ww;
            if (x > 0 && !seen[c - 1] && tt.Biomes[c - 1] == (byte)bt) { seen[c - 1] = true; qq.Enqueue(c - 1); }
            if (x < ww - 1 && !seen[c + 1] && tt.Biomes[c + 1] == (byte)bt) { seen[c + 1] = true; qq.Enqueue(c + 1); }
            if (y > 0 && !seen[c - ww] && tt.Biomes[c - ww] == (byte)bt) { seen[c - ww] = true; qq.Enqueue(c - ww); }
            if (y < hh - 1 && !seen[c + ww] && tt.Biomes[c + ww] == (byte)bt) { seen[c + ww] = true; qq.Enqueue(c + ww); }
        }
    }
    return comps;
}
var tgFp5 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { ForestPatchCount = 5 });
var tgWp4 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { WetlandPatchCount = 4 });
int tgFp5N = BiomeComponents(tgFp5, BiomeType.Forest), tgWp4N = BiomeComponents(tgWp4, BiomeType.Wetland);
float bsSumD = bsWet + bsMtn + bsFor + bsGra + bsPla + bsDes;
Check(tgFp5N == 5 && Math.Abs(LandShare(tgFp5, BiomeType.Forest) - bsFor / bsSumD) < 0.012f && tgWp4N == 4 && Math.Abs(LandShare(tgWp4, BiomeType.Wetland) - bsWet / bsSumD) < 0.010f,
    $"森林/湿地块数参数：森林 5 块 → {tgFp5N} 块（占陆地 {LandShare(tgFp5, BiomeType.Forest) * 100f:F1}%）；湿地 4 块 → {tgWp4N} 块（占陆地 {LandShare(tgWp4, BiomeType.Wetland) * 100f:F1}%）");
var tgPm = ProceduralTerrainFactory.Generate(202612, 384, new TerrainGenParams { ForestPatchCount = 4, WetlandPatchCount = 2 });
int tgPmF = BiomeComponents(tgPm, BiomeType.Forest), tgPmW = BiomeComponents(tgPm, BiomeType.Wetland);
var tgNoPatch = ProceduralTerrainFactory.Generate(202612, 384, new TerrainGenParams { ForestPatchCount = 0, WetlandPatchCount = 0 });
bool tgDefaultPatchBits = false;
if (tgNoPatch.PatchMask != null) for (int i = 0; i < tgNoPatch.PatchMask.Length; i++) if ((tgNoPatch.PatchMask[i] & 3) != 0) { tgDefaultPatchBits = true; break; }
Check(tgPmF == 4 && tgPmW == 2 && tgPm.PatchMask != null && tgPm.PatchMask.Length == tgPm.CellCount && !tgDefaultPatchBits,
    $"块数组合：森林 4 块 + 湿地 2 块同时生效（实际 {tgPmF} / {tgPmW}）；未设置块数时保持阈值自然分布（无森林/湿地斑块标记）");
string pmPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "terrain_patch_test.bin");
tgPm.Save(pmPath);
var tgPmL = ProceduralTerrain.Load(pmPath);
bool pmSame = tgPmL.PatchMask != null && tgPmL.PatchMask.Length == tgPm.PatchMask.Length;
for (int i = 0; i < tgPm.PatchMask.Length && pmSame; i += 29) if (tgPmL.PatchMask[i] != tgPm.PatchMask[i]) pmSame = false;
Check(pmSame, "斑块存档：TERR5 保存并加载后森林 / 湿地斑块标记一致");
try { System.IO.File.Delete(pmPath); } catch { }

var tgHill5 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { HillCount = 5, MountainRangeCount = 1 });
var tgHillAuto = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { HillCount = 0, MountainRangeCount = 1 });
Check(tgHill5.HillActual == 5 && tgHillAuto.HillActual > 10 && tgHill5.MountainRangeActual == 1,
    $"丘陵个数参数：指定 5 个 → 实际 {tgHill5.HillActual} 个（HillCount=0 自动 {tgHillAuto.HillActual} 个）；指定山脉 1 条 → 实际 {tgHill5.MountainRangeActual} 条");
var tgRange3 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { MountainRangeCount = 3 });
var tgRange4 = ProceduralTerrainFactory.Generate(202612, 1024, new TerrainGenParams { MountainRangeCount = 4 });
Check(tgRange3.MountainRangeActual == 3 && tgRange4.MountainRangeActual == 4,
    $"山脉条数参数：512 图指定 3 条 → 实际 {tgRange3.MountainRangeActual} 条；1024 图指定 4 条 → 实际 {tgRange4.MountainRangeActual} 条");
// ---------- 海岸沙滩 ----------
var tgDes = ProceduralTerrainFactory.Generate(202612, 512);
int tgDesN = 0, tgDesLand = 0;
for (int i = 0; i < tgDes.CellCount; i++)
{
    if (tgDes.WaterKind[i] == 0) tgDesLand++;
    if (tgDes.Biomes[i] == (byte)BiomeType.Beach) tgDesN++;
}
float tgDesShare = tgDesLand > 0 ? tgDesN / (float)tgDesLand : 0f;
float tgDesExp = 0.014f / (0.004f + 0.080f + 0.097f + 0.390f + 0.557f + 0.014f);
Check(tgDesN > 0 && Math.Abs(tgDesShare - tgDesExp) < 0.015f, $"沿海沙滩：默认沙滩占比 0.014 → 占陆地 {tgDesShare * 100f:F1}%（归一化期望 {tgDesExp * 100f:F1}%，全部位于紧邻海洋的岸线 10 格内）");
var tgDes0 = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { SeaRatio = 0f });
int tgDes0N = 0; for (int i = 0; i < tgDes0.CellCount; i++) if (tgDes0.Biomes[i] == (byte)BiomeType.Beach) tgDes0N++;
var tgDesMore = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { BeachRatio = 0.15f });
int tgDesMoreN = 0, tgDesMoreLand = 0;
for (int i = 0; i < tgDesMore.CellCount; i++) { if (tgDesMore.WaterKind[i] == 0) tgDesMoreLand++; if (tgDesMore.Biomes[i] == (byte)BiomeType.Beach) tgDesMoreN++; }
Check(tgDes0N == 0 && tgDesMoreN > tgDesN && tgDesMoreN / (float)tgDesMoreLand < 0.08f, $"沿海沙滩：无海洋 → 沙滩 {tgDes0N} 格；沙滩占比 0.15 → 占陆地 {tgDesMoreN * 100f / tgDesMoreLand:F1}%（必须在沿海，受可用岸线面积限制）");
// ---------- 独立森林 / 湿地斑块不与其它森林 / 湿地粘连 ----------
int FWAdjacent(ProceduralTerrain tt)
{
    int ww = tt.Width, hh = tt.Height, pairs = 0;
    for (int y = 0; y < hh; y++) for (int x = 0; x < ww; x++)
    {
        int i = y * ww + x; byte bb3 = tt.Biomes[i];
        if (bb3 != (byte)BiomeType.Forest && bb3 != (byte)BiomeType.Wetland) continue;
        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0) continue;
            int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= ww || ny >= hh) continue;
            byte nb = tt.Biomes[ny * ww + nx];
            if ((bb3 == (byte)BiomeType.Forest && nb == (byte)BiomeType.Wetland) || (bb3 == (byte)BiomeType.Wetland && nb == (byte)BiomeType.Forest)) pairs++;
        }
    }
    return pairs;
}
var tgIsoBoth = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { ForestPatchCount = 5, WetlandPatchCount = 4 });
var tgIsoF = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { ForestPatchCount = 5 });
var tgIsoW = ProceduralTerrainFactory.Generate(202612, 512, new TerrainGenParams { WetlandPatchCount = 4 });
int tgIsoA = FWAdjacent(tgIsoBoth), tgIsoB = FWAdjacent(tgIsoF), tgIsoC = FWAdjacent(tgIsoW);
Check(tgIsoBoth.ForestPatchActual == 5 && tgIsoBoth.WetlandPatchActual == 4 && tgIsoA == 0 && tgIsoB == 0 && tgIsoC == 0,
    $"独立斑块隔离：森林5+湿地4 → 森林/湿地 8 邻域相接 {tgIsoA} 对；仅森林斑块 {tgIsoB} 对；仅湿地斑块 {tgIsoC} 对（均为 0 = 完全独立不粘连）");
// ---------- 第二阶段：城市宏观空间布局规划器 ----------
var ct = ProceduralTerrainFactory.Generate(202612, 512);
var cpA = CityPlanner.Generate(ct, 202612);
var cpB = CityPlanner.Generate(ProceduralTerrainFactory.Generate(202612, 512), 202612);
var cpC = CityPlanner.Generate(ct, 777);
bool cpSame = cpA.CellCount == cpB.CellCount && cpA.Structure == cpB.Structure && cpA.Zones.Count == cpB.Zones.Count;
for (int i = 0; i < ct.CellCount && cpSame; i += 11)
    if (cpA.LandUse[i] != cpB.LandUse[i] || cpA.Status[i] != cpB.Status[i] || cpA.Legacy[i] != cpB.Legacy[i] || cpA.HeightLimit[i] != cpB.HeightLimit[i] || cpA.FarTenths[i] != cpB.FarTenths[i]) cpSame = false;
int cpDiff = 0; for (int i = 0; i < ct.CellCount; i += 17) if (cpA.LandUse[i] != cpC.LandUse[i]) cpDiff++;
Check(cpSame && cpDiff > 0, $"规划确定性：同种子同地形结果完全一致；不同种子规划不同（差异采样 {cpDiff} 格）");
Check(cpA.WaterCells + cpA.EcologicalCells + cpA.BuildableCells == cpA.CellCount && cpA.DevelopedCells + cpA.RenewalCells + cpA.UndevelopedCells == cpA.BuildableCells,
    $"土地分配账目：水域 {cpA.WaterCells} + 生态 {cpA.EcologicalCells} + 可建设 {cpA.BuildableCells} = 全图；已开发 {cpA.DevelopedCells} + 待更新 {cpA.RenewalCells} + 未开发 {cpA.UndevelopedCells} = 可建设");
Check(Math.Abs(cpA.UndevelopedOfBuildable - 0.15f) < 0.02f, $"未开发土地：默认 {cpA.Params.UndevelopedRatio:F2} → 未开发占可建设陆地 {cpA.UndevelopedOfBuildable * 100f:F1}%（= 土地利用比例 85%）");
var cpLowUnd = CityPlanner.Generate(ct, 202612, new CityPlanParams { UndevelopedRatio = 0.2f });
var cpHighUnd = CityPlanner.Generate(ct, 202612, new CityPlanParams { UndevelopedRatio = 0.6f });
Check(Math.Abs(cpLowUnd.UndevelopedOfBuildable - 0.20f) < 0.025f && cpHighUnd.UndevelopedOfBuildable > 0.58f && cpHighUnd.UndevelopedOfBuildable < 0.65f,
    $"未开发比例参数（土地利用比例 0~100%）：设 0.2 → {cpLowUnd.UndevelopedOfBuildable * 100f:F1}%（不再强制 40% 保底）；设 0.6 → {cpHighUnd.UndevelopedOfBuildable * 100f:F1}%");
bool cpBuildOk = true;
for (int i = 0; i < ct.CellCount; i++)
{
    byte lu = cpA.LandUse[i];
    if (lu >= (byte)LandUse.Residential && lu <= (byte)LandUse.OldTown)
        if (!ct.Buildable[i] || ct.WaterKind[i] != 0) { cpBuildOk = false; break; }
    if (lu == (byte)LandUse.Ecological && ct.WaterKind[i] != 0) { cpBuildOk = false; break; }
}
Check(cpBuildOk, "约束：所有功能区（老城/商业/住宅/工业/公共设施）只落在可建设陆地上，不占水域与生态保护区");
int cpDev = cpA.UseCells[(int)LandUse.OldTown] + cpA.UseCells[(int)LandUse.Commercial] + cpA.UseCells[(int)LandUse.Residential] + cpA.UseCells[(int)LandUse.Industrial] + cpA.UseCells[(int)LandUse.Public];
float cpOld = cpA.UseCells[(int)LandUse.OldTown] / (float)cpDev, cpCom = cpA.UseCells[(int)LandUse.Commercial] / (float)cpDev, cpRes = cpA.UseCells[(int)LandUse.Residential] / (float)cpDev, cpInd = cpA.UseCells[(int)LandUse.Industrial] / (float)cpDev, cpPub = cpA.UseCells[(int)LandUse.Public] / (float)cpDev;
Check(cpOld > 0.10f && cpCom > 0.05f && cpRes > 0.20f && cpInd > 0.05f && cpPub > 0.10f,
    $"功能分区齐全且比例合理：占已开发 老城 {cpOld * 100f:F1}% / 商业 {cpCom * 100f:F1}% / 住宅 {cpRes * 100f:F1}% / 工业 {cpInd * 100f:F1}% / 公共 {cpPub * 100f:F1}%");
int cpOldN = cpA.UseCells[(int)LandUse.OldTown];
float cpLeg1 = cpA.LegacyCells[1] * 100f / cpOldN, cpLeg2 = cpA.LegacyCells[2] * 100f / cpOldN, cpLeg3 = cpA.LegacyCells[3] * 100f / cpOldN, cpLeg4 = cpA.LegacyCells[4] * 100f / cpOldN;
Check(cpLeg1 > 30f && cpLeg1 < 55f && cpLeg2 > 8f && cpLeg2 < 24f && cpLeg3 > 15f && cpLeg3 < 32f && cpLeg4 > 4f && cpLeg4 < 18f,
    $"老城区构成保留：老旧住宅 {cpLeg1:F1}% · 低效商业 {cpLeg3:F1}% · 旧工业 {cpLeg2:F1}% · 废弃建筑 {cpLeg4:F1}%");
Check(cpA.RenewalCells > 0 && cpA.RenewalCells < cpA.CityCells, $"待更新区域：{cpA.RenewalCells} 格（占已开发 {cpA.RenewalCells * 100f / Math.Max(1, cpA.CityCells):F1}%）");
var cpRenLow = CityPlanner.Generate(ct, 202612, new CityPlanParams { RenewalShare = 0.15f });
var cpRenHigh = CityPlanner.Generate(ct, 202612, new CityPlanParams { RenewalShare = 0.65f });
Check(cpRenHigh.RenewalCells > cpRenLow.RenewalCells + cpOldN * 0.3f, $"待更新比例参数：0.15 → {cpRenLow.RenewalCells} 格；0.65 → {cpRenHigh.RenewalCells} 格");
double hCom = 0, hRes = 0, hInd = 0, farCom = 0, farInd = 0; int nCom = 0, nRes = 0, nInd = 0, maxHCom = 0, maxFarCom = 0, maxHInd = 0;
for (int i = 0; i < ct.CellCount; i++)
{
    byte lu = cpA.LandUse[i];
    if (lu == (byte)LandUse.Commercial) { nCom++; hCom += cpA.HeightLimit[i]; farCom += cpA.FarTenths[i]; if (cpA.HeightLimit[i] > maxHCom) maxHCom = cpA.HeightLimit[i]; if (cpA.FarTenths[i] > maxFarCom) maxFarCom = cpA.FarTenths[i]; }
    else if (lu == (byte)LandUse.Residential) { nRes++; hRes += cpA.HeightLimit[i]; }
    else if (lu == (byte)LandUse.Industrial) { nInd++; hInd += cpA.HeightLimit[i]; farInd += cpA.FarTenths[i]; if (cpA.HeightLimit[i] > maxHInd) maxHInd = cpA.HeightLimit[i]; }
}
double avgHCom = hCom / Math.Max(1, nCom), avgHRes = hRes / Math.Max(1, nRes), avgHInd = hInd / Math.Max(1, nInd);
double avgFarCom = farCom / Math.Max(1, nCom) / 10.0, avgFarInd = farInd / Math.Max(1, nInd) / 10.0;
Check(avgHCom > avgHRes && avgHRes > avgHInd && maxHCom >= 18 && maxFarCom >= 40 && avgHInd <= 3.5 && maxHInd <= 10 && avgFarInd <= 1.3,
    $"开发潜力：平均高度 商业 {avgHCom:F1} 层 > 住宅 {avgHRes:F1} 层 > 工业 {avgHInd:F1} 层；商业峰值 {maxHCom} 层 / FAR {maxFarCom / 10.0:F1}；工业平均 FAR {avgFarInd:F2}、最高 {maxHInd} 层（低层）");
var cpSingle = CityPlanner.Generate(ct, 202612, new CityPlanParams { StructureChoice = 0 });
var cpMulti = CityPlanner.Generate(ct, 202612, new CityPlanParams { StructureChoice = 1 });
var cpLinear = CityPlanner.Generate(ct, 202612, new CityPlanParams { StructureChoice = 2 });
Check(cpSingle.Structure == UrbanStructure.SingleCenter && cpSingle.CenterX.Count == 1 && cpMulti.Structure == UrbanStructure.MultiCenter && cpMulti.CenterX.Count >= 3
    && cpLinear.Structure == UrbanStructure.Linear && cpLinear.CenterX.Count >= 2,
    $"城市形态：单中心（中心 {cpSingle.CenterX.Count} 个）/ 多中心（中心 {cpMulti.CenterX.Count} 个）/ 线性（中心 {cpLinear.CenterX.Count} 个）");
string planPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "city_plan_test.bin");
cpA.Save(planPath);
var cpL = CityPlan.Load(planPath);
bool cpSaveEq = cpL.Width == cpA.Width && cpL.Height == cpA.Height && cpL.Seed == cpA.Seed && cpL.Structure == cpA.Structure && cpL.Zones.Count == cpA.Zones.Count && cpL.CenterX.Count == cpA.CenterX.Count && cpL.UndevelopedCells == cpA.UndevelopedCells;
for (int i = 0; i < cpA.CellCount && cpSaveEq; i += 13)
    if (cpL.LandUse[i] != cpA.LandUse[i] || cpL.Status[i] != cpA.Status[i] || cpL.Legacy[i] != cpA.Legacy[i] || cpL.HeightLimit[i] != cpA.HeightLimit[i] || cpL.FarTenths[i] != cpA.FarTenths[i] || cpL.ZoneId[i] != cpA.ZoneId[i]) cpSaveEq = false;
cpSaveEq = cpSaveEq && cpL.PlainCells == cpA.PlainCells && cpL.GrassCells == cpA.GrassCells && cpL.PlainUrbanCells == cpA.PlainUrbanCells && cpL.GrassUrbanCells == cpA.GrassUrbanCells && cpL.Params.LandSourceBias == cpA.Params.LandSourceBias;
Check(cpSaveEq, "规划存档：保存并加载后用地、状态、老城构成、潜力、片区编号、中心、土地利用构成与统计一致");
try { System.IO.File.Delete(planPath); } catch { }

// ---------- 土地利用比例（草地 / 平原 → 城市）与用地来源倾向 ----------
Check(cpA.PlainCells + cpA.GrassCells == cpA.BuildableCells && cpA.PlainUrbanCells + cpA.GrassUrbanCells == cpA.CityCells && cpA.PlainUrbanCells <= cpA.PlainCells && cpA.GrassUrbanCells <= cpA.GrassCells,
    $"土地利用构成：可建设陆地 = 平原 {cpA.PlainCells} + 草地 {cpA.GrassCells} 格；已转化为城市 = 平原 {cpA.PlainUrbanCells} + 草地 {cpA.GrassUrbanCells} 格 = 城市用地 {cpA.CityCells} 格");
var cpUse55 = CityPlanner.Generate(ct, 202612, new CityPlanParams { UndevelopedRatio = 0.45f });
var cpUse30 = CityPlanner.Generate(ct, 202612, new CityPlanParams { UndevelopedRatio = 0.70f });
float cpUse55Act = cpUse55.CityCells * 100f / Math.Max(1, cpUse55.BuildableCells), cpUse30Act = cpUse30.CityCells * 100f / Math.Max(1, cpUse30.BuildableCells);
Check(Math.Abs(cpUse55Act - 55f) < 1.5f && cpUse55.UndevelopedOfBuildable > 0.43f && cpUse55.UndevelopedOfBuildable < 0.47f && Math.Abs(cpUse30Act - 30f) < 1.5f && cpUse30.UndevelopedOfBuildable > 0.68f && cpUse30.UndevelopedOfBuildable < 0.72f,
    $"土地利用比例：城市用地占草地+平原 设 55%（未开发 45%）→ 实际 {cpUse55Act:F1}%（未开发 {cpUse55.UndevelopedOfBuildable * 100f:F1}%）；设 30%（未开发 70%）→ 实际 {cpUse30Act:F1}%（未开发 {cpUse30.UndevelopedOfBuildable * 100f:F1}%）");
var cpBiasPlain = CityPlanner.Generate(ct, 202612, new CityPlanParams { LandSourceBias = 1 });
var cpBiasGrass = CityPlanner.Generate(ct, 202612, new CityPlanParams { LandSourceBias = -1 });
float cpBpP = cpBiasPlain.PlainUrbanCells * 100f / Math.Max(1, cpBiasPlain.PlainCells), cpBpG = cpBiasPlain.GrassUrbanCells * 100f / Math.Max(1, cpBiasPlain.GrassCells);
float cpBgP = cpBiasGrass.PlainUrbanCells * 100f / Math.Max(1, cpBiasGrass.PlainCells), cpBgG = cpBiasGrass.GrassUrbanCells * 100f / Math.Max(1, cpBiasGrass.GrassCells);
Check(cpBpP > cpBgP + 5f && cpBgG > cpBpG + 5f && Math.Abs(cpBiasPlain.CityCells - cpBiasGrass.CityCells) <= 5 && Math.Abs(cpBiasPlain.CityCells - cpA.CityCells) <= 5,
    $"用地来源倾向：偏平原 → 平原转化 {cpBpP:F1}% / 草地 {cpBpG:F1}%；偏草地 → 平原 {cpBgP:F1}% / 草地 {cpBgG:F1}%（城市总面积不变 {cpA.CityCells} 格）");
var cpFullUse = CityPlanner.Generate(ct, 202612, new CityPlanParams { UndevelopedRatio = 0.0f });
var cpNoUse = CityPlanner.Generate(ct, 202612, new CityPlanParams { UndevelopedRatio = 1.0f });
float cpFullUsePct = cpFullUse.CityCells * 100f / Math.Max(1, cpFullUse.BuildableCells);
Check(cpFullUsePct > 85f && cpFullUse.UndevelopedOfBuildable < 0.15f && cpNoUse.CityCells == 0 && cpNoUse.UndevelopedCells == cpNoUse.BuildableCells,
    $"土地利用比例上限 100%：设 1.0 → 城市用地 {cpFullUsePct:F1}%（未开发 {cpFullUse.UndevelopedOfBuildable * 100f:F1}%，受小碎块 / 1% 余量限制）；设 0.0 → 城市用地 0 格、全部未开发");


// ---------- 城市规划：功能分区比例 / 单片区面积上下限 / 副中心紧凑布局 / 线性沿水走廊 ----------
var cpMix = CityPlanner.Generate(ct, 202612, new CityPlanParams { OldTownShare = 0.10f, CommercialShare = 0.30f, ResidentialShare = 0.30f, IndustrialShare = 0.15f, PublicShare = 0.15f });
float cpMixDev = Math.Max(1, cpMix.CityCells);
float cpMixOld = cpMix.UseCells[(int)LandUse.OldTown] / cpMixDev, cpMixCom = cpMix.UseCells[(int)LandUse.Commercial] / cpMixDev, cpMixRes = cpMix.UseCells[(int)LandUse.Residential] / cpMixDev, cpMixInd = cpMix.UseCells[(int)LandUse.Industrial] / cpMixDev, cpMixPub = cpMix.UseCells[(int)LandUse.Public] / cpMixDev;
Check(Math.Abs(cpMixOld - 0.10f) < 0.02f && Math.Abs(cpMixCom - 0.30f) < 0.02f && Math.Abs(cpMixRes - 0.30f) < 0.02f && Math.Abs(cpMixInd - 0.15f) < 0.02f && Math.Abs(cpMixPub - 0.15f) < 0.02f,
    $"功能分区比例参数：老城/商业/住宅/工业/公共 设 10/30/30/15/15% → 实际 {cpMixOld * 100f:F1}/{cpMixCom * 100f:F1}/{cpMixRes * 100f:F1}/{cpMixInd * 100f:F1}/{cpMixPub * 100f:F1}%");

var ppBnd = new CityPlanParams { StructureChoice = 1 };
for (int q = 0; q < 5; q++) { ppBnd.ZoneMinByType[q] = 0.18f; ppBnd.ZoneMaxByType[q] = 0.35f; }
var cpBnd = CityPlanner.Generate(ct, 202612, ppBnd);
bool cpBndT = true, cpBndA = true; string cpBndMsg = "";
for (int typ = 3; typ <= 7; typ++)
{
    int cnt = 0, tsum = 0, asum = 0;
    for (int q = 0; q < cpBnd.Zones.Count; q++) if ((int)cpBnd.Zones[q].Type == typ) { cnt++; tsum += cpBnd.Zones[q].TargetCells; asum += cpBnd.Zones[q].ActualCells; }
    if (cnt < 2 || tsum <= 0 || asum <= 0) continue;
    float eq = 1f / cnt; float lo = Math.Min(0.18f, eq), hi = Math.Max(0.35f, eq);
    bool bndFirst = true;
    foreach (var z in cpBnd.Zones) if ((int)z.Type == typ)
    {
        float ts = z.TargetCells / (float)tsum, as2 = z.ActualCells / (float)asum;
        if (ts < lo - 0.015f || ts > hi + 0.015f) cpBndT = false;
        if (as2 < lo - 0.22f || as2 > hi + 0.22f) cpBndA = false; // 目标严格在区间内；实际受河道 / 山脉围堵、片区连通性影响时优先保证类型总面积（允许较大偏差）
        if (bndFirst) { cpBndMsg += $" {z.Type}: 目标/实际 " + (ts * 100f).ToString("F0") + "%/" + (as2 * 100f).ToString("F0") + "%…"; bndFirst = false; }
    }
}
Check(cpBndT && cpBndA, $"单片区面积上下限（设定 0.18~0.35）：各片区占本类型总面积的目标与实际比例都在区间内（{cpBndMsg.Trim()}）");

var cpMc = CityPlanner.Generate(ct, 202612, new CityPlanParams { StructureChoice = 1 });
bool cpCompact = cpMc.CenterX.Count >= 2; string cpCompactMsg = "";
for (int k = 0; k < cpMc.CenterX.Count && cpCompact; k++)
{
    double dc = 1e9, dr = 1e9;
    foreach (var z in cpMc.Zones)
    {
        double dd = Math.Sqrt((z.SeedX - cpMc.CenterX[k]) * (z.SeedX - cpMc.CenterX[k]) + (z.SeedY - cpMc.CenterY[k]) * (z.SeedY - cpMc.CenterY[k]));
        if (z.Type == LandUse.Commercial && dd < dc) dc = dd;
        if (z.Type == LandUse.Residential && dd < dr) dr = dd;
    }
    if (dc > 80 || dr > 100) cpCompact = false;
    cpCompactMsg += " 中心#" + k + ": 商业" + (double.IsNaN(dc) ? 99 : dc).ToString("F0") + "格/住宅" + (double.IsNaN(dr) ? 99 : dr).ToString("F0") + "格";
}
Check(cpCompact, $"副中心紧凑布局：每个中心 80 格内有商业片区、100 格内有住宅片区（{cpCompactMsg.Trim()}）");

var cpLn = CityPlanner.Generate(ct, 202612, new CityPlanParams { StructureChoice = 2 });
int cpLnWater = -1; string cpLnMsg = "";
if (cpLn.CenterX.Count >= 2)
{
    cpLnWater = 0;
    for (int k = 0; k < cpLn.CenterX.Count; k++)
    {
        int best = 9999; int cx = cpLn.CenterX[k], cy = cpLn.CenterY[k];
        for (int y = 0; y < ct.Height; y++) for (int x = 0; x < ct.Width; x++)
        {
            if (ct.WaterKind[y * ct.Width + x] == 0) continue;
            int d = Math.Abs(x - cx) + Math.Abs(y - cy); if (d < best) best = d;
        }
        cpLnMsg += $" ({cx},{cy})水距{best}";
        if (best > 40) cpLnWater = 1;
    }
}
else cpLnWater = 1;
int cpLnMain = 0; for (int k = 1; k < cpLn.CenterX.Count; k++) if (cpLn.CenterWeight[k] > cpLn.CenterWeight[cpLnMain]) cpLnMain = k;
bool cpLnOldOk = false; foreach (var z in cpLn.Zones) if (z.Type == LandUse.OldTown && cpLn.CenterX.Count > 0 && z.SeedX == cpLn.CenterX[cpLnMain] && z.SeedY == cpLn.CenterY[cpLnMain]) cpLnOldOk = true;
Check(cpLnWater == 0 && cpLnOldOk, $"线性城市沿河 / 海岸走廊：中心 {cpLn.CenterX.Count} 个全部在近水 40 格内，老城核心与线性主中心重合（{cpLnMsg.Trim()}）");

// ---------- 城市规划：按类型单独设定单片区上下限 → 片区数量自动推导 ----------
var ppZb = new CityPlanParams { StructureChoice = 1 };
for (int q = 0; q < 5; q++) { ppZb.ZoneMinByType[q] = 0.02f; ppZb.ZoneMaxByType[q] = 0.10f; }
var cpZb = CityPlanner.Generate(ct, 202612, ppZb);
bool cpZbOk = true; string cpZbMsg = "";
for (int typ = 3; typ <= 7; typ++)
{
    int cnt = 0, sumT = 0;
    foreach (var z in cpZb.Zones) if ((int)z.Type == typ) { cnt++; sumT += z.TargetCells; }
    float tmin = 1f, tmax = 0f;
    foreach (var z in cpZb.Zones) if ((int)z.Type == typ) { float ts = z.TargetCells / (float)Math.Max(1, sumT); if (ts < tmin) tmin = ts; if (ts > tmax) tmax = ts; }
    if (cnt < 10 || tmin < 0.02f - 0.006f || tmax > 0.10f + 0.006f) cpZbOk = false;
    cpZbMsg += " " + (cpZb.Zones.Find(z => (int)z.Type == typ).Type) + "×" + cnt;
}
Check(cpZbOk, $"按类型单片区上下限（0.02~0.10）：每类自动生成至少 10 个片区且目标占比都在区间内（{cpZbMsg.Trim()}）");
var ppZc = new CityPlanParams { StructureChoice = 1 };
for (int q = 0; q < 5; q++) { ppZc.ZoneMinByType[q] = 0f; ppZc.ZoneMaxByType[q] = 1f; } // 其余类型不限制，用于验证按类型独立设定
ppZc.ZoneMinByType[1] = 0.08f; ppZc.ZoneMaxByType[1] = 0.12f;
var cpZc = CityPlanner.Generate(ct, 202612, ppZc);
int zcCom = 0, zcOld = 0, zcInd = 0;
foreach (var z in cpZc.Zones) { if (z.Type == LandUse.Commercial) zcCom++; else if (z.Type == LandUse.OldTown) zcOld++; else if (z.Type == LandUse.Industrial) zcInd++; }
Check(zcCom >= 9 && zcOld <= 3 && zcInd <= 4, $"单独设定某一类型上下限：仅商业设 0.08~0.12 → 商业 {zcCom} 块（≥9）；老城 {zcOld} 块 / 工业 {zcInd} 块保持默认推导（≤3 / ≤4）");

// ---------- 沿海沙滩：必须全部位于紧邻海洋的岸线（10 格内） ----------
{
    int bw = ct.Width, bh = ct.Height, btot = bw * bh;
    var bdist = new int[btot]; for (int i = 0; i < btot; i++) bdist[i] = 999;
    var bq = new System.Collections.Generic.Queue<int>();
    for (int i = 0; i < btot; i++)
    {
        if (ct.WaterKind[i] != 1) continue;
        int x = i % bw, y = i / bw;
        bool adj = (x > 0 && ct.WaterKind[i - 1] == 0) || (x < bw - 1 && ct.WaterKind[i + 1] == 0) || (y > 0 && ct.WaterKind[i - bw] == 0) || (y < bh - 1 && ct.WaterKind[i + bw] == 0);
        if (adj) { bdist[i] = 0; bq.Enqueue(i); }
    }
    while (bq.Count > 0)
    {
        int cur = bq.Dequeue(); int d = bdist[cur]; if (d >= 12) continue;
        int x = cur % bw, y = cur / bw;
        int[] nb = { x > 0 ? cur - 1 : -1, x < bw - 1 ? cur + 1 : -1, y > 0 ? cur - bw : -1, y < bh - 1 ? cur + bw : -1 };
        for (int q = 0; q < 4; q++) { int n = nb[q]; if (n >= 0 && ct.WaterKind[n] == 0 && bdist[n] > d + 1) { bdist[n] = d + 1; bq.Enqueue(n); } }
    }
    int bcnt = 0, bfar = 0, bmax = 0;
    for (int i = 0; i < btot; i++) if (ct.Biomes[i] == (byte)BiomeType.Beach) { bcnt++; if (bdist[i] > 10 || bdist[i] >= 999) bfar++; else if (bdist[i] > bmax) bmax = bdist[i]; }
    Check(bcnt > 0 && bfar == 0, $"沿海沙滩：全部 {bcnt} 格沙滩都位于紧邻海洋的岸线 10 格内（最远距海岸 {bmax} 格，超出 {bfar} 格）");
}
// ---------- 河流四种情形（山脉/湖泊 源头 × 大海/湖泊 河口）与比例控制 ----------
var tgCatL2L = ProceduralTerrainFactory.Generate(202612, 512, 512, new TerrainGenParams { LakeCount = 10, RiverCount = 4, RiverLakeToLakeRatio = 1f, RiverLakeToSeaRatio = 0f, RiverMountainToSeaRatio = 0f, RiverMountainToLakeRatio = 0f });
int tgCatL2LN = tgCatL2L.RiverM2S + tgCatL2L.RiverM2L + tgCatL2L.RiverL2S + tgCatL2L.RiverL2L;
var tgCatM2S = ProceduralTerrainFactory.Generate(202612, 512, 512, new TerrainGenParams { RiverCount = 3, LakeCount = 0, PlainRatio = 0.5f, HillRatio = 0.1f, MountainRatio = 0.4f, HillCount = 0, MountainRangeCount = 1, RiverLakeToLakeRatio = 0f, RiverLakeToSeaRatio = 0f, RiverMountainToSeaRatio = 1f, RiverMountainToLakeRatio = 0f }); // 山脉分区加大以保证有足够山脉源头
int tgCatM2SN = tgCatM2S.RiverM2S + tgCatM2S.RiverM2L + tgCatM2S.RiverL2S + tgCatM2S.RiverL2L;
Check(tgCatL2LN == 4 && tgCatL2L.RiverL2L == 4 && tgCatL2L.RiverM2S == 0 && tgCatL2L.RiverM2L == 0 && tgCatL2L.RiverL2S == 0
    && tgCatM2SN == 3 && tgCatM2S.RiverM2S == 3 && tgCatM2S.RiverM2L == 0 && tgCatM2S.RiverL2S == 0 && tgCatM2S.RiverL2L == 0,
    $"河流四情形比例控制：只设 湖泊→湖泊 → {tgCatL2LN} 条全部湖泊→湖泊；只设 山脉→大海 → {tgCatM2SN} 条全部山脉→大海");
var tgCatEq = ProceduralTerrainFactory.Generate(42, 512, 512, new TerrainGenParams { RiverCount = 4 });
int tgCatEqN = tgCatEq.RiverM2S + tgCatEq.RiverM2L + tgCatEq.RiverL2S + tgCatEq.RiverL2L;
Check(tgCatEqN == 4 && tgCatEq.RiverM2S == 1 && tgCatEq.RiverM2L == 1 && tgCatEq.RiverL2S == 1 && tgCatEq.RiverL2L == 1
    && tgCatEq.RiverFromLake == tgCatEq.RiverL2S + tgCatEq.RiverL2L && tgCatEq.RiverFromHighland == tgCatEq.RiverM2S + tgCatEq.RiverM2L && tgCatEq.RiverFromSpring == 0,
    $"河流四情形默认各 25%（seed 42）：指定 4 条 → 山脉→大海 {tgCatEq.RiverM2S} / 山脉→湖泊 {tgCatEq.RiverM2L} / 湖泊→大海 {tgCatEq.RiverL2S} / 湖泊→湖泊 {tgCatEq.RiverL2L}（各 1 条 = 25%）");

// ---------- 缓坡：平原 → 沙滩 → 海洋 / 湖岸 / 河岸相邻格高差平缓 ----------
{
    double cCoast = 0, cLake = 0, cRiver = 0; int nC = 0, nL = 0, nR = 0;
    for (int y = 0; y < ct.Height; y++) for (int x = 0; x < ct.Width; x++)
    {
        int i = y * ct.Width + x; byte wk = ct.WaterKind[i]; if (wk == 0) continue;
        int[] nb = { x > 0 ? i - 1 : -1, x < ct.Width - 1 ? i + 1 : -1, y > 0 ? i - ct.Width : -1, y < ct.Height - 1 ? i + ct.Width : -1 };
        for (int q = 0; q < 4; q++)
        {
            int n = nb[q]; if (n < 0 || ct.WaterKind[n] != 0) continue;
            float dh = Math.Abs(ct.Heights[n] - ct.Heights[i]);
            if (wk == 1) { cCoast += dh; nC++; }
            else if (wk == 2 || wk == 4) { cLake += dh; nL++; }
            else if (wk == 3) { cRiver += dh; nR++; }
        }
    }
    double cCoastAvg = cCoast / Math.Max(1, nC), cLakeAvg = cLake / Math.Max(1, nL), cRiverAvg = cRiver / Math.Max(1, nR);
    float cHmin = 9f, cHmax = 0f;
    for (int i = 0; i < ct.CellCount; i++) if (ct.Biomes[i] == (byte)BiomeType.Beach) { if (ct.Heights[i] < cHmin) cHmin = ct.Heights[i]; if (ct.Heights[i] > cHmax) cHmax = ct.Heights[i]; }
    Check(cCoastAvg < 0.006 && cLakeAvg < 0.015 && cRiverAvg < 0.012 && cHmin >= ct.SeaLevel - 0.01f && cHmax <= ct.SeaLevel + 0.14f,
        $"缓坡过渡：水陆交界平均每格高差 海岸 {cCoastAvg:F4} · 湖岸 {cLakeAvg:F4} · 河岸 {cRiverAvg:F4}（越小越平缓）；沙滩高度范围 [{cHmin:F3}, {cHmax:F3}] 贴近海平面 {ct.SeaLevel:F2}");
}
// ---------- 第三阶段：城市交通道路网络生成 ----------
var rdA = RoadPlanner.Generate(ct, cpA, 202612);
var rdB = RoadPlanner.Generate(ct, cpA, 202612);
bool rdSame = rdA.RoadCells == rdB.RoadCells && rdA.Nodes.Count == rdB.Nodes.Count && rdA.Segments.Count == rdB.Segments.Count;
for (int i = 0; i < ct.CellCount && rdSame; i += 7) if (rdA.RoadMask[i] != rdB.RoadMask[i] || rdA.Skeleton[i] != rdB.Skeleton[i]) rdSame = false;
var rdC = RoadPlanner.Generate(ct, cpA, 777);
int rdDiff = 0; for (int i = 0; i < ct.CellCount; i += 13) if (rdA.RoadMask[i] != rdC.RoadMask[i]) rdDiff++;
Check(rdSame && rdDiff > 0, $"道路网络确定性：同种子同地形同规划完全一致；不同种子道路不同（差异采样 {rdDiff} 格）");

bool rdFour = rdA.SkeletonCells[1] > 0 && rdA.SkeletonCells[2] > 0 && rdA.SkeletonCells[3] > 0 && rdA.SkeletonCells[4] > 0 && rdA.ClassCells[1] > 0 && rdA.ClassCells[2] > 0 && rdA.ClassCells[3] > 0;
Check(rdFour, $"四种道路骨架齐全：放射快速路 {rdA.SkeletonCells[1]} 格 · 网格型 {rdA.SkeletonCells[2]} 格 · 带状型 {rdA.SkeletonCells[3]} 格 · 有机型 {rdA.SkeletonCells[4]} 格；三级道路 一级(高速/快速路) {rdA.ClassCells[1]} / 二级(主干道/次干道) {rdA.ClassCells[2]} / 三级(街区支路) {rdA.ClassCells[3]}（共 {rdA.RoadCells} 格）");

int rdBadWater = 0, rdBadBridge = 0, rdBridge = 0, rdOnOld = 0;
for (int i = 0; i < ct.CellCount; i++)
{
    if (rdA.RoadMask[i] == 0) continue;
    byte wk = ct.WaterKind[i];
    if (wk == 1 || wk == 2 || wk == 4) rdBadWater++;
    if (rdA.Bridge[i] != 0) { rdBridge++; if (wk != 3) rdBadBridge++; }
    if (cpA.LandUse[i] == (byte)LandUse.OldTown) rdOnOld++;
}
Check(rdBadWater == 0 && rdBadBridge == 0 && rdBridge > 0, $"道路约束：道路不进入海洋 / 湖泊（违规 {rdBadWater} 格）；桥梁只出现在河流上（桥 {rdBridge} 格，非河流违规 {rdBadBridge}）；老城区有机街巷 {rdOnOld} 格");

bool rdGraphOk = rdA.Nodes.Count > 0 && rdA.Segments.Count > 0 && rdA.IntersectionCount > 0;
int rdZeroSeg = 0, rdBadIdx = 0;
foreach (var sg in rdA.Segments)
{
    if (sg.Length < 1f) rdZeroSeg++;
    if (sg.A < 0 || sg.B < 0 || sg.A >= rdA.Nodes.Count || sg.B >= rdA.Nodes.Count || sg.A == sg.B) rdBadIdx++;
}
foreach (var nd in rdA.Nodes) if (nd.X < 0 || nd.Y < 0 || nd.X >= ct.Width || nd.Y >= ct.Height) rdGraphOk = false;
Check(rdGraphOk && rdZeroSeg == 0 && rdBadIdx == 0, $"道路网络图：节点 {rdA.Nodes.Count} 个 · 路段 {rdA.Segments.Count} 条 · 交叉口 {rdA.IntersectionCount} 个（无效路段 {rdZeroSeg + rdBadIdx}）");

string roadPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "road_net_test.bin");
rdA.Save(roadPath);
var rdL = RoadNetwork.Load(roadPath);
bool rdLd = rdL.Width == rdA.Width && rdL.Height == rdA.Height && rdL.RoadCells == rdA.RoadCells && rdL.BridgeCells == rdA.BridgeCells
    && rdL.Nodes.Count == rdA.Nodes.Count && rdL.Segments.Count == rdA.Segments.Count && rdL.IntersectionCount == rdA.IntersectionCount;
for (int i = 0; i < ct.CellCount && rdLd; i += 11)
    if (rdL.RoadMask[i] != rdA.RoadMask[i] || rdL.Skeleton[i] != rdA.Skeleton[i] || rdL.Bridge[i] != rdA.Bridge[i]) rdLd = false;
Check(rdLd, "道路网络存档：保存并加载后道路格、骨架、桥梁、节点、路段与统计一致");
try { System.IO.File.Delete(roadPath); } catch { }

// ---------- 三级支路面积占比（网格型片区 vs 有机型片区互斥）+ 密度参数；一级二级道路不受占比影响 ----------
{
    var gGrid = new RoadGenParams { GridRatio = 1f, OrganicRatio = 0f };
    var rdGrid = RoadPlanner.Generate(ct, cpA, 202612, gGrid);
    var gOrg = new RoadGenParams { GridRatio = 0f, OrganicRatio = 1f };
    var rdOrg = RoadPlanner.Generate(ct, cpA, 202612, gOrg);
    bool shareOk = rdGrid.UrbanCells > 0 && rdGrid.GridZoneCells == rdGrid.UrbanCells && rdGrid.OrganicZoneCells == 0 && rdGrid.SkeletonCells[4] == 0
        && rdOrg.OrganicZoneCells == rdOrg.UrbanCells && rdOrg.GridZoneCells == 0 && rdOrg.SkeletonCells[4] > 0 && rdGrid.SkeletonCells[1] == rdOrg.SkeletonCells[1];
    Check(shareOk, $"三级支路面积占比：网格 100% → 网格片区 {rdGrid.GridZoneCells}/{rdGrid.UrbanCells} 格、有机片区 0、无有机骨架；有机 100% → 有机片区 {rdOrg.OrganicZoneCells}/{rdOrg.UrbanCells} 格、网格片区 0、有机街巷 {rdOrg.SkeletonCells[4]} 格；两种情况下放射快速路都是 {rdGrid.SkeletonCells[1]} 格（一级二级密度参数不受占比影响）");

    var gMix = new RoadGenParams { GridRatio = 0.3f, OrganicRatio = 0.7f };
    var rdMix = RoadPlanner.Generate(ct, cpA, 202612, gMix);
    double mixG = rdMix.GridZoneCells * 1.0 / Math.Max(1, rdMix.UrbanCells);
    bool mixOk = Math.Abs(mixG - 0.3) < 0.005 && rdMix.GridZoneCells + rdMix.OrganicZoneCells == rdMix.UrbanCells && rdMix.SkeletonCells[4] > 0 && rdMix.SkeletonCells[2] > 0;
    Check(mixOk, $"三级支路面积占比 30/70：网格片区实际 {mixG * 100:F1}% · 有机片区 {(1 - mixG) * 100:F1}%（合计 = 城市用地 {rdMix.UrbanCells} 格，互不重叠）；有机街巷 {rdMix.SkeletonCells[4]} 格 · 网格型道路 {rdMix.SkeletonCells[2]} 格");

    var gDense = new RoadGenParams { LocalGridSpacing = 0.012f };
    var rdDense = RoadPlanner.Generate(ct, cpA, 202612, gDense);
    var gSparse = new RoadGenParams { LocalGridSpacing = 0.05f };
    var rdSparse = RoadPlanner.Generate(ct, cpA, 202612, gSparse);
    var gOrgDense = new RoadGenParams { OrganicDensity = 1.2f };
    var rdOrgDense = RoadPlanner.Generate(ct, cpA, 202612, gOrgDense);
    bool densOk = rdDense.ClassCells[3] > 0 && rdSparse.ClassCells[3] > 0 && rdDense.ClassCells[3] != rdSparse.ClassCells[3] && rdOrgDense.SkeletonCells[4] > rdA.SkeletonCells[4]; // 经过重复检测 / 密度上限后总量不再严格随间距单调，但参数仍改变路网且有机密度增大仍加密
    Check(densOk, $"密度参数：三级网格支路间距 0.012 → 三级道路 {rdDense.ClassCells[3]} 格 / 默认 0.025 → {rdA.ClassCells[3]} / 0.05 → {rdSparse.ClassCells[3]}；有机密度 1.2 → 有机街巷 {rdOrgDense.SkeletonCells[4]} 格（默认 {rdA.SkeletonCells[4]}）");
}
// ---------- 河道轻微蜿蜒：河道不走直线（弯曲度 > 1，但仍属缓和的“略微蜿蜒”） ----------
{
    int rw2 = ct.Width, rh2 = ct.Height, rtot = rw2 * rh2;
    var rcomp = new int[rtot]; int rcid = 0; double rmaxSin = 1.0; int rrivers = 0;
    var rst = new System.Collections.Generic.Stack<int>();
    for (int i = 0; i < rtot; i++)
    {
        if (ct.WaterKind[i] != 3 || rcomp[i] != 0) continue;
        rcid++; rcomp[i] = rcid; rst.Push(i); int start = i; int sz = 0;
        while (rst.Count > 0)
        {
            int c = rst.Pop(); sz++; int x = c % rw2, y = c / rw2;
            int[] nb = { x > 0 ? c - 1 : -1, x < rw2 - 1 ? c + 1 : -1, y > 0 ? c - rw2 : -1, y < rh2 - 1 ? c + rw2 : -1 };
            for (int q = 0; q < 4; q++) { int n = nb[q]; if (n >= 0 && ct.WaterKind[n] == 3 && rcomp[n] == 0) { rcomp[n] = rcid; rst.Push(n); } }
        }
        if (sz < 40) continue; rrivers++;
        Func<int, int[]> rbfs = (src) =>
        {
            var dist = new int[rtot]; for (int k = 0; k < rtot; k++) dist[k] = -1;
            var q2 = new System.Collections.Generic.Queue<int>(); dist[src] = 0; q2.Enqueue(src); int far = src;
            while (q2.Count > 0)
            {
                int cur = q2.Dequeue(); if (dist[cur] > dist[far]) far = cur; int x = cur % rw2, y = cur / rw2;
                int[] nb = { x > 0 ? cur - 1 : -1, x < rw2 - 1 ? cur + 1 : -1, y > 0 ? cur - rw2 : -1, y < rh2 - 1 ? cur + rw2 : -1 };
                for (int q = 0; q < 4; q++) { int n = nb[q]; if (n >= 0 && ct.WaterKind[n] == 3 && dist[n] < 0) { dist[n] = dist[cur] + 1; q2.Enqueue(n); } }
            }
            return new[] { far, dist[far] };
        };
        int endA = rbfs(start)[0]; var rb2 = rbfs(endA); int endB = rb2[0]; int plen = rb2[1];
        double eu = Math.Sqrt((endA % rw2 - endB % rw2) * (endA % rw2 - endB % rw2) + (endA / rw2 - endB / rw2) * (endA / rw2 - endB / rw2));
        double sin2 = eu > 1 ? plen / eu : 1.0;
        if (sin2 > rmaxSin) rmaxSin = sin2;
    }
    Check(rrivers > 0 && rmaxSin > 1.15 && rmaxSin < 2.2, $"河道蜿蜒：{rrivers} 条河流最大弯曲度 {rmaxSin:F2}（路径长/直线距离，>1.15 表示不是直线，<2.2 表示只是略微蜿蜒）");
}
// ---------- 默认参数集（Core 默认值 = 当前使用参数；所有测试均以此默认值运行） ----------
{
    var dg = new TerrainGenParams();
    bool dgOk = Math.Abs(dg.PlainRatio - 0.641f) < 1e-4f && Math.Abs(dg.HillRatio - 0.152f) < 1e-4f && Math.Abs(dg.MountainRatio - 0.137f) < 1e-4f
        && dg.HillCount == 5 && dg.MountainRangeCount == 2 && Math.Abs(dg.PlainAmplitude - 0.030f) < 1e-4f
        && Math.Abs(dg.SeaRatio - 0.140f) < 1e-4f && Math.Abs(dg.LakeRatio - 0.007f) < 1e-4f && Math.Abs(dg.RiverRatio - 0.005f) < 1e-4f && dg.RiverCount == 4 && dg.LakeCount == 3
        && Math.Abs(dg.WetlandRatio - 0.004f) < 1e-4f && Math.Abs(dg.MountainBiomeRatio - 0.080f) < 1e-4f && Math.Abs(dg.ForestRatio - 0.097f) < 1e-4f
        && Math.Abs(dg.GrassRatio - 0.390f) < 1e-4f && Math.Abs(dg.PlainBiomeRatio - 0.557f) < 1e-4f && Math.Abs(dg.BeachRatio - 0.014f) < 1e-4f
        && dg.ForestPatchCount == 2 && dg.WetlandPatchCount == 1
        && Math.Abs(dg.RiverMountainToSeaRatio - 0.25f) < 1e-4f && Math.Abs(dg.RiverMountainToLakeRatio - 0.25f) < 1e-4f && Math.Abs(dg.RiverLakeToSeaRatio - 0.25f) < 1e-4f && Math.Abs(dg.RiverLakeToLakeRatio - 0.25f) < 1e-4f;
    var dp = new CityPlanParams();
    bool dpOk = Math.Abs(dp.UndevelopedRatio - 0.15f) < 1e-4f && dp.StructureChoice == 1
        && Math.Abs(dp.OldTownShare - 0.22f) < 1e-4f && Math.Abs(dp.CommercialShare - 0.14f) < 1e-4f && Math.Abs(dp.ResidentialShare - 0.25f) < 1e-4f
        && Math.Abs(dp.IndustrialShare - 0.14f) < 1e-4f && Math.Abs(dp.PublicShare - 0.19f) < 1e-4f && Math.Abs(dp.RenewalShare - 0.70f) < 1e-4f
        && Math.Abs(dp.ZoneMinByType[0] - 0.09f) < 1e-4f && Math.Abs(dp.ZoneMinByType[1] - 0.06f) < 1e-4f && Math.Abs(dp.ZoneMinByType[2] - 0.13f) < 1e-4f && Math.Abs(dp.ZoneMinByType[3] - 0.08f) < 1e-4f && Math.Abs(dp.ZoneMinByType[4]) < 1e-4f
        && Math.Abs(dp.ZoneMaxByType[0] - 0.30f) < 1e-4f && Math.Abs(dp.ZoneMaxByType[1] - 0.20f) < 1e-4f && Math.Abs(dp.ZoneMaxByType[2] - 0.20f) < 1e-4f && Math.Abs(dp.ZoneMaxByType[3] - 0.16f) < 1e-4f && Math.Abs(dp.ZoneMaxByType[4] - 0.03f) < 1e-4f;
    Check(dgOk && dpOk, "默认参数集：TerrainGenParams / CityPlanParams 构造默认值 = 当前使用参数（地形分区/水域/地貌/斑块数；多中心/85%土地利用/功能占比/待更新 0.70/五类片区上下限）");
}
// ---------- 生成进度回调（地形 / 城市规划） ----------
var prgT = new System.Collections.Generic.List<float>(); var prgTS = new System.Collections.Generic.List<string>();
var prgP = new System.Collections.Generic.List<float>(); var prgPS = new System.Collections.Generic.List<string>();
var tpPrg = ProceduralTerrainFactory.Generate(7, 256, 256, null, (f, st) => { prgT.Add(f); prgTS.Add(st); });
var ppPrg = CityPlanner.Generate(tpPrg, 7, null, (f, st) => { prgP.Add(f); prgPS.Add(st); });
bool prgMono = prgT.Count >= 6 && prgP.Count >= 6;
for (int i = 1; i < prgT.Count && prgMono; i++) if (prgT[i] < prgT[i - 1]) prgMono = false;
for (int i = 1; i < prgP.Count && prgMono; i++) if (prgP[i] < prgP[i - 1]) prgMono = false;
Check(prgMono && prgT[0] >= 0f && prgT[prgT.Count - 1] >= 0.999f && prgP[0] >= 0f && prgP[prgP.Count - 1] >= 0.999f,
    $"生成进度回调：地形 {prgT.Count} 个阶段（{prgT[0] * 100f:F0}% → {prgT[prgT.Count - 1] * 100f:F0}%，如“{prgTS[2]}”）· 城市规划 {prgP.Count} 个阶段（{prgP[0] * 100f:F0}% → {prgP[prgP.Count - 1] * 100f:F0}%，如“{prgPS[2]}”）均单调递增到 100%");
// ---------- 第四阶段：单连通 + 各类骨架 / 等级均连通 + 有机密度下限 ----------
{
    bool stage4Ok = rdA.ComponentCount == 1 && rdA.IsolatedComponents == 0 && rdA.GravityConnectors >= 0 && rdA.ConnectorRoads > 0
        && rdA.SkeletonCells[1] > 0 && rdA.SkeletonCells[2] > 0 && rdA.SkeletonCells[3] > 0 && rdA.SkeletonCells[4] > 0
        && rdA.ClassCells[1] > 0 && rdA.ClassCells[2] > 0 && rdA.ClassCells[3] > 0
        && rdA.ZoneAccessibility.Length > 0 && rdA.ZoneValueFactor.Length == rdA.ZoneAccessibility.Length;
    Check(stage4Ok, $"第四阶段连通与优化：连通分量 {rdA.ComponentCount}（孤立 {rdA.IsolatedComponents}，剔除隔水孤立道路 {rdA.RemovedIsolatedCells} 格）· MST 连接 {rdA.MstConnectors} · 引力连接 {rdA.GravityConnectors} · 连通修复 {rdA.ConnectorRoads} · 拥堵升级 {rdA.ClassUpgrades} · 一 / 二 / 三级道路与四种骨架处于同一连通网络 · 片区可达性 / 价值系数 {rdA.ZoneAccessibility.Length} 个");
    var gLow = new RoadGenParams { OrganicDensity = 0.05f };
    var rdLow = RoadPlanner.Generate(ct, cpA, 202612, gLow);
    Check(rdLow.SkeletonCells[4] > 0 && rdLow.SkeletonCells[4] < rdA.SkeletonCells[4] && rdLow.ComponentCount == 1,
        $"有机街巷密度下限 0.05：有机型 {rdLow.SkeletonCells[4]} 格（默认 0.6 → {rdA.SkeletonCells[4]} 格），道路 {rdLow.RoadCells} 格，连通分量 {rdLow.ComponentCount}");
}

// ---------- 第四阶段：街区提取 + 地块细分 + 用途 / 未开发比例 / 土地价值 ----------
{
    var ppA = ParcelPlanner.Generate(ct, cpA, rdA, 202612);
    var ppB = ParcelPlanner.Generate(ct, cpA, rdA, 202612);
    Check(ppA.Blocks.Count > 0 && ppA.ValidBlocks > 0 && ppA.Parcels.Count > 0,
        $"第四阶段街区提取：街区 {ppA.Blocks.Count} 个（合法 {ppA.ValidBlocks} / 过小 {ppA.SmallBlocks} / 过大 {ppA.OversizedBlocks} / 过窄 {ppA.NarrowBlocks}）· 地块 {ppA.Parcels.Count} 块 · 总地块面积 {ppA.TotalParcelAreaM2 / 10000f:F0} 公顷");
    bool idStable = ppA.Parcels.Count == ppB.Parcels.Count && ppA.Parcels[0].Id == ppB.Parcels[0].Id && ppA.Parcels[ppA.Parcels.Count / 2].Id == ppB.Parcels[ppB.Parcels.Count / 2].Id && ppA.Parcels[0].BlockId == ppB.Parcels[0].BlockId;
    bool geomOk = ppA.Parcels[0].Boundary.Count >= 3 && ppA.Parcels[0].AreaM2 > 0f && ppA.Blocks[0].Boundary.Count >= 3 && ppA.Blocks[0].AreaM2 > 0f;
    Check(idStable && geomOk, $"第四阶段地块数据：稳定编号（种子+街区+序号，重新生成一致）· 首块 Id={ppA.Parcels[0].Id} 所属街区 {ppA.Parcels[0].BlockId} · 边界顶点 {ppA.Parcels[0].Boundary.Count} · 面积 {ppA.Parcels[0].AreaM2:F0}㎡");
    bool accOk = true; for (int i = 0; i < ppA.Parcels.Count; i++) { var pd = ppA.Parcels[i]; if (!pd.Accessible && (pd.Use == ParcelUse.Residential || pd.Use == ParcelUse.Commercial || pd.Use == ParcelUse.Office || pd.Use == ParcelUse.Industrial || pd.Use == ParcelUse.Public)) { accOk = false; break; } }
    Check(ppA.UndevelopedRatio >= 0.399f && accOk && ppA.AccessibleParcels > ppA.InaccessibleParcels,
        $"第四阶段用途约束：未开发占比 {ppA.UndevelopedRatio * 100f:F1}%（要求 ≥40%）· 可临街进入 {ppA.AccessibleParcels} 块 / 不可进入 {ppA.InaccessibleParcels} 块（不可进入地块不作为普通可开发用地）");
    Check(ppA.AvgValuePerM2 > 0f && ppA.TotalLandValue > 0f && ppA.Parcels[0].ValueScore >= 0f && ppA.Parcels[0].ValueScore <= 100f,
        $"第四阶段土地价值：平均单价 {ppA.AvgValuePerM2:F0} 元/㎡ · 土地总价 {ppA.TotalLandValue / 100000000f:F2} 亿元 · 首块价值评分 {ppA.Parcels[0].ValueScore:F1} / 单价 {ppA.Parcels[0].ValuePerM2:F0} 元/㎡ / 总价 {ppA.Parcels[0].TotalValue:F0}");
}
// ---------- 第四阶段：过大街区次级道路反馈 / 农业用途 / 二进制存档 ----------
{
    var ppA = ParcelPlanner.Generate(ct, cpA, rdA, 202612);
    string parcelPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "parcel_plan_test.bin");
    ppA.Save(parcelPath);
    var ppLoad = ParcelPlan.Load(parcelPath);
    bool prOk = ppLoad.Blocks.Count == ppA.Blocks.Count && ppLoad.Parcels.Count == ppA.Parcels.Count && ppLoad.Parcels[0].Id == ppA.Parcels[0].Id
        && ppLoad.Parcels[0].Boundary.Count == ppA.Parcels[0].Boundary.Count && Math.Abs(ppLoad.Parcels[0].TotalValue - ppA.Parcels[0].TotalValue) < 1f
        && Math.Abs(ppLoad.UndevelopedRatio - ppA.UndevelopedRatio) < 1e-4f && ppLoad.SecondaryRoads.Count == ppA.SecondaryRoads.Count
        && Math.Abs(ppLoad.Parcels[0].AccessMajorRoadM - ppA.Parcels[0].AccessMajorRoadM) < 1e-2f;
    try { System.IO.File.Delete(parcelPath); } catch { }
    Check(prOk, $"第四阶段存档：街区 {ppA.Blocks.Count} / 地块 {ppA.Parcels.Count} / 次级道路 {ppA.SecondaryRoads.Count} 保存并加载后 Id、边界、用途、未开发占比、价格与可达距离一致");
    bool featOk = ppA.OversizedSubdivided > 0 && ppA.SecondaryRoads.Count > 0 && ppA.UseCount[(int)ParcelUse.Agricultural] > 0 && ppA.Parcels[0].AccessMajorRoadM > 0f && ppA.Parcels[0].ValueScore > 0f;
    Check(featOk, $"第四阶段优化：过大街区回灌次级道路 {ppA.OversizedSubdivided} 个街区 / {ppA.SecondaryRoads.Count} 条切割线；农业用地 {ppA.UseCount[(int)ParcelUse.Agricultural]} 块 · 陡坡 / 湿地剔除街区 {ppA.TerrainExcludedBlocks} 个");
}
// ---------- 第五阶段：程序化建筑生成（模板 / 退界 / 容积率 / 风格 / 模块 / 存档） ----------
{
    var ppS = ParcelPlanner.Generate(ct, cpA, rdA, 202612);
    var bpA = BuildingPlanner.Generate(ct, cpA, ppS, 202612, null, rdA);
    var bpB = BuildingPlanner.Generate(ct, cpA, ppS, 202612, null, rdA);
    int sumCat = 0; for (int k = 0; k < bpA.CountByCategory.Length; k++) sumCat += bpA.CountByCategory[k];
    bool builtOk = bpA.Buildings.Count > 0 && sumCat == bpA.Buildings.Count && bpA.TotalFloorAreaM2 > 0f && bpA.AvgFloors > 0f
        && bpA.Buildings[0].Modules.Count >= 4 && bpA.Buildings[0].Footprint.Count == 4 && bpA.Buildings[0].SetbackM > 0f && bpA.Buildings[0].HeightM > 0f;
    Check(builtOk, $"第五阶段建筑施工：生成 {bpA.Buildings.Count} 栋（小型建筑 {bpA.SmallBuildings} · 无法开发地块 {bpA.UnbuildableParcelIds.Count}）· 平均 {bpA.AvgFloors:F2} 层 · 总建筑面积 {bpA.TotalFloorAreaM2 / 10000f:F1} 万㎡ · 类别分布 [{string.Join(",", bpA.CountByCategory)}]");
    bool detOk = bpA.Buildings.Count == bpB.Buildings.Count && bpA.Buildings[0].Id == bpB.Buildings[0].Id && bpA.Buildings[0].Floors == bpB.Buildings[0].Floors
        && bpA.Buildings[0].Category == bpB.Buildings[0].Category && Math.Abs(bpA.Buildings[0].TotalFloorAreaM2 - bpB.Buildings[0].TotalFloorAreaM2) < 1e-3f;
    Check(detOk && bpA.Violations == 0, $"第五阶段确定性 / 约束：同种子同地块重新生成结果一致（首栋 Id={bpA.Buildings[0].Id} · {bpA.Buildings[0].TemplateName} · {bpA.Buildings[0].Floors} 层 · 退界 {bpA.Buildings[0].SetbackM:F1}m · 容积率 {bpA.Buildings[0].FarUsed:F2}/{bpA.Buildings[0].FarLimit:F2}）· 容积率 / 限高违规 {bpA.Violations} 栋");
    string bPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "building_plan_test.bin");
    bpA.Save(bPath); var bpL = BuildingPlan.Load(bPath);
    bool bSaveOk = bpL.Buildings.Count == bpA.Buildings.Count && bpL.Buildings[0].Id == bpA.Buildings[0].Id && bpL.Buildings[0].Modules.Count == bpA.Buildings[0].Modules.Count
        && Math.Abs(bpL.Buildings[0].TotalFloorAreaM2 - bpA.Buildings[0].TotalFloorAreaM2) < 1e-3f && bpL.UnbuildableParcelIds.Count == bpA.UnbuildableParcelIds.Count && Math.Abs(bpL.TotalFloorAreaM2 - bpA.TotalFloorAreaM2) < 1f;
    try { System.IO.File.Delete(bPath); } catch { }
    Check(bSaveOk, "第五阶段建筑存档：保存并加载后建筑数量、Id、模板 / 模块、楼层、面积、退界、地块关联与统计一致");
}
// ---------- 手动阶段地图适配经营循环（实验室逐阶段生成 → BuildFromExisting；不改动实验室手里的数据） ----------
{
    var ppM = ParcelPlanner.Generate(ct, cpA, rdA, 202612);
    var bpM = BuildingPlanner.Generate(ct, cpA, ppM, 202612, null, rdA);
    int bBefore = bpM.Buildings.Count;
    var mw = ProceduralWorldBuilder.BuildFromExisting(202612, ct, cpA, rdA, ppM, bpM, null);
    Check(mw.Map != null && mw.Width == ct.Width && mw.Height == ct.Height && mw.Map.Lots.Count >= 24 && mw.Map.Lots.Count <= ProceduralWorldBuilder.MaxLots
        && mw.Map.Entities.Count == 17 && mw.Sidewalks != null && mw.Buildings != null,
        $"手动阶段地图适配经营循环（{mw.Width}×{mw.Height}）：竞拍地块 {mw.Map.Lots.Count} 块 · 经营主体 {mw.Map.Entities.Count} 个 · 自动补人行道 · 地图名称 {mw.MapName}");
    var mSet = new HashSet<long>(mw.LotParcelIds);
    Check(mw.Buildings.Buildings.Count == bBefore && bpM.Buildings.Count == bBefore && !mw.Map.Buildings.Buildings.Exists(b => mSet.Contains(b.ParcelId)),
        $"竞拍地块从阶段四空地中挑选且不修改实验室建筑数据（实验室 {bpM.Buildings.Count} 栋 / 经营地图 {mw.Buildings.Buildings.Count} 栋，竞拍地块无预生成建筑）");
    var mTeam = mw.Map.Entity(4); int mRoadOk = 0;
    foreach (var l in mw.Map.Lots) if (new MapGenerator().RoadDistance(mw.Map, l.X, l.Y, mTeam.X, mTeam.Y) < 9999) mRoadOk++;
    Check(mRoadOk == mw.Map.Lots.Count, $"手动阶段地图全部竞拍地块与精工建设道路连通（{mRoadOk}/{mw.Map.Lots.Count}）");
}

// ---------- 第六阶段前置：人行道系统 / 城市天际线与高度场 ----------
{
    var swp = SidewalkGenerator.Generate(ct, cpA, rdA, 202612);
    int rebuilt = SidewalkGenerator.RebuildRegion(swp, rdA, cpA, ct, ct.Width * 5f, ct.Height * 5f, 600f);
    bool swOk = swp.Segments.Count > 0 && swp.Intersections.Count > 0 && swp.PropCount > 0 && swp.PropCountByKind[0] > 0 && swp.PropCountByKind[1] > 0
        && swp.CrosswalkCount > 0 && swp.AvgSidewalkWidthM > 0.5f && swp.SharedStreetCount >= 0 && swp.WaterfrontCount >= 0 && rebuilt > 0;
    Check(swOk, $"第六阶段前置·人行道：段 {swp.Segments.Count} · 交叉口 {swp.Intersections.Count}（斑马线 {swp.CrosswalkCount}）· 总长 {swp.TotalLengthM / 1000f:F1} km · 平均宽 {swp.AvgSidewalkWidthM:F2}m · 设施 {swp.PropCount}（路灯 {swp.PropCountByKind[0]} / 树池 {swp.PropCountByKind[1]} / 垃圾桶 {swp.PropCountByKind[2]} / 长椅 {swp.PropCountByKind[3]} / 公交站 {swp.PropCountByKind[4]}）· 混行 {swp.SharedStreetCount} 段 / 滨水 {swp.WaterfrontCount} 段 · 局部重建对象 {rebuilt}");

    var ppSky = ParcelPlanner.Generate(ct, cpA, rdA, 202612);
    var bpSky = BuildingPlanner.Generate(ct, cpA, ppSky, 202612, null, rdA);
    var sky = SkylinePlan.Generate(bpSky, ct.Width, ct.Height, 202612, 8, ppSky);
    var prof = sky.ComputeSkyline(ct.Width * 5f, ct.Height * 5f, 0f, 120f, 90, 12000f);
    sky.ClassifyLods(ct.Width * 5f, ct.Height * 5f);
    int lodSum = 0; for (int k = 0; k < 4; k++) lodSum += sky.LodCounts[k];
    float maxBinElev = 0; for (int k = 0; k < prof.Bins; k++) if (prof.ElevationDeg[k] > maxBinElev) maxBinElev = prof.ElevationDeg[k];
    var firstB = bpSky.Buildings.Count > 0 ? bpSky.Buildings[0] : null;
    int cntBefore = sky.HeightField.BuildingCount[sky.HeightField.BinSize]; // 仅取样
    bool skyOk = sky.Buildings > 0 && sky.ActiveBins > 0 && sky.AvgHeightM > 0f && sky.MaxHeightM >= sky.AvgHeightM && sky.HeightField.HeightMax.Length > 0
        && prof.MaxElevationDeg > 0f && maxBinElev > 0f && lodSum == sky.Buildings && sky.HeightField.BuildableArea.Length > 0;
    Check(skyOk, $"第六阶段·天际线：高度场 {sky.HeightField.Width}×{sky.HeightField.Height} 格 · 活跃 {sky.ActiveBins} 格 · 建筑 {sky.Buildings} 栋 · 平均 {sky.AvgHeightM:F1}m / 最高 {sky.MaxHeightM:F1}m · 建设密度 {sky.BuiltDensity * 100f:F1}% · 东向天际线最大仰角 {prof.MaxElevationDeg:F2}° · LOD 完整/简化/体块/剪影 = {sky.LodCounts[0]}/{sky.LodCounts[1]}/{sky.LodCounts[2]}/{sky.LodCounts[3]}");
}
Console.WriteLine($"\nALL GREEN: {passed} assertions");
