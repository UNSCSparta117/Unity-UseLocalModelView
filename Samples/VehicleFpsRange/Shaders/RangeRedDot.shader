Shader "OperationMaverick/RangeRedDot"
{
    Properties
    {
        _DotColor ("Dot Color", Color) = (1, 0.04, 0.02, 1)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 _DotColor;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 fromCenter = input.uv - 0.5;
                float radius = length(fromCenter);
                float dotMask = saturate(1.0 - smoothstep(0.018, 0.045, radius));
                float ring = saturate(1.0 - smoothstep(0.006, 0.018, abs(radius - 0.28)));
                float alpha = max(dotMask, ring * 0.65);
                if (alpha < 0.02)
                {
                    discard;
                }

                return half4(_DotColor.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
