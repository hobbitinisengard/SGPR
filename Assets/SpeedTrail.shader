Shader "SGPR/Speed Trail"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        Cull Off ZWrite Off Blend SrcAlpha One ColorMask RGB
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 offset : TEXCOORD0;
                half4 color : COLOR;
            };
            Varyings vert(float4 vertex : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings o;
                float3 view = UnityObjectToViewPos(vertex.xyz);
                // Only the four glow vertices have nonzero offsets.
                view.xy += uv * float2(.30, .15) * (color.a * 255.0 / 128.0);
                o.position = mul(UNITY_MATRIX_P, float4(view, 1));
                o.offset = uv;
                o.color = color;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half falloff = saturate(1 - dot(i.offset, i.offset));
                return half4(i.color.rgb, i.color.a * falloff * falloff);
            }
            ENDCG
        }
    }
}
