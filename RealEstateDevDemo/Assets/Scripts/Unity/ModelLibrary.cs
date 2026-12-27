using UnityEngine;

namespace RealEstateDemo.Unity
{
    public static class ModelLibrary
    {
        public static GameObject Spawn(string resourceName, Transform parent, Vector3 position, float scale = 1f)
        {
            return Spawn(resourceName, parent, position, new Vector3(scale, scale, scale));
        }

        public static GameObject Spawn(string resourceName, Transform parent, Vector3 position, Vector3 scale)
        {
            var prefab = Resources.Load<GameObject>("Models/" + resourceName);
            GameObject instance;
            if (prefab != null) instance = Object.Instantiate(prefab, parent);
            else
            {
                Debug.LogWarning("缺少模型，使用占位体：" + resourceName);
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.name = resourceName + "_Fallback";
                instance.transform.localScale = new Vector3(6, 2, 6);
            }
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = position;
            instance.transform.localScale = Vector3.Scale(instance.transform.localScale, scale);
            return instance;
        }
    }
}
