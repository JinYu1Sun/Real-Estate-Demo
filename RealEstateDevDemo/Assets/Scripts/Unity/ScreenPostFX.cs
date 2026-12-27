using UnityEngine;

namespace RealEstateDemo.Unity
{
    // 全屏后处理（内置管线 OnRenderImage）：对比度 + 饱和度 + 移轴景深 + 简易 SSAO + Bloom + 暗角
    [RequireComponent(typeof(Camera))]
    public class ScreenPostFX : MonoBehaviour
    {
        public float contrastPercent = 60f; // 50 = 原始对比度，60 = 1.2 倍
        public float saturation = 1.08f;
        public float dofStrength = 9f;      // 景深模糊半径（像素），越大景深越强
        public float focusY = 0.52f;
        public float focusBand = 0.30f;
        public float bloomStrength = 0f; // 先关闭 Bloom 排查画面发白；确认正常后可调回 0.25~0.35
        public float aoStrength = 0.45f;
        public float vignette = 0.35f;
        public bool bypass = true; // 先绕过全屏后处理，确认画面颜色正常后再改回 false

        private Material material;
        private Camera cam;
        private static readonly float[] ContrastSteps = { 45f, 50f, 55f, 60f, 65f, 70f, 75f };
        private int contrastIndex = 3;

        public float ContrastPercent { get { return contrastPercent; } }
        public string DofLabel { get { return dofStrength <= 0.01f ? "关" : dofStrength <= 5.5f ? "中" : "大"; } }

        private void Awake()
        {
            cam = GetComponent<Camera>();
            cam.depthTextureMode |= DepthTextureMode.Depth;
            var shader = Resources.Load<Shader>("Shaders/ScreenPostFX");
            if (shader == null) shader = Shader.Find("Hidden/RealEstate/ScreenPostFX");
            if (shader != null) material = new Material(shader);
            contrastPercent = ContrastSteps[contrastIndex];
        }

        public void CycleContrast()
        {
            contrastIndex = (contrastIndex + 1) % ContrastSteps.Length;
            contrastPercent = ContrastSteps[contrastIndex];
        }

        public void CycleDof()
        {
            dofStrength = dofStrength > 7f ? 4.5f : dofStrength > 0.5f ? 0f : 9f;
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (material == null || bypass)
            {
                Graphics.Blit(source, destination);
                return;
            }
            material.SetFloat("_Contrast", 1f + (contrastPercent - 50f) / 50f);
            material.SetFloat("_Saturation", saturation);
            material.SetFloat("_DoF", dofStrength);
            material.SetFloat("_FocusY", focusY);
            material.SetFloat("_FocusBand", focusBand);
            material.SetFloat("_AOStrength", aoStrength);
            material.SetFloat("_Vignette", vignette);
            material.SetFloat("_BloomStrength", bloomStrength);

            RenderTexture bloomRT = null, tempRT = null;
            if (bloomStrength > 0.001f)
            {
                int w = Mathf.Max(1, source.width / 4), h = Mathf.Max(1, source.height / 4);
                bloomRT = RenderTexture.GetTemporary(w, h, 0, source.format);
                tempRT = RenderTexture.GetTemporary(w, h, 0, source.format);
                bloomRT.filterMode = FilterMode.Bilinear; tempRT.filterMode = FilterMode.Bilinear;
                Graphics.Blit(source, bloomRT, material, 1);
                for (int i = 0; i < 2; i++)
                {
                    Graphics.Blit(bloomRT, tempRT, material, 2);
                    Graphics.Blit(tempRT, bloomRT, material, 3);
                }
                material.SetTexture("_BloomTex", bloomRT);
            }
            else material.SetTexture("_BloomTex", Texture2D.blackTexture);

            Graphics.Blit(source, destination, material, 0);

            if (tempRT != null) RenderTexture.ReleaseTemporary(tempRT);
            if (bloomRT != null) RenderTexture.ReleaseTemporary(bloomRT);
        }
    }
}
