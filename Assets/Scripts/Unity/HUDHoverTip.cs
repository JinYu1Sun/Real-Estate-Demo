using UnityEngine;
using UnityEngine.EventSystems;

namespace RealEstateDemo.Unity
{
    // 挂在按钮上：鼠标移入时把详细说明交给 GameHUD 展示，移出时恢复。
    public class HUDHoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string info;
        public GameHUD hud;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (hud != null && !string.IsNullOrEmpty(info)) hud.ShowHoverTip(info);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            // 提示保持显示，直到移入下一个带提示的按钮时才替换。
        }
    }
}
