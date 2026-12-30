Shader "Hidden/SGPR/DistantBackgroundBlur"
{
    Properties { _MainTex ("Source", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Equal
        CGINCLUDE
        #include "UnityCG.cginc"
        struct MaskVertex { float4 pos : SV_POSITION; float distance : TEXCOORD0; };
        MaskVertex maskVert(float4 vertex : POSITION)
        {
            MaskVertex o;
            o.pos = UnityObjectToClipPos(vertex);
            o.distance = -UnityObjectToViewPos(vertex).z;
            return o;
        }
        MaskVertex moonVert(float4 vertex : POSITION)
        {
            MaskVertex o = maskVert(vertex);
            // Match the far-plane projection in AtmosphericPanorama.
            #if defined(UNITY_REVERSED_Z)
            o.pos.z = 1e-7 * o.pos.w;
            #else
            o.pos.z = (1.0 - 2e-7) * o.pos.w;
            #endif
            return o;
        }
        half distanceMask(MaskVertex i) : SV_Target { return smoothstep(85.0, 300.0, i.distance); }
        half skyMask(MaskVertex i) : SV_Target { return 1; }

        sampler2D _MainTex, _SGPRBackgroundMask, _SGPRSoftBackground;
        float4 _MainTex_TexelSize;
        // Premultiply before filtering so foreground colours cannot bleed into the skyline.
        half4 sampleBackground(float2 uv)
        {
            half weight = tex2D(_SGPRBackgroundMask, uv).r;
            return half4(tex2D(_MainTex, uv).rgb * weight, weight);
        }
        half4 reduce(v2f_img i) : SV_Target
        {
            float2 d = _MainTex_TexelSize.xy * 0.5;
            return (sampleBackground(i.uv + d) + sampleBackground(i.uv - d)
                  + sampleBackground(i.uv + float2(d.x,-d.y))
                  + sampleBackground(i.uv + float2(-d.x,d.y))) * 0.25h;
        }
        half4 composite(v2f_img i) : SV_Target
        {
            half4 src = tex2D(_MainTex, i.uv);
            half amount = tex2D(_SGPRBackgroundMask, i.uv).r;
            UNITY_BRANCH if (amount <= 0) return src;
            float2 d = abs(_MainTex_TexelSize.xy) * clamp(_MainTex_TexelSize.w / 640.0, 1.0, 3.5);
            half4 sum = tex2D(_SGPRSoftBackground, i.uv) * 4;
            sum += tex2D(_SGPRSoftBackground, i.uv + d);
            sum += tex2D(_SGPRSoftBackground, i.uv - d);
            sum += tex2D(_SGPRSoftBackground, i.uv + float2(d.x,-d.y));
            sum += tex2D(_SGPRSoftBackground, i.uv + float2(-d.x,d.y));
            sum += 2 * (tex2D(_SGPRSoftBackground, i.uv + float2(d.x,0)) +
                        tex2D(_SGPRSoftBackground, i.uv - float2(d.x,0)) +
                        tex2D(_SGPRSoftBackground, i.uv + float2(0,d.y)) +
                        tex2D(_SGPRSoftBackground, i.uv - float2(0,d.y)));
            if (sum.a > 0.001h) src.rgb = lerp(src.rgb, sum.rgb / sum.a, amount * 0.78h);
            return src;
        }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex maskVert
            #pragma fragment distanceMask
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex maskVert
            #pragma fragment skyMask
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex moonVert
            #pragma fragment skyMask
            ENDCG
        }
        Pass
        {
            ZTest Always
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment reduce
            ENDCG
        }
        Pass
        {
            ZTest Always
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment composite
            ENDCG
        }
    }
    FallBack Off
}
