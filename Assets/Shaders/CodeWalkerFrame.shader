Shader "Hidden/GTA5Unity/CodeWalkerFrame"
{
    Properties { _MainTex ("Frame", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float2 _UvScale;

            fixed4 frag(v2f_img input) : SV_Target
            {
                float2 uv = (input.uv - 0.5) * _UvScale + 0.5;
                if (any(uv < 0) || any(uv > 1))
                    return fixed4(0, 0, 0, 1);
                // CodeWalker's D3D render target uses a top-left image origin.
                return fixed4(tex2D(_MainTex, float2(uv.x, 1 - uv.y)).rgb, 1);
            }
            ENDCG
        }
    }
}
