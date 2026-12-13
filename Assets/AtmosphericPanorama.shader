Shader "SGPR/Atmospheric Panorama"
{
    Properties
    {
        _MainTex ("Landscape atlas", 2D) = "white" {}
        [NoScaleOffset] _Clouds ("Cloud density", 2D) = "black" {}
        [NoScaleOffset] _Windows ("Window emission", 2D) = "black" {}
        [ToggleUI] _HasHorizon ("Landscape strip", Float) = 0
        [ToggleUI] _Ground ("Ground cap", Float) = 0
        [PerRendererData] _NightLandscape ("Night landscape", Float) = 0
        _Zenith ("Zenith", Color) = (0.18,0.3,0.7,1)
        _Horizon ("Horizon", Color) = (1,0.7,0.5,1)
        _CloudLight ("Cloud light", Color) = (1,0.95,0.9,1)
        _Heading ("Cloud rotation (radians)", Float) = 0
        _Density ("Cloud strength", Range(0,1)) = 0.8
        [ToggleUI] _FullSky ("Sky only", Float) = 0
        [ToggleUI] _Moonlit ("Night", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry+450" "RenderType"="Opaque" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex, _Clouds, _Windows;
            float _NightLandscape, _HasHorizon, _Ground;
            float4 _MainTex_ST;
            float3 _Zenith, _Horizon, _CloudLight;
            float _Heading, _Density, _FullSky, _Moonlit;

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 ray : TEXCOORD1;
                float2 rotation : TEXCOORD2;
            };

            Varyings vert(appdata_base input)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(input.vertex);
                // Sky6 draws first. Keep it behind even the largest horizon dome.
                if (_Moonlit > 0.5)
                {
                    #if defined(UNITY_REVERSED_Z)
                        o.pos.z = 1e-7 * o.pos.w;
                    #else
                        o.pos.z = (1.0 - 2e-7) * o.pos.w;
                    #endif
                }
                o.uv = TRANSFORM_TEX(input.texcoord, _MainTex);
                o.ray = mul(unity_ObjectToWorld, input.vertex).xyz - _WorldSpaceCameraPos;
                o.rotation = float2(cos(_Heading), sin(_Heading));
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float4 atlas = tex2D(_MainTex, i.uv);
                if (_Ground > 0.5)
                    return float4(lerp(atlas.rgb, float3(0.009,0.015,0.032), _NightLandscape), 1);

                if (_NightLandscape > 0.5)
                {
                    // Discard the day cap and empty sky so neither can populate depth.
                    clip(min(_HasHorizon, atlas.a) - 0.01);
                    float luma = dot(atlas.rgb, float3(0.213, 0.715, 0.072));
                    float3 blue = float3(0.008,0.014,0.031) +
                        luma * float3(0.045,0.075,0.135) + atlas.rgb * 0.035;
                    float3 windows = tex2D(_Windows, i.uv).rgb;
                    // A coarser mip provides a small halo without extra geometry.
                    float3 glow = tex2Dbias(_Windows, float4(i.uv, 0, 2.2)).rgb;
                    return float4(blue + windows + 0.38 * glow, atlas.a);
                }

                float3 ray = normalize(i.ray);
                float h = saturate(ray.y);
                // Map the hemisphere to a disk inside the texture, independent of atlas seams.
                float2 r = i.rotation;
                float2 p = float2(dot(ray.xz, r), dot(ray.xz, float2(-r.y,r.x)));
                float2 uv = 0.5 + p * (0.49 / (1.0 + h));
                float cloud = tex2D(_Clouds, uv).r * smoothstep(0.0, 0.115, h);
                float3 src = atlas.rgb;
                float3 sky = lerp(_Zenith, _Horizon, exp2(-5.3*h));
                float3 light = lerp(sky * 0.65, _CloudLight, sqrt(cloud));
                sky = lerp(sky, light, _Density * smoothstep(0.02,0.85,cloud));

                // Atlas alpha keeps windows and foliage independent of sky colour.
                float3 landscape = lerp(src, _Horizon, 0.035);
                float3 day = lerp(sky, landscape, atlas.a * (1.0 - _FullSky));
                // Preserve luminous details in the original moon and star atlas.
                float3 night = sky + src * (1.0 - saturate(sky));
                return float4(lerp(day, night, _Moonlit), 1);
            }
            ENDCG
        }
    }
}

