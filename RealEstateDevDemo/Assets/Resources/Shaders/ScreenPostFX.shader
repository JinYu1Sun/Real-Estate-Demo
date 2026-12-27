Shader "Hidden/RealEstate/ScreenPostFX"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _BloomTex ("Bloom Texture", 2D) = "black" {}
        _Contrast ("Contrast", Float) = 1.2
        _Saturation ("Saturation", Float) = 1.06
        _DoF ("Depth of Field Radius (px)", Float) = 9
        _FocusY ("Focus Center Y", Range(0,1)) = 0.52
        _FocusBand ("Focus Band Half Height", Range(0.01,0.49)) = 0.30
        _BloomStrength ("Bloom Strength", Float) = 0.55
        _AOStrength ("SSAO Strength", Float) = 0.5
        _Vignette ("Vignette", Float) = 0.5
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        sampler2D _BloomTex;
        sampler2D _CameraDepthTexture;
        float _Contrast, _Saturation, _DoF, _FocusY, _FocusBand, _BloomStrength, _AOStrength, _Vignette;

        struct v2f_img2 { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        v2f_img2 vert(appdata_img v)
        {
            v2f_img2 o;
            o.pos = UnityObjectToClipPos(v.vertex);
            o.uv = v.texcoord;
            return o;
        }
        ENDCG

        // Pass 0：最终合成（DoF + SSAO + Bloom + 对比度/饱和度 + 暗角）
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            fixed4 frag(v2f_img2 i) : SV_Target
            {
                float2 uv = i.uv;
                float dist = abs(uv.y - _FocusY);
                float edge = saturate((dist - _FocusBand) / max(0.0001, 0.5 - _FocusBand));
                float radius = edge * edge * _DoF;
                fixed4 col;
                if (radius < 0.05)
                {
                    col = tex2D(_MainTex, uv);
                }
                else
                {
                    float2 t = _MainTex_TexelSize.xy * radius;
                    col = tex2D(_MainTex, uv) * 0.20;
                    col += tex2D(_MainTex, uv + float2( 1.0,  0.0) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2(-1.0,  0.0) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2( 0.0,  1.0) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2( 0.0, -1.0) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2( 0.7071,  0.7071) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2(-0.7071,  0.7071) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2( 0.7071, -0.7071) * t) * 0.10;
                    col += tex2D(_MainTex, uv + float2(-0.7071, -0.7071) * t) * 0.10;
                }

                // 屏幕空间环境遮蔽（深度邻域压暗，模拟建筑/地形接触阴影）
                if (_AOStrength > 0.001)
                {
                    float d = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv));
                    float2 px = _MainTex_TexelSize.xy * 3.0;
                    float occ = 0.0;
                    float n0 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2( px.x, 0)));
                    float n1 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(-px.x, 0)));
                    float n2 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(0,  px.y)));
                    float n3 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(0, -px.y)));
                    float n4 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2( px.x,  px.y)));
                    float n5 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(-px.x,  px.y)));
                    float n6 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2( px.x, -px.y)));
                    float n7 = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(-px.x, -px.y)));
                    occ += saturate((d - n0) / 3.0); occ += saturate((d - n1) / 3.0);
                    occ += saturate((d - n2) / 3.0); occ += saturate((d - n3) / 3.0);
                    occ += saturate((d - n4) / 3.0); occ += saturate((d - n5) / 3.0);
                    occ += saturate((d - n6) / 3.0); occ += saturate((d - n7) / 3.0);
                    occ = saturate(occ / 8.0 * 2.0);
                    col.rgb *= 1.0 - occ * _AOStrength;
                }

                // Bloom 叠加
                col.rgb += tex2D(_BloomTex, uv).rgb * _BloomStrength;

                // 对比度（60 = 1.2 倍）与轻微饱和度增强
                col.rgb = (col.rgb - 0.5) * _Contrast + 0.5;
                float luma = dot(col.rgb, float3(0.299, 0.587, 0.114));
                col.rgb = lerp(float3(luma, luma, luma), col.rgb, _Saturation);

                // 暗角
                float2 vd = uv - 0.5;
                col.rgb *= 1.0 - dot(vd, vd) * _Vignette;
                return fixed4(saturate(col.rgb), 1.0);
            }
            ENDCG
        }

        // Pass 1：亮部提取（降采样后）
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag(v2f_img2 i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                float b = max(c.r, max(c.g, c.b));
                float k = smoothstep(0.66, 0.96, b);
                return fixed4(c.rgb * k, 1.0);
            }
            ENDCG
        }

        // Pass 2：水平高斯模糊
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag(v2f_img2 i) : SV_Target
            {
                float2 d = float2(_MainTex_TexelSize.x, 0);
                fixed4 c = tex2D(_MainTex, i.uv) * 0.227;
                c += tex2D(_MainTex, i.uv + d * 1.5) * 0.194; c += tex2D(_MainTex, i.uv - d * 1.5) * 0.194;
                c += tex2D(_MainTex, i.uv + d * 3.0) * 0.121; c += tex2D(_MainTex, i.uv - d * 3.0) * 0.121;
                c += tex2D(_MainTex, i.uv + d * 4.5) * 0.054; c += tex2D(_MainTex, i.uv - d * 4.5) * 0.054;
                c += tex2D(_MainTex, i.uv + d * 6.0) * 0.016; c += tex2D(_MainTex, i.uv - d * 6.0) * 0.016;
                return c;
            }
            ENDCG
        }

        // Pass 3：垂直高斯模糊
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag(v2f_img2 i) : SV_Target
            {
                float2 d = float2(0, _MainTex_TexelSize.y);
                fixed4 c = tex2D(_MainTex, i.uv) * 0.227;
                c += tex2D(_MainTex, i.uv + d * 1.5) * 0.194; c += tex2D(_MainTex, i.uv - d * 1.5) * 0.194;
                c += tex2D(_MainTex, i.uv + d * 3.0) * 0.121; c += tex2D(_MainTex, i.uv - d * 3.0) * 0.121;
                c += tex2D(_MainTex, i.uv + d * 4.5) * 0.054; c += tex2D(_MainTex, i.uv - d * 4.5) * 0.054;
                c += tex2D(_MainTex, i.uv + d * 6.0) * 0.016; c += tex2D(_MainTex, i.uv - d * 6.0) * 0.016;
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
