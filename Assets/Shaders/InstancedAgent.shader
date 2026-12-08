Shader "Custom/InstancedAgent"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.2, 0.8, 1.0, 1.0)
        _Scale ("Agent Scale", Float) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color : COLOR;
            };

            // SoA buffer for agent positions, passed from the CPU
            StructuredBuffer<float3> _Positions;
            float4 _BaseColor;
            float _Scale;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 agentPos = _Positions[IN.instanceID];
                float3 worldPos = IN.positionOS.xyz * _Scale + agentPos;

                OUT.positionHCS = TransformWorldToHClip(worldPos);
                OUT.color = _BaseColor;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return IN.color;
            }
            ENDHLSL
        }
    }
}