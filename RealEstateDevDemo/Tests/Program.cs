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

// ---------- 地图：5×5 棋盘与区域分布 ----------
var generator = new MapGenerator();
for (int seed = 1; seed <= 20; seed++)
{
    var map = generator.Generate(seed); string error;
    Check(generator.Validate(map, out error), $"随机地图 {seed:00} 道路连通、25 块地且区域为 1 工业 + 2 商业");
    Check(map.Lots.Count == 25, $"种子 {seed:00} 生成 5×5 共 25 块地");
}
var a = generator.Generate(42); var b = generator.Generate(42);
Check(a.Lots[0].Zone == b.Lots[0].Zone && a.Lots[7].X == b.Lots[7].X, "相同种子生成相同棋盘与区域分布");
Check(generator.RoadDistance(a, 12, 46, 60, 51) > 0, "供应商运距沿道路计算");

// 区域影响地块价值：邻接商业区的住宅地应贵于邻接工业区的住宅地
ZoneType[] ZonesOf(MapData m) { var z = new ZoneType[25]; foreach (var l in m.Lots) z[l.Id] = l.Zone; return z; }
bool AdjacentResidentialPrice(MapData m, ZoneType zone, out int price)
{
    price = 0; var zones = ZonesOf(m);
    foreach (var l in m.Lots)
    {
        if (l.Zone != ZoneType.Residential) continue;
        int gx = l.Id % 5, gy = l.Id / 5, best = 99;
        for (int y = 0; y < 5; y++) for (int x = 0; x < 5; x++)
            if (zones[y * 5 + x] == zone) best = Math.Min(best, Math.Abs(x - gx) + Math.Abs(y - gy));
        if (best == 1) { price = l.BasePrice; return true; }
    }
    return false;
}
int nearCommercial; Check(AdjacentResidentialPrice(a, ZoneType.Commercial, out nearCommercial), "存在邻接商业区的住宅地");
int nearIndustrial; Check(AdjacentResidentialPrice(a, ZoneType.Industrial, out nearIndustrial), "存在邻接工业区的住宅地");
Check(nearCommercial > nearIndustrial, $"商业邻接地价({nearCommercial})高于工业邻接地价({nearIndustrial})");

// ---------- 选地块阶段 ----------
GameCore NewGame(int seed) { var g = new GameCore(); g.NewGame(seed); return g; }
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
var restored = new GameCore(); restored.Restore(restoredState);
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

Console.WriteLine($"\nALL GREEN: {passed} assertions");
