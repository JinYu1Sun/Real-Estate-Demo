Shader "RealEstate/TerrainGrid"
{
    Properties
    {
        _MainTex ("Terrain Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _GridColor ("Grid Color", Color) = (0.93,0.96,0.93,1)
        _GridStrength ("Grid Strength", Range(0,1)) = 1
        _GridFade ("Grid Fade Distance", Float) = 400
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        CGPROGRAM
        #pragma surface surf Lambert fullforwardshadows addshadow
        #pragma target 3.0
        sampler2D _MainTex;
        fixed4 _Color;
        fixed4 _GridColor;
        half _GridStrength;
        float _GridFade;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float3 viewDir;
        };

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            // 每个 10m 格子的边界线（世界坐标 1 单位 = 1 格）：抗锯齿网格
            float2 cell = IN.worldPos.xz;
            float2 g = abs(frac(cell + 0.5) - 0.5);
            float2 w = fwidth(cell);
            float2 lineAA = smoothstep(float2(0.5, 0.5) - w * 1.25, float2(0.5, 0.5), g);
            // 远景时一个像素覆盖多个格子，网格线必须淡出，否则会连成一片白色
            float gridFade = saturate(1.0 - max(w.x, w.y) * 3.5);
            float line = saturate(max(lineAA.x, lineAA.y)) * gridFade;
            float depthFade = saturate(1.0 - length(IN.worldPos - _WorldSpaceCameraPos) / max(1.0, _GridFade));
            o.Albedo = lerp(c.rgb, _GridColor.rgb, line * _GridStrength * depthFade);
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
