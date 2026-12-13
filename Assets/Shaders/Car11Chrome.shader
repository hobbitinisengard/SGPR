// Car11_Forest.exr retains its original asset name and GUID.
// Neutral silver HDR panorama with soft reflection bands.
Shader "SGPR/Polished Chrome"
{
    Properties
    {
        [MainTexture] _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Metal tint", Color) = (0.844,0.865,0.906,1)
        _Studio ("Studio reflections (linear lat-long HDR)", 2D) = "black" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.84
        _StudioGain ("Studio strength", Range(0,2)) = 0.8
        _SceneMix ("Scene reflections", Range(0,1)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 250
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        sampler2D _Studio;
        half4 _Color;
        half _Glossiness, _StudioGain, _SceneMix;
        struct Input { float2 uv_MainTex; float3 worldRefl; float3 viewDir; float3 worldNormal; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 r = normalize(IN.worldRefl);
            float2 uv = float2(0.5 + atan2(r.x,r.z) * 0.15915494,
                               0.5 + asin(clamp(r.y,-1.0,1.0)) * 0.31830989);
            float roughness = 1.0 - _Glossiness;
            float mip = log2(1.0 + 300.0 * roughness * roughness);
            half3 studio = tex2Dlod(_Studio,float4(uv,0,mip)).rgb;
            studio = studio / (1.0h + 0.19h * studio);
            half fresnel = pow(1.0h-saturate(dot(normalize(IN.worldNormal),normalize(IN.viewDir))),5.0h);
            half3 albedo = tex2D(_MainTex, IN.uv_MainTex).rgb * _Color.rgb;
            half3 tint = lerp(albedo,half3(1,1,1),fresnel);
            half ambient = saturate(0.32h + 2.4h * max(unity_SHAg.w,0.0h) + 0.36h * _LightColor0.g);
            o.Albedo = albedo;
            o.Metallic = 1;
            o.Smoothness = _Glossiness;
            o.Occlusion = _SceneMix;
            o.Emission = studio * tint * (_StudioGain * (1.0h - _SceneMix) * ambient);
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Standard"
}
