Shader "Custom/GridLines"
{
    Properties
    {
        _LineColor ("Line Color", Color) = (1, 1, 1, 0.9)
        _LineWidth ("Line Width (pixels)", Float) = 3
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always   // draw over the agents, even when they cover the ground
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 gridCoord : TEXCOORD0;
            };

            float _HalfArena;
            float _CellSize;
            half4 _LineColor;
            float _LineWidth;

            Varyings vert(uint vertexID : SV_VertexID)
            {
                static const float2 corners[6] =
                {
                    float2(0, 0), float2(0, 1), float2(1, 1),
                    float2(0, 0), float2(1, 1), float2(1, 0)
                };

                float2 offset = corners[vertexID] * _HalfArena * 2.0;
                float3 worldPos = float3(offset.x - _HalfArena, 0.01, offset.y - _HalfArena);

                Varyings OUT;
                OUT.positionHCS = TransformWorldToHClip(worldPos);
                OUT.gridCoord = offset / _CellSize;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 pixel = max(fwidth(IN.gridCoord), 1e-5);

                float2 dist = abs(frac(IN.gridCoord - 0.5) - 0.5) / pixel;
                float gridLine = saturate(_LineWidth * 0.5 + 0.5 - min(dist.x, dist.y));

                float fade = 1.0 - smoothstep(0.1, 0.35, max(pixel.x, pixel.y));

                return half4(_LineColor.rgb, _LineColor.a * gridLine * fade);
            }
            ENDHLSL
        }
    }
}
