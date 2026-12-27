using System.Collections.Generic;
using UnityEngine;
using RealEstateDemo.Core;

// 建筑模板库 ScriptableObject：可在 Unity 里新增 / 调整建筑模板，而不需要改生成算法。
[CreateAssetMenu(menuName = "RealEstateDev/Building Template Library", fileName = "BuildingTemplates")]
public class BuildingTemplateAsset : ScriptableObject
{
    [System.Serializable]
    public class Entry
    {
        public string Name;
        public BuildingCategory Category;
        public ParcelUse Use;
        public int MinFloors = 1, MaxFloors = 6;
        public float FloorHeight = 3f;
        public float MinWidth = 10, MaxWidth = 24, MinDepth = 8, MaxDepth = 16;
        public float Setback = 3f, MaxDensity = 0.45f;
        public string MaterialStyle, FacadeModule, WindowModule, RoofModule, RegionStyleHint;
    }

    public List<Entry> Templates = new List<Entry>();

    public List<BuildingTemplate> ToCoreTemplates()
    {
        var l = new List<BuildingTemplate>();
        foreach (var e in Templates)
        {
            l.Add(new BuildingTemplate
            {
                Name = e.Name, Category = e.Category, Use = e.Use, MinFloors = e.MinFloors, MaxFloors = e.MaxFloors, FloorHeight = e.FloorHeight,
                MinWidth = e.MinWidth, MaxWidth = e.MaxWidth, MinDepth = e.MinDepth, MaxDepth = e.MaxDepth, Setback = e.Setback, MaxDensity = e.MaxDensity,
                MaterialStyle = e.MaterialStyle, FacadeModule = e.FacadeModule, WindowModule = e.WindowModule, RoofModule = e.RoofModule, RegionStyleHint = e.RegionStyleHint
            });
        }
        return l;
    }

    public static BuildingTemplateAsset FromCore(List<BuildingTemplate> src)
    {
        var a = CreateInstance<BuildingTemplateAsset>();
        foreach (var t in src)
            a.Templates.Add(new Entry
            {
                Name = t.Name, Category = t.Category, Use = t.Use, MinFloors = t.MinFloors, MaxFloors = t.MaxFloors, FloorHeight = t.FloorHeight,
                MinWidth = t.MinWidth, MaxWidth = t.MaxWidth, MinDepth = t.MinDepth, MaxDepth = t.MaxDepth, Setback = t.Setback, MaxDensity = t.MaxDensity,
                MaterialStyle = t.MaterialStyle, FacadeModule = t.FacadeModule, WindowModule = t.WindowModule, RoofModule = t.RoofModule, RegionStyleHint = t.RegionStyleHint
            });
        return a;
    }
}
