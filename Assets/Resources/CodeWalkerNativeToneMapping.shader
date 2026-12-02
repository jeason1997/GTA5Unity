Shader "Hidden/CodeWalkerNativeToneMapping"
{
    Properties
    {
        [HideInInspector] _MainTex ("Source", 2D) = "black" {}
        [HideInInspector] _Luminance ("Scene luminance", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        sampler2D _Luminance;
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                float3 color = tex2D(_MainTex, input.uv).rgb;
                return float4(dot(color, float3(0.299, 0.587, 0.114)), 0, 0, 1);
            }
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                float2 offset = abs(_MainTex_TexelSize.xy) * 0.75;
                float3 antialiased = tex2D(_MainTex, input.uv + offset).rgb
                    + tex2D(_MainTex, input.uv - offset).rgb
                    + tex2D(_MainTex, input.uv + float2(offset.x, -offset.y)).rgb
                    + tex2D(_MainTex, input.uv + float2(-offset.x, offset.y)).rgb;
                float3 centre = tex2D(_MainTex, input.uv).rgb;
                return float4(lerp(centre, antialiased * 0.25, 0.16), 1);
            }
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                float lum = clamp(tex2Dlod(_Luminance, float4(0.5, 0.5, 0, 7)).r, 0.2, 10);
                float3 scaled = max(0, tex2D(_MainTex, input.uv).rgb) * (0.72 / (lum + 0.001));
                // Match the shipped CodeWalker PPFinalPassPS shader. The adjusted
                // value is used in both the numerator and the denominator.
                float3 adjusted = scaled * (1 + scaled / 1.5);
                return float4(adjusted / (1 + adjusted), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
