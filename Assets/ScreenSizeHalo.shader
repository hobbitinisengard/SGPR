// Built-in Light Halo override. Geometry shaders require a supported graphics API
// (e.g. D3D11 on Windows). Other APIs use Unity's original halo via Fallback.
Shader "SGPR/Screen Size Halo"
{
    SubShader
    {
        Tags { "RenderType" = "Overlay" }
        ZWrite Off
        Cull Off
        Blend OneMinusDstColor One
        ColorMask RGB

        Pass
        {
            CGPROGRAM
            #pragma target 4.0
            #pragma vertex vert
            #pragma geometry geom
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            // Diameter in render-target pixels; independent of distance and FOV.
            #define HALO_DIAMETER_PIXELS 32.0
            // Camera distance in world units: invisible below NEAR, full above FAR.
            #define HALO_FADE_NEAR 3.0
            #define HALO_FADE_FAR 20.0

            sampler2D _HaloFalloff;
            float4 _HaloFalloff_ST;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct geometryInput
            {
                float4 clipPosition : SV_POSITION;
                float3 viewPosition : TEXCOORD0;
                float2 uv : TEXCOORD1;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            struct fragmentInput
            {
                float4 clipPosition : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            geometryInput vert(appdata v)
            {
                geometryInput o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clipPosition = UnityObjectToClipPos(v.vertex);
                o.viewPosition = UnityObjectToViewPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            [maxvertexcount(3)]
            void geom(triangle geometryInput input[3], inout TriangleStream<fragmentInput> stream)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input[0]);
                // Native halos are batched in camera space. Recover each halo's
                // center from its triangle's affine UV-to-view mapping instead.
                float2 duv1 = input[1].uv - input[0].uv;
                float2 duv2 = input[2].uv - input[0].uv;
                float determinant = duv1.x * duv2.y - duv1.y * duv2.x;
                if (abs(determinant) < 1e-8) return;
                float2 toCenter = float2(0.5, 0.5) - input[0].uv;
                float weight1 = (toCenter.x * duv2.y - toCenter.y * duv2.x) / determinant;
                float weight2 = (duv1.x * toCenter.y - duv1.y * toCenter.x) / determinant;
                float3 center = input[0].viewPosition
                    + weight1 * (input[1].viewPosition - input[0].viewPosition)
                    + weight2 * (input[2].viewPosition - input[0].viewPosition);
                float4 centerClip = mul(UNITY_MATRIX_P, float4(center, 1));
                float fade = smoothstep(HALO_FADE_NEAR, HALO_FADE_FAR,
                    length(center));

                for (int j = 0; j < 3; j++)
                {
                    fragmentInput o;
                    UNITY_INITIALIZE_OUTPUT(fragmentInput, o);
                    UNITY_TRANSFER_VERTEX_OUTPUT_STEREO(input[j], o);
                    o.clipPosition = centerClip;
                    float2 offset = (input[j].uv - 0.5) * HALO_DIAMETER_PIXELS;
                    offset.y *= _ProjectionParams.x;
                    o.clipPosition.xy += offset * (2.0 / _ScreenParams.xy) * centerClip.w;
                    o.uv = TRANSFORM_TEX(input[j].uv, _HaloFalloff);
                    o.color = input[j].color * fade;
                    UNITY_TRANSFER_FOG(o, centerClip);
                    stream.Append(o);
                }
                stream.RestartStrip();
            }

            fixed4 frag(fragmentInput i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                fixed falloff = tex2D(_HaloFalloff, i.uv).a;
                fixed4 color = fixed4(i.color.rgb * falloff, falloff);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, color, fixed4(0,0,0,0));
                return color;
            }
            ENDCG
        }
    }
    Fallback "Hidden/Internal-Halo"
}
