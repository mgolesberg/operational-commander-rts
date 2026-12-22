Shader "OCP/Strategic Symbol Tint"
{
    Properties
    {
        _MainTex ("Monochrome symbol atlas", 2D) = "white" {}
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "UnityCG.cginc"

            struct VertexData
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 tint : COLOR;
            };

            struct FragmentData
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 tint : COLOR;
            };

            sampler2D _MainTex;

            FragmentData Vertex(VertexData input)
            {
                FragmentData output;
                output.position = float4(input.position.x, input.position.y * _ProjectionParams.x, 0.5, 1);
                output.uv = input.uv;
                output.tint = input.tint;
                return output;
            }

            fixed4 Fragment(FragmentData input) : SV_Target
            {
                fixed4 symbol = tex2D(_MainTex, input.uv);
                return fixed4(symbol.rgb * input.tint.rgb, symbol.a);
            }
            ENDCG
        }
    }
}
