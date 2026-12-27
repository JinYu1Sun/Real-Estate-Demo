namespace RealEstateDemo.Core
{
    // 设计与施工合并在 SurveyDesign 一个阶段内：设计方案与施工队、材料互相影响，开工后进入 Construction
    public enum GamePhase { MapPreview, YearSelect, Auction, SurveyDesign, Construction, Sales, Settlement }
    public enum TerrainType : byte { Plain, Coast, Hill, Mountain, Forest, Lake, River }
    public enum GeologyType { Plain, RockyHill, CoastalSoftSoil }
    public enum ConstructionStage { SiteGrading, PileFoundation, Structure, ToppedOut, Delivered }
    public enum AIPersonality { Steady, Aggressive, Trap }
    public enum TeamGrade { C, B }
    public enum EntityKind { BuildingMaterial, Timber, ConstructionTeam, School, Hospital, HQ, Bank, Police, Subway, FireStation, Mall, Library, PostOffice, Stadium }
    public enum SalesMode { Batch, OneShot }
    // 新城区地块的区域类型：商业区靠市中心、工业区靠外围、其余住宅区
    public enum ZoneType { Residential, Industrial, Commercial }
    // 设计方案可调整的选项（勘测设计与施工组织合并阶段内循环切换；朝向已移除，不再影响评分）
    public enum DesignOption { Layout, Floors, Landscaping, Property, Parking }
    // 竞标加价牌：200万×1、100万×2、50万×4、10万×4、5万×4、等待×1
    public enum BidCard { Up200 = 200, Up100 = 100, Up50 = 50, Up10 = 10, Up5 = 5, Wait = 0 }
}
