Shader "SGPR/Road"
{
    Properties
    {
        _MainTex ("Original track", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [NoScaleOffset] _Grain ("Surface (RG slope, B grain)", 2D) = "gray" {}
        _DrySmoothness ("Dry smoothness", Range(0,1)) = 0.275
        _Relief ("Micro relief", Range(0,1)) = 0.32
        _Wear ("Wheel wear", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #pragma multi_compile __ SGPR_SIMPLE_ROAD
        sampler2D _MainTex, _Grain;
        half4 _Color;
        half _DrySmoothness, _Relief, _Wear;
        struct Input { float2 uv_MainTex; float3 worldPos; };

        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float2 uv = i.uv_MainTex;
            half3 paint = tex2D(_MainTex, uv).rgb * _Color.rgb;
            #if defined(SGPR_SIMPLE_ROAD)
            o.Albedo = paint;
            o.Normal = half3(0, 0, 1);
            o.Smoothness = 0.12;
            o.Occlusion = 1;
            #else
            half3 detail = tex2D(_Grain, uv * 6.0).rgb * 2 - 1;
            // A second scale crosses tile boundaries without repeating at each joint.
            float2 plane = i.worldPos.xz + i.worldPos.y * float2(0.43, 0.61);
            half patchNoise = tex2D(_Grain, plane * 0.008).b * 2 - 1;
            half lateral = abs(frac(uv.x) - 0.5);
            half edge = smoothstep(0.445, 0.5, lateral);
            half wheel = 1 - smoothstep(0.012, 0.055, abs(lateral - 0.1));
            half wear = _Wear * wheel * saturate(0.55 + patchNoise);
            o.Albedo = paint * (1 + 0.24 * detail.b + 0.1 * patchNoise - 0.14 * wear);
            o.Normal = normalize(half3(detail.rg * _Relief, 1));
            o.Smoothness = saturate(_DrySmoothness + 0.075 * detail.b + 0.055 * wear);
            o.Occlusion = 1 - 0.14 * edge * _Wear;
            #endif
            o.Metallic = 0;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
