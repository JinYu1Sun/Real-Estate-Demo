using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    // 4.2 建筑高度场：把建筑占地 / 高度映射到城市空间粗网格，支持单栋建筑增量更新与区域重算
    public class BuildingHeightField
    {
        public int BinSize;   // 每格 bin 对应的地图格数（1 格 = 10m）
        public int Width, Height;
        public float[] HeightSum;   // 每 bin 建筑高度之和（米）
        public float[] HeightMax;   // 每 bin 最高建筑（米）
        public float[] AreaSum;     // 每 bin 建筑占地之和（㎡）
        public int[] BuildingCount;
        public float[] BuildableArea; // 每 bin 可建设地块面积（㎡，用于密度计算）

        public BuildingHeightField(int mapWidthCells, int mapHeightCells, int binSize = 8)
        {
            BinSize = Math.Max(1, binSize);
            Width = (mapWidthCells + BinSize - 1) / BinSize;
            Height = (mapHeightCells + BinSize - 1) / BinSize;
            int n = Width * Height;
            HeightSum = new float[n]; HeightMax = new float[n]; AreaSum = new float[n]; BuildingCount = new int[n]; BuildableArea = new float[n];
        }

        private int BinOf(float xMeters, float yMeters)
        {
            int gx = (int)(xMeters / 10f / BinSize), gy = (int)(yMeters / 10f / BinSize);
            gx = Math.Max(0, Math.Min(Width - 1, gx)); gy = Math.Max(0, Math.Min(Height - 1, gy));
            return gy * Width + gx;
        }

        public void AddBuilding(BuildingData b, int sign = 1)
        {
            if (b == null) return;
            int idx = BinOf(b.CenterX, b.CenterY);
            HeightSum[idx] += sign * b.HeightM; AreaSum[idx] += sign * b.FootprintAreaM2; BuildingCount[idx] += sign;
            if (sign > 0) { if (b.HeightM > HeightMax[idx]) HeightMax[idx] = b.HeightM; }
            else if (b.HeightM >= HeightMax[idx] - 0.01f) HeightMax[idx] = 0f; // 删除后最大值由重算修正
        }

        public void RebuildFrom(BuildingPlan bp, int mapWidthCells, int mapHeightCells)
        {
            Array.Clear(HeightSum, 0, HeightSum.Length); Array.Clear(AreaSum, 0, AreaSum.Length); Array.Clear(BuildingCount, 0, BuildingCount.Length); Array.Clear(HeightMax, 0, HeightMax.Length);
            if (bp == null) return;
            for (int i = 0; i < bp.Buildings.Count; i++)
            {
                var b = bp.Buildings[i]; int idx = BinOf(b.CenterX, b.CenterY);
                HeightSum[idx] += b.HeightM; AreaSum[idx] += b.FootprintAreaM2; BuildingCount[idx]++;
                if (b.HeightM > HeightMax[idx]) HeightMax[idx] = b.HeightM;
            }
        }

        // 局部区域重算（仅重建该范围内的 bin，避免全图重算；用于建筑新增 / 拆除 / 改造后的增量更新）
        public int RecomputeRegion(BuildingPlan bp, float centerXm, float centerYm, float radiusM)
        {
            if (bp == null) return 0;
            int x0 = Math.Max(0, (int)((centerXm - radiusM) / 10f / BinSize)), x1 = Math.Min(Width - 1, (int)((centerXm + radiusM) / 10f / BinSize));
            int y0 = Math.Max(0, (int)((centerYm - radiusM) / 10f / BinSize)), y1 = Math.Min(Height - 1, (int)((centerYm + radiusM) / 10f / BinSize));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int idx = y * Width + x; HeightSum[idx] = 0; AreaSum[idx] = 0; BuildingCount[idx] = 0; HeightMax[idx] = 0;
            }
            int updated = 0;
            for (int i = 0; i < bp.Buildings.Count; i++)
            {
                var b = bp.Buildings[i]; float dx = b.CenterX - centerXm, dy = b.CenterY - centerYm;
                if (dx * dx + dy * dy > radiusM * radiusM) continue;
                int idx = BinOf(b.CenterX, b.CenterY); if (idx < 0) continue;
                HeightSum[idx] += b.HeightM; AreaSum[idx] += b.FootprintAreaM2; BuildingCount[idx]++;
                if (b.HeightM > HeightMax[idx]) HeightMax[idx] = b.HeightM; updated++;
            }
            return updated;
        }

        public void ComputeStats(out float avgHeightM, out float maxHeightM, out float builtDensity, out int activeBins)
        {
            double sumH = 0; float mx = 0; int cnt = 0, bins = 0; double built = 0, buildable = 0;
            for (int i = 0; i < HeightSum.Length; i++)
            {
                if (BuildingCount[i] > 0) { sumH += HeightSum[i]; cnt += BuildingCount[i]; if (HeightMax[i] > mx) mx = HeightMax[i]; }
                built += AreaSum[i]; buildable += BuildableArea[i]; if (BuildingCount[i] > 0) bins++;
            }
            avgHeightM = cnt > 0 ? (float)(sumH / cnt) : 0f; maxHeightM = mx; builtDensity = buildable > 0 ? (float)(built / buildable) : 0f; activeBins = bins;
        }
    }

    // 4.3 天际线剪影：给定观察位置 / 方向 / 视场角，把建筑投影到视平面，按水平角分箱取最大仰角（自然处理遮挡）
    public class SkylineProfile
    {
        public float ViewX, ViewY;      // 观察位置（米）
        public float ViewDirDeg, FovDeg; // 观察方向 / 视场角（度）
        public int Bins;
        public float[] ElevationDeg;    // 每个水平角分箱的最高仰角（度）
        public float[] ProjectedHeightM; // 投影到参考距离 1000m 处的等效高度（米）
        public float[] DominantDistanceM; // 轮廓主导建筑的水平距离（米）
        public long[] DominantBuildingId;
        public float MaxElevationDeg, MaxHeightM;
        public float[] HeightToMeters(float scaleM = 1000f) { return ProjectedHeightM; }
    }

    public enum BuildingLod : byte { Full = 0, Simplified = 1, Block = 2, Silhouette = 3 }

    public class SkylinePlan
    {
        public int Width, Height, Seed;
        public BuildingHeightField HeightField;
        public BuildingPlan BuildingPlan;
        public float AvgHeightM, MaxHeightM, BuiltDensity;
        public int ActiveBins, Buildings;
        public int[] LodCounts = new int[4];
        public SkylinePlan(int width, int height, int seed = 0, int binSize = 8)
        {
            Width = width; Height = height; Seed = seed; HeightField = new BuildingHeightField(width, height, binSize);
        }

        public static SkylinePlan Generate(BuildingPlan bp, int mapWidthCells, int mapHeightCells, int seed = 0, int binSize = 8, ParcelPlan parcels = null, Action<float, string> progress = null)
        {
            var sp = new SkylinePlan(mapWidthCells, mapHeightCells, seed, binSize) { BuildingPlan = bp };
            if (progress != null) progress(0.1f, "建筑高度场");
            sp.Refresh(progress);
            if (parcels != null)
            {
                for (int i = 0; i < parcels.Parcels.Count; i++)
                {
                    var pd = parcels.Parcels[i]; if (pd.Boundary == null || pd.Boundary.Count == 0) continue;
                    float sx = 0, sy = 0; for (int q = 0; q < pd.Boundary.Count; q++) { sx += pd.Boundary[q].X; sy += pd.Boundary[q].Y; }
                    float cx = sx / pd.Boundary.Count, cy = sy / pd.Boundary.Count;
                    sp.HeightField.BuildableArea[sp.BinIndex(cx, cy)] += pd.BuildableAreaM2 > 0 ? pd.BuildableAreaM2 : pd.AreaM2;
                }
                sp.HeightField.ComputeStats(out sp.AvgHeightM, out sp.MaxHeightM, out sp.BuiltDensity, out sp.ActiveBins);
            }
            return sp;
        }

        public void Refresh(Action<float, string> progress = null)
        {
            HeightField.RebuildFrom(BuildingPlan, Width, Height);
            if (BuildingPlan != null && BuildingPlan.Buildings != null) Buildings = BuildingPlan.Buildings.Count;
            HeightField.ComputeStats(out AvgHeightM, out MaxHeightM, out BuiltDensity, out ActiveBins);
            if (progress != null) progress(1.0f, "完成");
        }

        private int BinIndex(float xMeters, float yMeters)
        {
            int gx = Math.Max(0, Math.Min(HeightField.Width - 1, (int)(xMeters / 10f / HeightField.BinSize)));
            int gy = Math.Max(0, Math.Min(HeightField.Height - 1, (int)(yMeters / 10f / HeightField.BinSize)));
            return gy * HeightField.Width + gx;
        }

        // 增量：玩家新建 / 拆除 / 改造一栋建筑后，只更新高度场对应 bin 与统计
        public void OnBuildingChanged(BuildingPlan bp, BuildingData b, int sign = 1, float regionRadiusM = 160f)
        {
            BuildingPlan = bp; if (b == null) return;
            HeightField.AddBuilding(b, sign);
            if (sign < 0) HeightField.RecomputeRegion(bp, b.CenterX, b.CenterY, regionRadiusM);
            HeightField.ComputeStats(out AvgHeightM, out MaxHeightM, out BuiltDensity, out ActiveBins);
            Buildings = bp != null ? bp.Buildings.Count : 0;
        }

        // 4.3 根据观察位置 / 方向生成天际线轮廓（默认视场角 120°，水平分 180 个分箱）
        public SkylineProfile ComputeSkyline(float viewXM, float viewYM, float viewDirDeg, float fovDeg = 120f, int bins = 180, float maxDistM = 9000f)
        {
            var prof = new SkylineProfile { ViewX = viewXM, ViewY = viewYM, ViewDirDeg = viewDirDeg, FovDeg = fovDeg, Bins = bins, ElevationDeg = new float[bins], ProjectedHeightM = new float[bins], DominantDistanceM = new float[bins], DominantBuildingId = new long[bins] };
            for (int i = 0; i < bins; i++) { prof.ElevationDeg[i] = 0; prof.ProjectedHeightM[i] = 0; prof.DominantDistanceM[i] = 0; prof.DominantBuildingId[i] = 0; }
            if (BuildingPlan == null) return prof;
            float dirRad = viewDirDeg * 3.1415927f / 180f;
            float fwdX = (float)Math.Cos(dirRad), fwdY = (float)Math.Sin(dirRad);
            float rightX = -fwdY, rightY = fwdX;
            float halfFov = fovDeg * 0.5f;
            float maxElev = 0f, maxH = 0f;
            for (int bi = 0; bi < BuildingPlan.Buildings.Count; bi++)
            {
                var b = BuildingPlan.Buildings[bi];
                float rx = b.CenterX - viewXM, ry = b.CenterY - viewYM;
                float depth = rx * fwdX + ry * fwdY; // 沿视线距离
                if (depth < -30f || depth > maxDistM) continue;
                float lateral = rx * rightX + ry * rightY;
                float distH = (float)Math.Sqrt(rx * rx + ry * ry);
                float halfSpan = MathfMax(b.FootprintWidthM, b.FootprintDepthM) * 0.45f + 0.01f;
                float ang0 = (float)(Math.Atan2(lateral - halfSpan, Math.Max(1f, depth)) * 180.0 / Math.PI);
                float ang1 = (float)(Math.Atan2(lateral + halfSpan, Math.Max(1f, depth)) * 180.0 / Math.PI);
                if ((ang0 < -halfFov && ang1 < -halfFov) || (ang0 > halfFov && ang1 > halfFov)) continue;
                float dNear = Math.Max(15f, distH - halfSpan);
                float elev = (float)(Math.Atan2(b.HeightM, dNear) * 180.0 / Math.PI); // 建筑顶部对观察点的仰角
                float projH = b.HeightM * 1000f / dNear; // 投影到 1000m 处的等效高度
                int bin0 = (int)Math.Floor((Math.Max(-halfFov, ang0) + halfFov) / fovDeg * bins);
                int bin1 = (int)Math.Floor((Math.Min(halfFov, ang1) + halfFov) / fovDeg * bins);
                bin0 = Math.Max(0, Math.Min(bins - 1, bin0)); bin1 = Math.Max(0, Math.Min(bins - 1, bin1));
                for (int k = bin0; k <= bin1; k++)
                {
                    if (elev > prof.ElevationDeg[k])
                    {
                        prof.ElevationDeg[k] = elev; prof.ProjectedHeightM[k] = projH; prof.DominantDistanceM[k] = dNear; prof.DominantBuildingId[k] = b.Id;
                        if (elev > maxElev) maxElev = elev; if (b.HeightM > maxH) maxH = b.HeightM;
                    }
                }
            }
            prof.MaxElevationDeg = maxElev; prof.MaxHeightM = maxH;
            return prof;
        }

        // 4.4 远景 LOD 分级：按到镜头距离（米）与建筑高度给出 Full / Simplified / Block / Silhouette
        public static BuildingLod ClassifyLod(float distanceM, float heightM)
        {
            if (distanceM < 250f) return BuildingLod.Full;
            if (distanceM < 650f) return BuildingLod.Simplified;
            if (distanceM < 1600f) return BuildingLod.Block;
            return BuildingLod.Silhouette;
        }

        public void ClassifyLods(float camXM, float camYM)
        {
            for (int i = 0; i < 4; i++) LodCounts[i] = 0;
            if (BuildingPlan == null) return;
            for (int i = 0; i < BuildingPlan.Buildings.Count; i++)
            {
                var b = BuildingPlan.Buildings[i]; float dx = b.CenterX - camXM, dy = b.CenterY - camYM;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                BuildingLod lod = ClassifyLod(d, b.HeightM);
                LodCounts[(int)lod]++;
            }
        }

        private static float MathfMax(float a, float b) { return a > b ? a : b; }
    }
}
