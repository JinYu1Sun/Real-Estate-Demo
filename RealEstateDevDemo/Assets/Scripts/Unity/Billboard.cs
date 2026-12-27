using UnityEngine;

namespace RealEstateDemo.Unity
{
    // 让标识牌始终面向相机（世界空间文字牌）
    public class Billboard : MonoBehaviour
    {
        private void LateUpdate()
        {
            if (Camera.main != null) transform.rotation = Camera.main.transform.rotation;
        }
    }
}
