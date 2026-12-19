using UnityEngine;

namespace RealEstateDemo.Unity
{
    public static class ModelLibrary
    {
        public static GameObject Spawn(string resourceName, Transform parent, Vector3 position, float scale = 1f)
        {
            var prefab = Resources.Load<GameObject>("Models/" + resourceName);
            GameObject instance;
            if (prefab != null) instance = Object.Instantiate(prefab, parent);
            else
            {
                // 资产丢失时仍能测试经营逻辑，并在 Console 给出明确原因。
                Debug.LogWarning("缺少模型，使用占位体：" + resourceName);
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.name = resourceName + "_Fallback";
                instance.transform.localScale = new Vector3(6, 2, 6);
            }
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = position;
            instance.transform.localScale *= scale;
            return instance;
        }
    }
}
