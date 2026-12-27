Shader "RealEstate/TerrainLitGrid"
{
    Properties
    {
        _MainTex ("Terrain Texture", 2D) = "white" {}
        _GridColor ("Grid Color", Color) = (0.93,0.96,0.93,1)
        _GridStrength ("Grid Strength", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float _GridStrength;
            fixed4 _GridColor;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 wpos : TEXCOORD1;
                float3 wnormal : TEXCOORD2;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wnormal = UnityObjectToWorldNormal(v.normal);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                // 近距离才显示的 10m 格子边界线（按世界坐标计算，远景自动淡出）
                float2 p = i.wpos.xz;
                float2 w = fwidth(p);
                float2 g = abs(frac(p + 0.5) - 0.5);
                float2 ln = smoothstep(float2(0.5, 0.5) - w * 1.2, float2(0.5, 0.5), g);
                float gridFade = saturate(1.0 - max(w.x, w.y) * 3.0);
                float distFade = saturate(1.0 - length(i.wpos - _WorldSpaceCameraPos) / 700.0);
                float gridLine = saturate(max(ln.x, ln.y)) * gridFade * distFade * _GridStrength;
                c.rgb = lerp(c.rgb, _GridColor.rgb, gridLine);
                // 简单方向光坡度明暗：丘陵/山地坡面有明暗变化，同时避免 PBR 过曝
                float3 n = normalize(i.wnormal);
                float ndl = saturate(dot(n, normalize(float3(0.45, 0.80, -0.35))));
                float shade = 0.60 + 0.50 * ndl;
                return fixed4(saturate(c.rgb * shade), 1.0);
            }
            ENDCG
        }
    }
    Fallback "Unlit/Texture"
}
